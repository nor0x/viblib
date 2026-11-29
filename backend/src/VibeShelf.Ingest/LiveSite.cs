using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Renci.SshNet;
using VibeShelf.Core;

namespace VibeShelf.Ingest;

/// <summary>SFTP access to the deployed site (MonsterASP), from MONSTERASP_* environment variables.</summary>
public sealed record LiveSiteOptions(string Host, int Port, string User, string Password, string Root)
{
    public static LiveSiteOptions? FromEnvironment()
    {
        string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;
        var host = Env("MONSTERASP_HOST");
        var user = Env("MONSTERASP_USERNAME");
        // LFTP_PASSWORD: what the older workflows used.
        var password = Env("MONSTERASP_PASSWORD") ?? Env("LFTP_PASSWORD");
        if (host is null || user is null || password is null) return null;
        return new LiveSiteOptions(host, int.Parse(Env("MONSTERASP_PORT") ?? "22"), user, password, Env("MONSTERASP_ROOT") ?? "/wwwroot");
    }
}

/// <summary>Thrown when the live site is busy or changed underneath us; maps to exit code 3.</summary>
public sealed class LiveSiteConflictException(string message) : Exception(message);

/// <summary>
/// Moves the pipeline's data to and from the live site, for GitHub Actions and local runs alike.
///
/// Two safeguards keep runs from overwriting each other's work:
/// - a lock file (App_Data/ingest.lock) naming who is ingesting, so a second run skips instead of
///   starting; stale after <see cref="LockLifetime"/> in case a run died without releasing it;
/// - optimistic concurrency: every push writes a new App_Data/data-version; <c>pull</c> records the
///   version it got and <c>push</c> refuses if it changed since, i.e. someone else published in
///   between. (The database file's own timestamp is useless for this: the site writes to it on every
///   start, when EF Core takes its migration lock.)
/// </summary>
public sealed class LiveSite(LiveSiteOptions options, DataPaths paths, ILogger logger)
{
    public static readonly TimeSpan LockLifetime = TimeSpan.FromHours(8);

    private string AppData => $"{options.Root.TrimEnd('/')}/App_Data";
    private string RemoteDb => $"{AppData}/vibeshelf.db";
    private string LockFile => $"{AppData}/ingest.lock";
    private string VersionFile => $"{AppData}/data-version";
    /// <summary>What we pulled, for the push-time check. Not hidden: GitHub artifacts skip dotfiles.</summary>
    private string PulledFile => Path.Combine(paths.Root, "live-pull.json");

    public static string DefaultOwner =>
        Environment.GetEnvironmentVariable("VIBESHELF_LOCK_OWNER") is { Length: > 0 } owner ? owner : $"local:{Environment.MachineName}";

    private record LockInfo(string Owner, DateTimeOffset Since);
    private record PulledInfo(string Version);

    private SftpClient Connect()
    {
        var client = new SftpClient(options.Host, options.Port, options.User, options.Password)
        {
            OperationTimeout = TimeSpan.FromMinutes(5),
        };
        client.Connect();
        return client;
    }

    /// <summary>Takes the ingest lock for <paramref name="owner"/>, or throws if someone else holds a fresh one.</summary>
    public void Lock(string owner, bool force = false)
    {
        using var sftp = Connect();
        EnsureDirectory(sftp, AppData);
        if (ReadLock(sftp) is { } held && held.Owner != owner && !force && DateTimeOffset.UtcNow - held.Since < LockLifetime)
            throw new LiveSiteConflictException(
                $"{held.Owner} has been ingesting since {held.Since:yyyy-MM-dd HH:mm} UTC. Try again later, or use --force if that run is dead.");

        sftp.WriteAllText(LockFile, JsonSerializer.Serialize(new LockInfo(owner, DateTimeOffset.UtcNow)));
        // Two runs taking the lock at the same moment: the last write wins, and the other notices here.
        if (ReadLock(sftp)?.Owner != owner)
            throw new LiveSiteConflictException("Another run took the ingest lock at the same moment.");
        logger.LogInformation("Took the ingest lock as {Owner}", owner);
    }

