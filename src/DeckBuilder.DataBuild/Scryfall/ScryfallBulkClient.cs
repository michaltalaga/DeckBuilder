using System.Net.Http.Headers;
using System.Text.Json;

namespace DeckBuilder.DataBuild.Scryfall;

public sealed record BulkFile(string Type, string Path, string UpdatedAt);

/// <summary>Downloads Scryfall bulk files into a cache folder, skipping files whose updated_at has not changed.</summary>
public sealed class ScryfallBulkClient
{
    public const string ListingUrl = "https://api.scryfall.com/bulk-data";

    private readonly HttpClient _http;
    private readonly string _cacheDir;
    private readonly TextWriter _log;

    public ScryfallBulkClient(HttpClient http, string cacheDir, TextWriter log)
    {
        _http = http;
        _cacheDir = cacheDir;
        _log = log;
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("DeckBuilder/1.0 (+https://github.com/deckbuilder)");
        if (_http.DefaultRequestHeaders.Accept.Count == 0)
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _http.Timeout = TimeSpan.FromMinutes(30);
    }

    public async Task<BulkDataList?> TryGetListingAsync(CancellationToken ct)
    {
        try
        {
            await using var stream = await _http.GetStreamAsync(ListingUrl, ct);
            return await JsonSerializer.DeserializeAsync(stream, ScryfallJsonContext.Default.BulkDataList, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _log.WriteLine($"warning: bulk listing unavailable ({ex.Message})");
            return null;
        }
    }

    /// <summary>Returns the cached or freshly downloaded file for a bulk type.</summary>
    /// <param name="downloaded">Called with the bytes received so far while the file downloads.</param>
    public async Task<BulkFile> EnsureAsync(string type, BulkDataList? listing, bool force, bool offline, CancellationToken ct, Action<long>? downloaded = null)
    {
        Directory.CreateDirectory(_cacheDir);
        var path = Path.Combine(_cacheDir, type + ".jsonl.gz");
        var stampPath = Path.Combine(_cacheDir, type + ".updated_at");
        var cachedStamp = File.Exists(stampPath) ? (await File.ReadAllTextAsync(stampPath, ct)).Trim() : "";
        var haveCache = File.Exists(path) && cachedStamp.Length > 0;

        var item = listing?.Data.FirstOrDefault(d => d.Type == type);
        if (item is null)
        {
            if (haveCache)
            {
                _log.WriteLine($"{type}: using cached file ({cachedStamp})");
                return new BulkFile(type, path, cachedStamp);
            }
            if (offline) throw new InvalidOperationException($"{type}: no cached bulk file in {_cacheDir} and offline mode is on.");
            throw new InvalidOperationException(listing is null
                ? "Scryfall could not be reached to download the card data."
                : $"{type}: not present in the Scryfall bulk listing.");
        }

        if (!force && haveCache && cachedStamp == item.UpdatedAt)
        {
            _log.WriteLine($"{type}: cache is current ({cachedStamp})");
            return new BulkFile(type, path, cachedStamp);
        }
        if (offline)
        {
            if (haveCache)
            {
                _log.WriteLine($"{type}: offline, using cached file ({cachedStamp})");
                return new BulkFile(type, path, cachedStamp);
            }
            throw new InvalidOperationException($"{type}: no cached bulk file and offline mode is on.");
        }

        var uri = item.JsonlDownloadUri ?? item.DownloadUri
            ?? throw new InvalidOperationException($"{type}: listing has no download uri.");
        _log.WriteLine($"{type}: downloading {uri} ({item.CompressedSize / 1024 / 1024} MB)");
        var temp = path + ".part";
        await using (var response = await _http.GetStreamAsync(uri, ct))
        await using (var file = File.Create(temp))
        {
            var buffer = new byte[1 << 16];
            long received = 0;
            int read;
            while ((read = await response.ReadAsync(buffer, ct)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), ct);
                received += read;
                downloaded?.Invoke(received);
            }
        }
        File.Move(temp, path, overwrite: true);
        await File.WriteAllTextAsync(stampPath, item.UpdatedAt, ct);
        return new BulkFile(type, path, item.UpdatedAt);
    }
}
