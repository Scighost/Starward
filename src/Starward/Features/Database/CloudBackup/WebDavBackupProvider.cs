using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Starward.Features.Database.CloudBackup;

/// <summary>
/// Pure .NET RFC 4918 WebDAV backup provider (Nutstore / Nextcloud / OwnCloud / Alist / NAS).
/// Zero third-party dependencies, MIT-clean, enforces HTTPS unless explicitly opted in for local LAN servers.
/// </summary>
internal sealed class WebDavBackupProvider : ICloudBackupProvider
{
    private const int MaxXmlResponseBytes = 10 * 1024 * 1024;
    private static readonly HttpMethod PropFindMethod = new("PROPFIND");
    private static readonly HttpMethod MkColMethod = new("MKCOL");

    private readonly HttpClient _httpClient;
    private readonly Uri _baseUri;
    private readonly string[] _remoteSegments;
    private readonly AuthenticationHeaderValue? _authHeader;

    public WebDavBackupProvider(
        HttpClient httpClient,
        string endpoint,
        string username,
        string password,
        string remotePath,
        bool allowInsecureHttp)
    {
        _httpClient = httpClient;
        if (string.IsNullOrWhiteSpace(endpoint) || !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out Uri? uri))
        {
            throw new ArgumentException(Lang.CloudBackup_InvalidWebDav, nameof(endpoint));
        }
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            if (!allowInsecureHttp || !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(Lang.CloudBackup_WebDavHttps);
            }
        }

        string normalizedBase = uri.AbsoluteUri.TrimEnd('/') + "/";
        _baseUri = new Uri(normalizedBase, UriKind.Absolute);
        _remoteSegments = (remotePath ?? string.Empty)
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => s is not "." and not "..")
            .ToArray();

        if (!string.IsNullOrWhiteSpace(username) || !string.IsNullOrEmpty(password))
        {
            byte[] raw = Encoding.UTF8.GetBytes($"{username}:{password}");
            _authHeader = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(raw));
        }
    }

    public async Task TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        await EnsureRemoteDirectoryAsync(cancellationToken).ConfigureAwait(false);
        using var req = CreateRequest(PropFindMethod, BuildDirectoryUri());
        req.Headers.Add("Depth", "0");
        req.Content = new StringContent(
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:resourcetype/></d:prop></d:propfind>",
            Encoding.UTF8,
            "application/xml");

        using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
        {
            throw new UnauthorizedAccessException(string.Format(Lang.CloudBackup_WebDavAuth, (int)resp.StatusCode));
        }
        if ((int)resp.StatusCode is >= 200 and < 300 or 207)
        {
            return;
        }
        throw new HttpRequestException(string.Format(Lang.CloudBackup_WebDavTestError, (int)resp.StatusCode, resp.ReasonPhrase));
    }

    public async Task UploadAsync(string localFilePath, string remoteFileName, CancellationToken cancellationToken = default)
    {
        string safeName = SanitizeFileName(remoteFileName);
        await EnsureRemoteDirectoryAsync(cancellationToken).ConfigureAwait(false);

        using var fs = new FileStream(localFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, useAsync: true);
        using var req = CreateRequest(HttpMethod.Put, BuildFileUri(safeName));
        req.Content = new StreamContent(fs);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        req.Content.Headers.ContentLength = fs.Length;

        using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException(string.Format(Lang.CloudBackup_WebDavUpload, (int)resp.StatusCode, resp.ReasonPhrase));
        }
    }

    public async Task<IReadOnlyList<CloudBackupItem>> ListBackupsAsync(CancellationToken cancellationToken = default)
    {
        using var req = CreateRequest(PropFindMethod, BuildDirectoryUri());
        req.Headers.Add("Depth", "1");
        req.Content = new StringContent(
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:getcontentlength/><d:getlastmodified/><d:resourcetype/></d:prop></d:propfind>",
            Encoding.UTF8,
            "application/xml");

        using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return Array.Empty<CloudBackupItem>();
        }
        if (!resp.IsSuccessStatusCode && (int)resp.StatusCode != 207)
        {
            throw new HttpRequestException(string.Format(Lang.CloudBackup_WebDavList, (int)resp.StatusCode, resp.ReasonPhrase));
        }

        string xml = await ReadBoundedStringAsync(resp.Content, MaxXmlResponseBytes, cancellationToken).ConfigureAwait(false);
        var doc = XDocument.Parse(xml);
        XNamespace dav = "DAV:";
        var results = new List<CloudBackupItem>();

        foreach (var responseEl in doc.Descendants(dav + "response"))
        {
            string? href = responseEl.Element(dav + "href")?.Value;
            if (string.IsNullOrWhiteSpace(href))
            {
                continue;
            }
            if (responseEl.Descendants(dav + "collection").Any() || href.EndsWith('/'))
            {
                continue;
            }
            string hrefPath = Uri.TryCreate(href, UriKind.Absolute, out Uri? absHref) ? absHref.AbsolutePath : href;
            string decodedPath = Uri.UnescapeDataString(hrefPath).TrimEnd('/');
            string fileName = Path.GetFileName(decodedPath);
            if (!fileName.StartsWith("StarwardDatabase_", StringComparison.OrdinalIgnoreCase)
                || !fileName.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            long size = 0;
            string? lenStr = responseEl.Descendants(dav + "getcontentlength").FirstOrDefault()?.Value;
            long.TryParse(lenStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out size);

            DateTimeOffset lastMod = DateTimeOffset.MinValue;
            string? modStr = responseEl.Descendants(dav + "getlastmodified").FirstOrDefault()?.Value;
            if (!string.IsNullOrWhiteSpace(modStr))
            {
                DateTimeOffset.TryParse(modStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out lastMod);
            }
            results.Add(new CloudBackupItem(fileName, size, lastMod));
        }

        return results.OrderByDescending(x => x.LastModifiedUtc).ThenByDescending(x => x.FileName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task DownloadAsync(string remoteFileName, string localDestPath, CancellationToken cancellationToken = default)
    {
        string safeName = SanitizeFileName(remoteFileName);
        using var req = CreateRequest(HttpMethod.Get, BuildFileUri(safeName));
        using var resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException(string.Format(Lang.CloudBackup_WebDavDownload, (int)resp.StatusCode, resp.ReasonPhrase));
        }

        string? parent = Path.GetDirectoryName(localDestPath);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            Directory.CreateDirectory(parent);
        }
        string tempPath = localDestPath + ".tmp";
        try
        {
            await using (var netStream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true))
            {
                await netStream.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
            }
            File.Move(tempPath, localDestPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
    }

    public async Task DeleteAsync(string remoteFileName, CancellationToken cancellationToken = default)
    {
        string safeName = SanitizeFileName(remoteFileName);
        using var req = CreateRequest(HttpMethod.Delete, BuildFileUri(safeName));
        using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode && resp.StatusCode != HttpStatusCode.NotFound)
        {
            throw new HttpRequestException(string.Format(Lang.CloudBackup_WebDavDelete, (int)resp.StatusCode, resp.ReasonPhrase));
        }
    }

    public async Task<IReadOnlyDictionary<string, CloudRemoteFileInfo>> ListRelativeFilesAsync(string remoteSubfolder, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, CloudRemoteFileInfo>(StringComparer.OrdinalIgnoreCase);
        string[] subSegments = SanitizeRelativeSegments(remoteSubfolder);
        var queue = new Queue<string[]>();
        queue.Enqueue(Array.Empty<string>());

        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string[] currentRel = queue.Dequeue();
            Uri dirUri = BuildSubdirectoryUri(subSegments.Concat(currentRel).ToArray());

            using var req = CreateRequest(PropFindMethod, dirUri);
            req.Headers.Add("Depth", "1");
            req.Content = new StringContent(
                "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:getcontentlength/><d:getlastmodified/><d:resourcetype/></d:prop></d:propfind>",
                Encoding.UTF8,
                "application/xml");

            using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                continue;
            }
            if (!resp.IsSuccessStatusCode && (int)resp.StatusCode != 207)
            {
                throw new HttpRequestException(string.Format(Lang.CloudBackup_WebDavFiles, (int)resp.StatusCode, resp.ReasonPhrase));
            }

            string xml = await ReadBoundedStringAsync(resp.Content, MaxXmlResponseBytes, cancellationToken).ConfigureAwait(false);
            var doc = XDocument.Parse(xml);
            XNamespace dav = "DAV:";
            string dirPathDecoded = Uri.UnescapeDataString(dirUri.AbsolutePath).TrimEnd('/');

            foreach (var responseEl in doc.Descendants(dav + "response"))
            {
                string? href = responseEl.Element(dav + "href")?.Value;
                if (string.IsNullOrWhiteSpace(href))
                {
                    continue;
                }
                string hrefPath = Uri.TryCreate(href, UriKind.Absolute, out Uri? absHref) ? absHref.AbsolutePath : href;
                string decodedPath = Uri.UnescapeDataString(hrefPath).TrimEnd('/');
                if (string.Equals(decodedPath, dirPathDecoded, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string itemName = Path.GetFileName(decodedPath);
                if (string.IsNullOrWhiteSpace(itemName) || itemName is "." or "..")
                {
                    continue;
                }

                bool isCollection = responseEl.Descendants(dav + "collection").Any() || href.EndsWith('/');
                string[] nextRel = currentRel.Concat([itemName]).ToArray();
                if (isCollection)
                {
                    if (nextRel.Length <= 6)
                    {
                        queue.Enqueue(nextRel);
                    }
                }
                else
                {
                    long size = 0;
                    string? lenStr = responseEl.Descendants(dav + "getcontentlength").FirstOrDefault()?.Value;
                    long.TryParse(lenStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out size);

                    DateTimeOffset? lastMod = null;
                    string? modStr = responseEl.Descendants(dav + "getlastmodified").FirstOrDefault()?.Value;
                    if (!string.IsNullOrWhiteSpace(modStr)
                        && DateTimeOffset.TryParse(modStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsedMod))
                    {
                        lastMod = parsedMod.ToUniversalTime();
                    }
                    result[string.Join('/', nextRel)] = new CloudRemoteFileInfo(size, lastMod);
                }
            }
        }

        return result;
    }

    public async Task UploadRelativeFileAsync(string localFilePath, string remoteSubfolder, string relativePath, CancellationToken cancellationToken = default)
    {
        string[] subSegments = SanitizeRelativeSegments(remoteSubfolder);
        string[] relSegments = SanitizeRelativeSegments(relativePath);
        string[] parentSegments = subSegments.Concat(relSegments[..^1]).ToArray();
        await EnsureRemoteSegmentsAsync(_remoteSegments.Concat(parentSegments).ToArray(), cancellationToken).ConfigureAwait(false);

        Uri fileUri = new(BuildSubdirectoryUri(parentSegments), Uri.EscapeDataString(relSegments[^1]));
        using var fs = new FileStream(localFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, useAsync: true);
        using var req = CreateRequest(HttpMethod.Put, fileUri);
        req.Content = new StreamContent(fs);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue(GetMimeType(relSegments[^1]));
        req.Content.Headers.ContentLength = fs.Length;

        using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException(string.Format(Lang.CloudBackup_WebDavFileUpload, (int)resp.StatusCode, resp.ReasonPhrase));
        }
    }

    private readonly HashSet<string> _ensuredDirs = new(StringComparer.OrdinalIgnoreCase);

    private Task EnsureRemoteDirectoryAsync(CancellationToken cancellationToken)
    {
        return EnsureRemoteSegmentsAsync(_remoteSegments, cancellationToken);
    }

    private async Task EnsureRemoteSegmentsAsync(string[] segments, CancellationToken cancellationToken)
    {
        if (segments.Length == 0)
        {
            return;
        }
        var current = new StringBuilder(_baseUri.AbsoluteUri);
        foreach (string seg in segments)
        {
            current.Append(Uri.EscapeDataString(seg)).Append('/');
            string dirUrl = current.ToString();
            if (_ensuredDirs.Contains(dirUrl))
            {
                continue;
            }
            using var req = CreateRequest(MkColMethod, new Uri(dirUrl, UriKind.Absolute));
            using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
            {
                throw new UnauthorizedAccessException(string.Format(Lang.CloudBackup_WebDavFolderAuth, (int)resp.StatusCode));
            }
            // RFC 4918: 201 Created, 405 Method Not Allowed (already exists), 301/302 (trailing slash redirect).
            // 409 Conflict indicates a missing parent collection and must NOT be treated as already-exists.
            if (!resp.IsSuccessStatusCode
                && resp.StatusCode != HttpStatusCode.MethodNotAllowed
                && resp.StatusCode != HttpStatusCode.MovedPermanently
                && resp.StatusCode != HttpStatusCode.Found)
            {
                throw new HttpRequestException(string.Format(Lang.CloudBackup_WebDavCreate, (int)resp.StatusCode, resp.ReasonPhrase));
            }
            _ensuredDirs.Add(dirUrl);
        }
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, Uri uri)
    {
        var req = new HttpRequestMessage(method, uri);
        if (_authHeader is not null)
        {
            req.Headers.Authorization = _authHeader;
        }
        return req;
    }

    private Uri BuildDirectoryUri()
    {
        if (_remoteSegments.Length == 0)
        {
            return _baseUri;
        }
        string joined = string.Join('/', _remoteSegments.Select(Uri.EscapeDataString)) + "/";
        return new Uri(_baseUri, joined);
    }

    private Uri BuildSubdirectoryUri(string[] extraSegments)
    {
        string[] all = _remoteSegments.Concat(extraSegments).ToArray();
        if (all.Length == 0)
        {
            return _baseUri;
        }
        string joined = string.Join('/', all.Select(Uri.EscapeDataString)) + "/";
        return new Uri(_baseUri, joined);
    }

    private Uri BuildFileUri(string safeFileName)
    {
        return new Uri(BuildDirectoryUri(), Uri.EscapeDataString(safeFileName));
    }

    private static string SanitizeFileName(string fileName)
    {
        string name = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(name) || !string.Equals(name, fileName, StringComparison.Ordinal))
        {
            throw new InvalidDataException(string.Format(Lang.CloudBackup_InvalidRemoteName, fileName));
        }
        return name;
    }

    private static string[] SanitizeRelativeSegments(string relativePath)
    {
        string[] segments = (relativePath ?? string.Empty)
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or ".."))
        {
            throw new InvalidDataException(string.Format(Lang.CloudBackup_InvalidPath, relativePath));
        }
        return segments;
    }

    private static async Task<string> ReadBoundedStringAsync(HttpContent content, int maxBytes, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is long declaredLen && declaredLen > maxBytes)
        {
            throw new InvalidDataException(string.Format(Lang.CloudBackup_WebDavSize, declaredLen));
        }
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > maxBytes)
            {
                throw new InvalidDataException(string.Format(Lang.CloudBackup_WebDavLimit, maxBytes));
            }
            ms.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static string GetMimeType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".avif" => "image/avif",
        ".jxl" => "image/jxl",
        ".jxr" => "image/jxr",
        ".heic" => "image/heic",
        ".bmp" => "image/bmp",
        _ => "application/octet-stream",
    };
}
