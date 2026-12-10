using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace SotfPerfInstaller.Core;

/// <summary>
/// Official downloads (GitHub release assets, pinned size + SHA-256). Normal use always talks to these URLs; the only way to change
/// them is the hidden test switch (<see cref="OverrideForTests"/>: --test-url-streamline / --test-url-redloader, self-test), never env vars.
/// </summary>
public static class Downloads
{
    public static readonly Uri OfficialStreamline = new("https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip");
    public static readonly Uri OfficialRedLoader = new("https://github.com/ToniMacaroni/RedLoader/releases/download/0.8.6/Redloader.zip");
    public const long StreamlineZipSize = 276016170, RedLoaderZipSize = 36770854;
    public const string StreamlineZipSha256 = "32041e51db0cab709a271b72a352281b690c2abbd669a827809401a5dd23956b";
    public const string RedLoaderZipSha256 = "1429bee2fe6a5b1b82bb06a447762b09e9faf077138966fbfe65c687123fd4eb";
    public static Uri StreamlineUrl { get; private set; } = OfficialStreamline;
    public static Uri RedLoaderUrl { get; private set; } = OfficialRedLoader;

    /// <summary>Hidden test switch only (self-test / --test-url-*): e.g. an unreachable address to simulate offline, or a local test server.</summary>
    public static void OverrideForTests(string? streamline, string? redloader)
    {
        StreamlineUrl = streamline != null ? new Uri(streamline) : OfficialStreamline;
        RedLoaderUrl = redloader != null ? new Uri(redloader) : OfficialRedLoader;
    }

