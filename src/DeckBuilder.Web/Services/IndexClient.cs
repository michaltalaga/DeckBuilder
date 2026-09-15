using System.Net.Http.Json;
using System.Text.Json;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using Microsoft.AspNetCore.Components.WebAssembly.Http;

namespace DeckBuilder.Web.Services;

/// <summary>Downloads the static card index (manifest, cards, meta, printing ids, shards) from the site's data folder.</summary>
public sealed class IndexClient
{
    private readonly HttpClient _http;
    private readonly AppState _state;
    private readonly BrowserServices _browser;
    private readonly Dictionary<string, Dictionary<string, PrintingEntry>?> _shards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _byId = new(StringComparer.OrdinalIgnoreCase);
    private ArenaIdMap? _arenaIds;
    private string? _arenaIdsVersion;
    private Task<ArenaIdMap>? _arenaIdsTask;

    public IndexClient(HttpClient http, AppState state, BrowserServices browser)
    {
        _http = http;
        _state = state;
        _browser = browser;
    }

    public IPrintingLookup Lookup => new ShardLookup(this);

    /// <summary>Downloads the Arena card ids (arena-ids.bin) once, on the first Arena import; empty when the index has none.</summary>
    public Task<ArenaIdMap> EnsureArenaIdsAsync(CancellationToken ct)
    {
        var version = _state.Manifest?.Version;
        if (_arenaIds is not null && _arenaIdsVersion == version) return Task.FromResult(_arenaIds);
        return _arenaIdsTask ??= LoadArenaIdsAsync(version, ct);
    }

    private async Task<ArenaIdMap> LoadArenaIdsAsync(string? version, CancellationToken ct)
    {
        try
        {
            var manifest = _state.Manifest;
            var map = manifest is null || manifest.ArenaIds.Path.Length == 0
                ? ArenaIdMap.Empty
                : ArenaIdMap.Parse(await _http.GetByteArrayAsync("data/" + manifest.ArenaIds.Path, ct));
            _arenaIds = map;
            _arenaIdsVersion = version;
            return map;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ArgumentException)
        {
            // Arena rows stay unmatched this time; the next import retries the download.
            return ArenaIdMap.Empty;
        }
        finally
        {
            _arenaIdsTask = null;
        }
    }

    public async Task LoadAsync(CancellationToken ct)
    {
        if (_state.IndexReady) return;
        try
        {
            _state.IndexStatus = "manifest";
            _state.IndexProgress = 0;
            _state.Notify();

            using var manifestRequest = new HttpRequestMessage(HttpMethod.Get, "data/manifest.json");
            manifestRequest.SetBrowserRequestCache(BrowserRequestCache.NoCache);
            using var manifestResponse = await _http.SendAsync(manifestRequest, ct);
            manifestResponse.EnsureSuccessStatusCode();
            var manifest = await manifestResponse.Content.ReadFromJsonAsync(IndexJsonContext.Default.IndexManifest, ct)
                           ?? throw new InvalidDataException("empty manifest");
            _state.Manifest = manifest;

            _state.IndexStatus = "cards";
            _state.Notify();
            using var cardsResponse = await _http.GetAsync("data/" + manifest.Cards.Path, HttpCompletionOption.ResponseHeadersRead, ct);
            cardsResponse.EnsureSuccessStatusCode();
            IndexDocument doc;
            await using (var stream = await cardsResponse.Content.ReadAsStreamAsync(ct))
            await using (var progress = new ProgressStream(stream, manifest.Cards.Bytes, p =>
                         {
                             _state.IndexProgress = p;
                             _state.Notify();
                         }))
            {
                doc = await JsonSerializer.DeserializeAsync(progress, IndexJsonContext.Default.IndexDocument, ct)
                      ?? throw new InvalidDataException("empty cards.json");
            }

            _state.IndexStatus = "meta";
            _state.Notify();
            var meta = await _http.GetFromJsonAsync("data/" + manifest.Meta.Path, IndexJsonContext.Default.IndexMeta, ct)
                       ?? throw new InvalidDataException("empty meta.json");

            _state.IndexStatus = "build";
            _state.Notify();
            await Task.Delay(1, ct);
            _state.Index = CardIndex.Build(doc, meta);
            _state.IndexError = null;
            _state.IndexProgress = 1;
            _state.IndexStatus = "ready";
            _state.Notify();

            _ = LoadPrintingIdsAsync(manifest, ct);
            _ = _browser.PruneDataCacheAsync(manifest.Version);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or JsonException or TaskCanceledException)
        {
            _state.IndexError = ex.Message;
            _state.IndexStatus = "error";
            _state.Notify();
        }
    }