    /// <summary>Releases the lock if <paramref name="owner"/> holds it (or <paramref name="force"/>).</summary>
    public void Unlock(string owner, bool force = false)
    {
        using var sftp = Connect();
        var held = ReadLock(sftp);
        if (held is null) return;
        if (held.Owner != owner && !force)
        {
            logger.LogWarning("The ingest lock belongs to {Owner}, not {Me}; leaving it (use --force to remove it)", held.Owner, owner);
            return;
        }
        sftp.DeleteFile(LockFile);
        logger.LogInformation("Released the ingest lock");
    }

    /// <summary>Downloads the live database into the data directory. False when the site has none yet.</summary>
    public bool PullDatabase()
    {
        using var sftp = Connect();
        Directory.CreateDirectory(paths.Root);
        var version = LiveVersion(sftp);
        File.WriteAllText(PulledFile, JsonSerializer.Serialize(new PulledInfo(version)));
        if (!sftp.Exists(RemoteDb))
        {
            logger.LogInformation("No database on the live site yet; starting a new one");
            return false;
        }

        var remote = sftp.Get(RemoteDb);
        var temp = paths.Database + ".download";
        using (var fs = File.Create(temp)) sftp.DownloadFile(RemoteDb, fs);
        SqliteConnection.ClearAllPools();
        foreach (var leftover in new[] { "-wal", "-shm" }) File.Delete(paths.Database + leftover);
        File.Move(temp, paths.Database, overwrite: true);
        logger.LogInformation("Pulled the live database ({Size:N0} bytes, version {Version})", remote.Length, version);
        return true;
    }

    /// <summary>
    /// Uploads images and covers the site doesn't have yet. Safe while the site is up: the live
    /// database doesn't reference them until the database itself is pushed.
    /// </summary>
    public async Task PushFilesAsync(int connections, CancellationToken ct)
    {
        foreach (var (local, name) in new[] { (paths.Images, "images"), (paths.Covers, "covers") })
        {
            if (!Directory.Exists(local)) continue;
            var remoteDir = $"{AppData}/{name}";
            string[] missing;
            using (var sftp = Connect())
            {
                EnsureDirectory(sftp, remoteDir);
                var existing = sftp.ListDirectory(remoteDir).Select(f => f.Name).ToHashSet();
                missing = Directory.EnumerateFiles(local).Select(Path.GetFileName).OfType<string>()
                    .Where(f => !f.EndsWith(".tmp") && !existing.Contains(f)).ToArray();
            }
            logger.LogInformation("Uploading {Count} new {Kind}", missing.Length, name);
            if (missing.Length == 0) continue;

            var done = 0;
            // One SFTP session per worker; a single session doesn't run transfers in parallel.
            await Parallel.ForEachAsync(Partition(missing, connections), ct, async (batch, token) =>
            {
                using var sftp = Connect();
                foreach (var file in batch)
                {
                    token.ThrowIfCancellationRequested();
                    var target = $"{remoteDir}/{file}";
                    // Upload under a temporary name: an interrupted upload must not leave a truncated
                    // file that later runs would skip as "already there".
                    await using (var fs = File.OpenRead(Path.Combine(local, file)))
                        await sftp.UploadFileAsync(fs, target + ".part", token);
                    if (sftp.Exists(target)) sftp.DeleteFile(target);
                    sftp.RenameFile(target + ".part", target);
                    if (Interlocked.Increment(ref done) % 500 == 0) logger.LogInformation("  {Done}/{Count} {Kind}", done, missing.Length, name);
                }
            });
            logger.LogInformation("Uploaded {Count} {Kind}", done, name);
        }
    }