    private static HttpClient NewClient() => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = true, MaxAutomaticRedirections = 8, ConnectTimeout = TimeSpan.FromSeconds(15),
        AutomaticDecompression = DecompressionMethods.None,
    })
    { Timeout = TimeSpan.FromSeconds(120), DefaultRequestHeaders = { { "User-Agent", "SotfPerfOverhaul-Setup/" + KnownBuilds.Current } } };

    public sealed record Result(bool Ok, List<PlanItem> Items, Txt Reason, long Bytes, bool UsedRange, int Requests);

    /// <summary>
    /// NVIDIA Streamline 2.14.16 runtime DLLs from the official SDK release zip. Prefers HTTP Range reads (only the zip's central directory
    /// and the 6 entries are fetched); falls back to the full 276 MB download (size + SHA-256 of the zip checked) if Range is not supported.
    /// Every DLL is then checked: pinned SHA-256 + valid NVIDIA Corporation signature. Never throws: Ok = false with the reason.
    /// </summary>
    public static Result FetchStreamline(string tempDir, Action<string> log, Action<double>? progress = null)
    {
        var dest = Path.Combine(tempDir, "sl-download");
        try
        {
            Directory.CreateDirectory(tempDir);
            using var http = NewClient();
            log($"Streamline: загрузка официального SDK / downloading the official SDK: {StreamlineUrl}");
            long bytes; bool range; int requests;
            using (var rs = HttpRangeStream.TryOpen(http, StreamlineUrl, log))
            {
                if (rs != null)
                {
                    if (rs.Length != StreamlineZipSize) throw new InstallerException($"неожиданный размер архива / unexpected archive size {rs.Length} (expected {StreamlineZipSize})");
                    using (var zip = new ZipArchive(rs, ZipArchiveMode.Read, leaveOpen: true)) StreamlineSdk.Extract(zip, dest, progress);
                    (bytes, range, requests) = (rs.BytesFetched, true, rs.Requests);
                    log($"Streamline: частичная загрузка (HTTP Range) / partial download: {bytes / 1048576.0:F1} MB из / of {StreamlineZipSize / 1048576.0:F0} MB, {requests} запросов / requests");
                }
                else
                {
                    var zipPath = Path.Combine(tempDir, "streamline-sdk-v2.14.16.zip");
                    DownloadFile(http, StreamlineUrl, zipPath, StreamlineZipSize, StreamlineZipSha256, progress);
                    using (var zip = ZipFile.OpenRead(zipPath)) StreamlineSdk.Extract(zip, dest, null);
                    File.Delete(zipPath);
                    (bytes, range, requests) = (StreamlineZipSize, false, 1);
                    log("Streamline: полный архив загружен, SHA-256 совпадает / full archive downloaded, SHA-256 matches");
                }
            }
            return new(true, ThirdParty.VerifyStreamline(dest, log), Txt.Empty, bytes, range, requests);
        }
        catch (Exception e) { return new(false, new(), Describe(e), 0, false, 0); }
    }

    /// <summary>Official RedLoader 0.8.6 release zip (full download, size + SHA-256 checked). Throws <see cref="InstallerException"/> with the reason.</summary>
    public static string DownloadRedLoader(string tempDir, Action<string> log, Action<double>? progress = null)
    {
        var path = Path.Combine(tempDir, "Redloader.zip");
        try
        {
            Directory.CreateDirectory(tempDir);
            using var http = NewClient();
            log($"RedLoader: загрузка / downloading {RedLoaderUrl}");
            DownloadFile(http, RedLoaderUrl, path, RedLoaderZipSize, RedLoaderZipSha256, progress);
            return path;
        }
        catch (Exception e) { var t = Describe(e); throw new InstallerException($"RedLoader 0.8.6: {t.Ru} / {t.En}", "redloader-download"); }
    }

    private static void DownloadFile(HttpClient http, Uri url, string path, long size, string sha256, Action<double>? progress)
    {
        using var resp = http.Send(new HttpRequestMessage(HttpMethod.Get, url), HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();
        using var src = resp.Content.ReadAsStream();
        using var sha = SHA256.Create();
        long total = 0;
        using (var dst = File.Create(path))
        {
            var buf = new byte[1 << 20];
            for (int n; (n = src.Read(buf, 0, buf.Length)) > 0;)
            {
                if ((total += n) > size) throw new InstallerException($"файл больше официального / larger than the official file ({size} bytes)");
                dst.Write(buf, 0, n); sha.TransformBlock(buf, 0, n, null, 0); progress?.Invoke((double)total / size);
            }
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        var hex = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
        if (total != size || hex != sha256)
            throw new InstallerException($"загруженный файл не совпадает с официальным / download does not match the official file (size {total}, SHA-256 {hex})");
    }

    /// <summary>Reason of a failed download / check, in both UI languages.</summary>
    public static Txt Describe(Exception e) => e switch
    {
        InstallerException ie => new(ie.Message, ie.Message),
        HttpRequestException h => new($"сервер недоступен ({h.Message})", $"server not reachable ({h.Message})"),
        TaskCanceledException => new("превышено время ожидания", "timed out"),
        IOException io => new($"ошибка передачи ({io.Message})", $"transfer error ({io.Message})"),
        _ => new(e.Message, e.Message),
    };
}

/// <summary>
/// Read-only, seekable view of a remote file through HTTP Range requests (1 MB blocks, small cache), so ZipArchive can read the central
/// directory and single entries without downloading the whole archive.
/// </summary>
public sealed class HttpRangeStream : Stream
{
    private const int Block = 1 << 20;
    private readonly HttpClient _http;
    private readonly Uri _origin;
    private Uri _url;
    private readonly long _length;
    private long _pos;
    private readonly Dictionary<long, byte[]> _cache = new();
    private readonly Queue<long> _order = new();
    public long BytesFetched { get; private set; }
    public int Requests { get; private set; }

    private HttpRangeStream(HttpClient http, Uri origin, Uri resolved, long length) { _http = http; _origin = origin; _url = resolved; _length = length; }

    /// <summary>Probes with "Range: bytes=0-0". 206 + total length -> stream (on the redirect target); 200 -> null (no Range support).</summary>
    public static HttpRangeStream? TryOpen(HttpClient http, Uri url, Action<string> log)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Range = new RangeHeaderValue(0, 0);
        using var resp = http.Send(req, HttpCompletionOption.ResponseHeadersRead);
        if (resp.StatusCode == HttpStatusCode.PartialContent && resp.Content.Headers.ContentRange is { HasLength: true, Length: > 0 } cr)
            return new HttpRangeStream(http, url, resp.RequestMessage?.RequestUri ?? url, cr.Length!.Value) { Requests = 1 };
        resp.EnsureSuccessStatusCode();
        log("Streamline: сервер не поддерживает Range — полная загрузка / server does not support Range — full download");
        return null;
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_pos >= _length || count <= 0) return 0;
        long bi = _pos / Block;
        var block = GetBlock(bi);
        int off = (int)(_pos - bi * Block), n = Math.Min(count, block.Length - off);
        Buffer.BlockCopy(block, off, buffer, offset, n);
        _pos += n;
        return n;
    }

    private byte[] GetBlock(long bi)
    {
        if (_cache.TryGetValue(bi, out var cached)) return cached;
        long start = bi * Block, end = Math.Min(_length, start + Block) - 1;
        byte[] b;
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, _url);
                req.Headers.Range = new RangeHeaderValue(start, end);
                using var resp = _http.Send(req, HttpCompletionOption.ResponseHeadersRead);
                if (resp.StatusCode != HttpStatusCode.PartialContent || resp.Content.Headers.ContentRange?.From != start)
                    throw new IOException($"HTTP {(int)resp.StatusCode} на запрос диапазона / for a range request");
                using var s = resp.Content.ReadAsStream();
                b = new byte[end - start + 1];
                for (int got = 0, r; got < b.Length; got += r)
                    if ((r = s.Read(b, got, b.Length - got)) <= 0) throw new IOException("ответ короче диапазона / short range response");
                Requests++; BytesFetched += b.Length;
                break;
            }
            catch (Exception) when (attempt < 2) { _url = _origin; }   // e.g. an expired signed CDN URL: resolve the redirect again
        }
        _cache[bi] = b; _order.Enqueue(bi);
        if (_order.Count > 16) _cache.Remove(_order.Dequeue());
        return b;
    }

    public override long Seek(long offset, SeekOrigin origin) =>
        _pos = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _pos + offset, _ => _length + offset };
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _length;
    public override long Position { get => _pos; set => _pos = value; }
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
