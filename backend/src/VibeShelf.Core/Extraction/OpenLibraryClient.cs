using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace VibeShelf.Core.Extraction;

public record OpenLibraryWork(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("author_name")] IReadOnlyList<string>? AuthorNames,
    [property: JsonPropertyName("first_publish_year")] int? FirstPublishYear,
    [property: JsonPropertyName("cover_i")] long? CoverId,
    [property: JsonPropertyName("edition_count")] int EditionCount,
    [property: JsonPropertyName("readinglog_count")] int ReadingLogCount)
{
    [JsonIgnore]
    public IReadOnlyList<string> Authors => AuthorNames ?? [];
}

/// <summary>Thin client for https://openlibrary.org/dev/docs/api/search.</summary>
public class OpenLibraryClient(HttpClient http, ILogger<OpenLibraryClient> logger)
{
    private const string Fields = "key,title,author_name,first_publish_year,cover_i,edition_count,readinglog_count";

    public async Task<IReadOnlyList<OpenLibraryWork>> SearchAsync(string title, string? author, CancellationToken ct = default)
    {
        var url = $"https://openlibrary.org/search.json?title={Uri.EscapeDataString(title)}&limit=10&fields={Fields}";
        if (!string.IsNullOrWhiteSpace(author)) url += $"&author={Uri.EscapeDataString(author)}";

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await http.GetAsync(url, ct);
                if ((int)response.StatusCode == 429 || (int)response.StatusCode >= 500)
                    throw new HttpRequestException($"HTTP {(int)response.StatusCode}", null, response.StatusCode);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                var result = await JsonSerializer.DeserializeAsync<SearchResponse>(stream, cancellationToken: ct);
                return result?.Docs ?? [];
            }
            catch (Exception ex) when (attempt < 4 && ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                logger.LogWarning("Open Library search failed for {Title} ({Error}); retry {Attempt}", title, ex.Message, attempt);
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct);
            }
        }
    }

    private record SearchResponse([property: JsonPropertyName("docs")] List<OpenLibraryWork> Docs);
}