    /// <summary>
    /// Swaps the local database in for the live one: upload under a new name while the site is up,
    /// take the site offline (app_offline.htm) for the few seconds it takes to replace the file,
    /// bring it back. Refuses if the live database changed since <see cref="PullDatabase"/>.
    /// </summary>
    public async Task PushDatabaseAsync(bool force, CancellationToken ct)
    {
        if (!File.Exists(paths.Database)) throw new InvalidOperationException($"No database at {paths.Database} to push.");
        if (File.Exists(paths.Database + "-wal") && new FileInfo(paths.Database + "-wal").Length > 0)
            throw new InvalidOperationException("The local database still has a write-ahead log; let the pipeline finish (it folds it in) before pushing.");

        using var sftp = Connect();
        EnsureDirectory(sftp, AppData);
        CheckUnchangedSincePull(sftp, force);

        var upload = RemoteDb + ".new";
        await using (var fs = File.OpenRead(paths.Database))
            await sftp.UploadFileAsync(fs, upload, ct);
        logger.LogInformation("Uploaded the database ({Size:N0} bytes); swapping it in", new FileInfo(paths.Database).Length);

        var offline = $"{options.Root.TrimEnd('/')}/app_offline.htm";
        sftp.WriteAllText(offline, "<!doctype html><title>Vibe Shelf</title><h1>Vibe Shelf is adding new vibes, back in a minute</h1>");
        try
        {
            // IIS needs a moment to stop the app and release the database file.
            await Task.Delay(TimeSpan.FromSeconds(15), ct);
            // The pipeline leaves vibeshelf.db self-contained (no WAL); stale -wal/-shm files from the
            // old database must not be paired with the new one.
            foreach (var stale in new[] { RemoteDb + "-wal", RemoteDb + "-shm", RemoteDb })
                if (sftp.Exists(stale)) sftp.DeleteFile(stale);
            sftp.RenameFile(upload, RemoteDb);
            // New version, so any other run that pulled before this push knows it is out of date.
            var version = $"{Guid.NewGuid():N} {DefaultOwner} {DateTimeOffset.UtcNow:O}";
            sftp.WriteAllText(VersionFile, version);
            File.WriteAllText(PulledFile, JsonSerializer.Serialize(new PulledInfo(version)));
        }
        finally
        {
            sftp.DeleteFile(offline);
        }
        logger.LogInformation("The live site now uses the new database");
    }

    private void CheckUnchangedSincePull(SftpClient sftp, bool force)
    {
        if (!File.Exists(PulledFile))
            throw new InvalidOperationException($"{paths.Root} wasn't pulled from the live site (no {Path.GetFileName(PulledFile)}); run 'pull' first.");
        var pulled = JsonSerializer.Deserialize<PulledInfo>(File.ReadAllText(PulledFile))!;
        var live = LiveVersion(sftp);
        if (live != pulled.Version && !force)
            throw new LiveSiteConflictException(
                $"The live data changed since this copy was pulled (now: {live}). Pushing would overwrite that work. " +
                "Pull and run again, or use --force to overwrite anyway.");
    }

    /// <summary>The live data version, "none" before the first push that wrote one.</summary>
    private string LiveVersion(SftpClient sftp) => sftp.Exists(VersionFile) ? sftp.ReadAllText(VersionFile).Trim() : "none";

    private LockInfo? ReadLock(SftpClient sftp)
    {
        if (!sftp.Exists(LockFile)) return null;
        try
        {
            return JsonSerializer.Deserialize<LockInfo>(sftp.ReadAllText(LockFile));
        }
        catch (JsonException)
        {
            return new LockInfo("(unreadable lock file)", DateTimeOffset.MinValue);
        }
    }

    private static void EnsureDirectory(SftpClient sftp, string path)
    {
        if (!sftp.Exists(path)) sftp.CreateDirectory(path);
    }

    private static IEnumerable<string[]> Partition(string[] files, int parts)
    {
        parts = Math.Clamp(parts, 1, 8);
        return Enumerable.Range(0, parts).Select(i => files.Where((_, j) => j % parts == i).ToArray()).Where(b => b.Length > 0);
    }
}