    private async Task LoadPrintingIdsAsync(IndexManifest manifest, CancellationToken ct)
    {
        try
        {
            var bytes = await _http.GetByteArrayAsync("data/" + manifest.PrintingIds.Path, ct);
            _state.Index?.SetPrintingIds(bytes);
            _state.PrintingIdsLoaded = true;
            _state.Notify();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ArgumentException)
        {
            // Images fall back to nothing; the rest of the app works.
        }
    }

    /// <summary>Loads the printing shards of the given sets (only those that exist), at most six at a time.</summary>
    public async Task PreloadShardsAsync(IEnumerable<string> setCodes, CancellationToken ct)
    {
        var manifest = _state.Manifest;
        if (manifest is null) return;
        var known = new HashSet<string>(manifest.Sets, StringComparer.Ordinal);
        var todo = setCodes.Select(s => s.ToLowerInvariant()).Distinct().Where(s => known.Contains(s) && !_shards.ContainsKey(s)).ToList();
        using var gate = new SemaphoreSlim(6);
        var tasks = todo.Select(async set =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var shard = await _http.GetFromJsonAsync("data/" + manifest.Version + "/printings/" + set + ".json", IndexJsonContext.Default.DictionaryStringPrintingEntry, ct);
                lock (_shards)
                {
                    _shards[set] = shard;
                    if (shard is not null)
                        foreach (var entry in shard.Values) _byId.TryAdd(entry.P, entry.C);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException)
            {
                lock (_shards) _shards[set] = null;
            }
            finally
            {
                gate.Release();
            }
        });
        await Task.WhenAll(tasks);
    }

    private sealed class ShardLookup : IPrintingLookup
    {
        private readonly IndexClient _client;

        public ShardLookup(IndexClient client)
        {
            _client = client;
        }

        public bool HasSet(string setCode) => _client._state.Manifest?.Sets.Contains(setCode.ToLowerInvariant(), StringComparer.Ordinal) == true;

        public bool TryResolve(string setCode, string collectorNumber, out int cardId, out string printingId)
        {
            cardId = -1;
            printingId = "";
            if (!_client._shards.TryGetValue(setCode.ToLowerInvariant(), out var shard) || shard is null) return false;
            if (!shard.TryGetValue(collectorNumber, out var entry)) return false;
            cardId = entry.C;
            printingId = entry.P;
            return true;
        }

        public bool TryResolveId(string scryfallId, out int cardId) => _client._byId.TryGetValue(scryfallId, out cardId);
    }

    /// <summary>Reports the fraction of bytes read from a stream of known length.</summary>
    private sealed class ProgressStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _total;
        private readonly Action<double> _report;
        private long _read;
        private DateTime _last = DateTime.MinValue;

        public ProgressStream(Stream inner, long total, Action<double> report)
        {
            _inner = inner;
            _total = total;
            _report = report;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _total;
        public override long Position { get => _read; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = _inner.Read(buffer, offset, count);
            Advance(n);
            return n;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var n = await _inner.ReadAsync(buffer, cancellationToken);
            Advance(n);
            return n;
        }

        private void Advance(int n)
        {
            _read += n;
            var now = DateTime.UtcNow;
            if (_total > 0 && (now - _last).TotalMilliseconds > 100)
            {
                _last = now;
                _report(Math.Min(1.0, _read / (double)_total));
            }
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
