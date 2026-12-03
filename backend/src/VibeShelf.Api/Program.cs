using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using VibeShelf.Api;
using VibeShelf.Core;
using VibeShelf.Core.Data;

var builder = WebApplication.CreateBuilder(args);

// A relative DataDirectory (App_Data in production) is relative to the app, not the IIS worker's cwd.
var configuredData = builder.Configuration["DataDirectory"];
var paths = DataPaths.Resolve(string.IsNullOrWhiteSpace(configuredData)
    ? null
    : Path.Combine(builder.Environment.ContentRootPath, configuredData));
builder.Services.AddSingleton(paths);
builder.Services.AddDbContext<VibeShelfDb>(o => o
    .UseSqlite($"Data Source={paths.Database}")
    .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);
builder.Services.AddProblemDetails();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<BookCatalog>();
// Production serves images, thumbnails and covers from the Azure blob container; locally (unset)
// this app serves them from the data directory.
var mediaBase = builder.Configuration["Images:BaseUrl"] ?? "";

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    // Creates the database on first start and applies new migrations after a deploy.
    await scope.ServiceProvider.GetRequiredService<VibeShelfDb>().Database.MigrateAsync();
}

// Counts and sorts the books in the background now, so the first visitor to the books page doesn't wait for it.
_ = app.Services.GetRequiredService<BookCatalog>().Get(nsfw: false);

app.UseExceptionHandler();

if (string.IsNullOrWhiteSpace(mediaBase))
{
    foreach (var (dir, path) in new[] { (paths.Images, "/images"), (paths.Thumbs, "/thumbs"), (paths.Covers, "/covers") })
    {
        Directory.CreateDirectory(dir);
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(dir),
            RequestPath = path,
            OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "public, max-age=604800, immutable",
        });
    }
}

app.MapVibeShelfApi(mediaBase);

// In production the SvelteKit build (adapter-static) is copied to wwwroot and served from here.
if (Directory.Exists(Path.Combine(app.Environment.ContentRootPath, "wwwroot")))
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.MapFallback("/api/{**rest}", () => Results.NotFound());
    app.MapFallbackToFile("index.html");
}

app.Run();
