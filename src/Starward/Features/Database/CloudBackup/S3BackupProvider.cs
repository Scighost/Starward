using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Starward.Features.Database.CloudBackup;

/// <summary>
/// Pure .NET AWS Signature Version 4 (AWS4-HMAC-SHA256) S3-compatible object storage backup provider.
/// Works with AWS S3, Cloudflare R2, Backblaze B2, MinIO, Aliyun OSS, Tencent COS, etc.
/// Zero third-party SDK dependencies, MIT-clean, never logs secret access keys or Authorization headers.
/// </summary>
internal sealed class S3BackupProvider : ICloudBackupProvider
{
    private const string EmptyPayloadHash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
    private const int MaxXmlResponseBytes = 10 * 1024 * 1024;
    private const int MaxListPages = 200;

    private readonly HttpClient _httpClient;
    private readonly Uri _endpointUri;
    private readonly string _region;
    private readonly string _bucket;
    private readonly string _prefix;
    private readonly string _accessKeyId;
    private readonly string _secretAccessKey;
    private readonly bool _forcePathStyle;

    public S3BackupProvider(
        HttpClient httpClient,
        string endpoint,
        string region,
        string bucket,
        string prefix,
        string accessKeyId,
        string secretAccessKey,
        bool forcePathStyle,
        bool allowInsecureHttp)
    {
        _httpClient = httpClient;
        if (string.IsNullOrWhiteSpace(endpoint) || !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out Uri? uri))
        {
            throw new ArgumentException(Lang.CloudBackup_InvalidEndpoint, nameof(endpoint));
        }
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            if (!allowInsecureHttp || !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(Lang.CloudBackup_S3Https);
            }
        }
        if (string.IsNullOrWhiteSpace(bucket))
        {
            throw new ArgumentException(Lang.CloudBackup_MissingBucket, nameof(bucket));
        }
        if (string.IsNullOrWhiteSpace(accessKeyId) || string.IsNullOrWhiteSpace(secretAccessKey))
        {
            throw new ArgumentException(Lang.CloudBackup_MissingKeys, nameof(accessKeyId));
        }

        _endpointUri = uri;
        _region = string.IsNullOrWhiteSpace(region) ? "auto" : region.Trim();
        _bucket = bucket.Trim().Trim('/');
        _prefix = NormalizePrefix(prefix);
        _accessKeyId = accessKeyId.Trim();
        _secretAccessKey = secretAccessKey.Trim();

        bool isIpOrLocalhost = IPAddress.TryParse(uri.Host, out _)
            || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);
        _forcePathStyle = forcePathStyle || isIpOrLocalhost;
    }

    public async Task TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        var query = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["list-type"] = "2",
            ["max-keys"] = "1",
        };
        if (!string.IsNullOrEmpty(_prefix))
        {
            query["prefix"] = _prefix;
        }
        using var req = CreateSignedRequest(HttpMethod.Get, objectKey: null, query, EmptyPayloadHash);
        using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.Forbidden || resp.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new UnauthorizedAccessException(string.Format(Lang.CloudBackup_S3Auth, (int)resp.StatusCode));
        }
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException(string.Format(Lang.CloudBackup_S3TestError, (int)resp.StatusCode, resp.ReasonPhrase));
        }
    }

    public async Task UploadAsync(string localFilePath, string remoteFileName, CancellationToken cancellationToken = default)
    {
        string safeName = SanitizeFileName(remoteFileName);
        string payloadHash = await ComputeFileSha256HexAsync(localFilePath, cancellationToken).ConfigureAwait(false);

        using var fs = new FileStream(localFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, useAsync: true);
        using var req = CreateSignedRequest(HttpMethod.Put, BuildObjectKey(safeName), query: null, payloadHash);
        req.Content = new StreamContent(fs);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        req.Content.Headers.ContentLength = fs.Length;

        using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException(string.Format(Lang.CloudBackup_S3Upload, (int)resp.StatusCode, resp.ReasonPhrase));
        }
    }

    public async Task<IReadOnlyList<CloudBackupItem>> ListBackupsAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<CloudBackupItem>();
        string? continuationToken = null;

        for (int page = 0; page < MaxListPages; page++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var query = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["delimiter"] = "/",
                ["list-type"] = "2",
                ["max-keys"] = "1000",
            };
            if (!string.IsNullOrEmpty(_prefix))
            {
                query["prefix"] = _prefix;
            }
            if (!string.IsNullOrEmpty(continuationToken))
            {
                query["continuation-token"] = continuationToken;
            }

            using var req = CreateSignedRequest(HttpMethod.Get, objectKey: null, query, EmptyPayloadHash);
            using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                throw new HttpRequestException(string.Format(Lang.CloudBackup_S3List, (int)resp.StatusCode, resp.ReasonPhrase));
            }

            string xml = await ReadBoundedStringAsync(resp.Content, MaxXmlResponseBytes, cancellationToken).ConfigureAwait(false);
            var doc = XDocument.Parse(xml);
            XNamespace ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;

            foreach (var contentEl in doc.Descendants(ns + "Contents"))
            {
                string? key = contentEl.Element(ns + "Key")?.Value;
                if (string.IsNullOrWhiteSpace(key) || key.EndsWith('/'))
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(_prefix) && !key.StartsWith(_prefix, StringComparison.Ordinal))
                {
                    continue;
                }
                string relKey = string.IsNullOrEmpty(_prefix) ? key : key[_prefix.Length..];
                if (relKey.Contains('/') || relKey.Contains('\\'))
                {
                    continue;
                }
                if (!relKey.StartsWith("StarwardDatabase_", StringComparison.OrdinalIgnoreCase)
                    || !relKey.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                long size = 0;
                long.TryParse(contentEl.Element(ns + "Size")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out size);

                DateTimeOffset lastMod = DateTimeOffset.MinValue;
                string? modStr = contentEl.Element(ns + "LastModified")?.Value;
                if (!string.IsNullOrWhiteSpace(modStr))
                {
                    DateTimeOffset.TryParse(modStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out lastMod);
                }
                results.Add(new CloudBackupItem(relKey, size, lastMod));
            }

            bool isTruncated = string.Equals(doc.Descendants(ns + "IsTruncated").FirstOrDefault()?.Value, "true", StringComparison.OrdinalIgnoreCase);
            continuationToken = doc.Descendants(ns + "NextContinuationToken").FirstOrDefault()?.Value;
            if (!isTruncated || string.IsNullOrEmpty(continuationToken))
            {
                break;
            }
        }

        return results.OrderByDescending(x => x.LastModifiedUtc).ThenByDescending(x => x.FileName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task DownloadAsync(string remoteFileName, string localDestPath, CancellationToken cancellationToken = default)
    {
        string safeName = SanitizeFileName(remoteFileName);
        using var req = CreateSignedRequest(HttpMethod.Get, BuildObjectKey(safeName), query: null, EmptyPayloadHash);
        using var resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException(string.Format(Lang.CloudBackup_S3Download, (int)resp.StatusCode, resp.ReasonPhrase));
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
        using var req = CreateSignedRequest(HttpMethod.Delete, BuildObjectKey(safeName), query: null, EmptyPayloadHash);
        using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode && resp.StatusCode != HttpStatusCode.NotFound)
        {
            throw new HttpRequestException(string.Format(Lang.CloudBackup_S3Delete, (int)resp.StatusCode, resp.ReasonPhrase));
        }
    }

    public async Task<IReadOnlyDictionary<string, CloudRemoteFileInfo>> ListRelativeFilesAsync(string remoteSubfolder, CancellationToken cancellationToken = default)
    {
        string subPrefix = BuildSubfolderPrefix(remoteSubfolder);
        var result = new Dictionary<string, CloudRemoteFileInfo>(StringComparer.OrdinalIgnoreCase);
        string? continuationToken = null;

        for (int page = 0; page < MaxListPages; page++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var query = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["list-type"] = "2",
                ["max-keys"] = "1000",
                ["prefix"] = subPrefix,
            };
            if (!string.IsNullOrEmpty(continuationToken))
            {
                query["continuation-token"] = continuationToken;
            }

            using var req = CreateSignedRequest(HttpMethod.Get, objectKey: null, query, EmptyPayloadHash);
            using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                throw new HttpRequestException(string.Format(Lang.CloudBackup_S3Screenshots, (int)resp.StatusCode, resp.ReasonPhrase));
            }

            string xml = await ReadBoundedStringAsync(resp.Content, MaxXmlResponseBytes, cancellationToken).ConfigureAwait(false);
            var doc = XDocument.Parse(xml);
            XNamespace ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;

            foreach (var contentEl in doc.Descendants(ns + "Contents"))
            {
                string? key = contentEl.Element(ns + "Key")?.Value;
                if (string.IsNullOrWhiteSpace(key) || key.EndsWith('/') || !key.StartsWith(subPrefix, StringComparison.Ordinal))
                {
                    continue;
                }
                string rel = key[subPrefix.Length..];
                if (string.IsNullOrWhiteSpace(rel))
                {
                    continue;
                }
                long size = 0;
                long.TryParse(contentEl.Element(ns + "Size")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out size);

                DateTimeOffset? lastMod = null;
                string? modStr = contentEl.Element(ns + "LastModified")?.Value;
                if (!string.IsNullOrWhiteSpace(modStr)
                    && DateTimeOffset.TryParse(modStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsedMod))
                {
                    lastMod = parsedMod.ToUniversalTime();
                }

                string? md5Hex = TryExtractHexMd5FromETag(contentEl.Element(ns + "ETag")?.Value);
                result[rel] = new CloudRemoteFileInfo(size, lastMod, md5Hex);
            }

            bool isTruncated = string.Equals(doc.Descendants(ns + "IsTruncated").FirstOrDefault()?.Value, "true", StringComparison.OrdinalIgnoreCase);
            continuationToken = doc.Descendants(ns + "NextContinuationToken").FirstOrDefault()?.Value;
            if (!isTruncated || string.IsNullOrEmpty(continuationToken))
            {
                break;
            }
        }

        return result;
    }

    private static string? TryExtractHexMd5FromETag(string? rawETag)
    {
        if (string.IsNullOrWhiteSpace(rawETag))
        {
            return null;
        }
        string cleaned = rawETag.Trim().Trim('"');
        if (cleaned.Length != 32)
        {
            return null;
        }
        foreach (char c in cleaned)
        {
            if (!Uri.IsHexDigit(c))
            {
                return null;
            }
        }
        return cleaned.ToLowerInvariant();
    }

    public async Task UploadRelativeFileAsync(string localFilePath, string remoteSubfolder, string relativePath, CancellationToken cancellationToken = default)
    {
        string[] relSegments = (relativePath ?? string.Empty)
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (relSegments.Length == 0 || relSegments.Any(s => s is "." or ".."))
        {
            throw new InvalidDataException(string.Format(Lang.CloudBackup_InvalidObjectPath, relativePath));
        }

        string objectKey = BuildSubfolderPrefix(remoteSubfolder) + string.Join('/', relSegments);
        string payloadHash = await ComputeFileSha256HexAsync(localFilePath, cancellationToken).ConfigureAwait(false);

        using var fs = new FileStream(localFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, useAsync: true);
        using var req = CreateSignedRequest(HttpMethod.Put, objectKey, query: null, payloadHash);
        req.Content = new StreamContent(fs);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue(GetMimeType(relSegments[^1]));
        req.Content.Headers.ContentLength = fs.Length;

        using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException(string.Format(Lang.CloudBackup_S3FileUpload, (int)resp.StatusCode, resp.ReasonPhrase));
        }
    }

    private string BuildSubfolderPrefix(string remoteSubfolder)
    {
        string cleanSub = NormalizePrefix(remoteSubfolder);
        return string.IsNullOrEmpty(_prefix) ? cleanSub : $"{_prefix}{cleanSub}";
    }

    private static async Task<string> ReadBoundedStringAsync(HttpContent content, int maxBytes, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is long declaredLen && declaredLen > maxBytes)
        {
            throw new InvalidDataException(string.Format(Lang.CloudBackup_S3Size, declaredLen));
        }
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > maxBytes)
            {
                throw new InvalidDataException(string.Format(Lang.CloudBackup_S3Limit, maxBytes));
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

    private HttpRequestMessage CreateSignedRequest(
        HttpMethod method,
        string? objectKey,
        SortedDictionary<string, string>? query,
        string payloadSha256Hex)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        string dateStamp = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        string host = _forcePathStyle ? _endpointUri.Host : $"{_bucket}.{_endpointUri.Host}";
        string hostHeader = _endpointUri.IsDefaultPort ? host : $"{host}:{_endpointUri.Port}";

        var pathSegments = new List<string>();
        string basePath = _endpointUri.AbsolutePath.Trim('/');
        if (!string.IsNullOrEmpty(basePath))
        {
            pathSegments.AddRange(basePath.Split('/', StringSplitOptions.RemoveEmptyEntries));
        }
        if (_forcePathStyle)
        {
            pathSegments.Add(_bucket);
        }
        if (!string.IsNullOrEmpty(objectKey))
        {
            pathSegments.AddRange(objectKey.Split('/', StringSplitOptions.RemoveEmptyEntries));
        }

        string canonicalUri = pathSegments.Count == 0
            ? "/"
            : "/" + string.Join('/', pathSegments.Select(AwsUriEncode));

        string canonicalQuery = query is { Count: > 0 }
            ? string.Join('&', query.Select(kv => $"{AwsUriEncode(kv.Key)}={AwsUriEncode(kv.Value)}"))
            : string.Empty;

        string fullUrl = $"{_endpointUri.Scheme}://{hostHeader}{canonicalUri}{(string.IsNullOrEmpty(canonicalQuery) ? "" : "?" + canonicalQuery)}";

        string canonicalHeaders = $"host:{hostHeader}\nx-amz-content-sha256:{payloadSha256Hex}\nx-amz-date:{amzDate}\n";
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";

        string canonicalRequest = $"{method.Method}\n{canonicalUri}\n{canonicalQuery}\n{canonicalHeaders}\n{signedHeaders}\n{payloadSha256Hex}";
        string canonicalRequestHash = ComputeSha256Hex(canonicalRequest);

        string credentialScope = $"{dateStamp}/{_region}/s3/aws4_request";
        string stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{credentialScope}\n{canonicalRequestHash}";

        byte[] signingKey = DeriveSigningKey(_secretAccessKey, dateStamp, _region, "s3");
        string signature = Convert.ToHexStringLower(HmacSha256(signingKey, stringToSign));

        var request = new HttpRequestMessage(method, fullUrl);
        request.Headers.TryAddWithoutValidation("Host", hostHeader);
        request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadSha256Hex);
        request.Headers.TryAddWithoutValidation(
            "Authorization",
            $"AWS4-HMAC-SHA256 Credential={_accessKeyId}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}");
        return request;
    }

    private string BuildObjectKey(string safeFileName)
    {
        return string.IsNullOrEmpty(_prefix) ? safeFileName : $"{_prefix}{safeFileName}";
    }

    private static string NormalizePrefix(string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
        {
            return string.Empty;
        }
        string clean = prefix.Replace('\\', '/').Trim().Trim('/');
        return string.IsNullOrEmpty(clean) ? string.Empty : clean + "/";
    }

    private static string SanitizeFileName(string fileName)
    {
        string name = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(name) || !string.Equals(name, fileName, StringComparison.Ordinal))
        {
            throw new InvalidDataException(string.Format(Lang.CloudBackup_InvalidObjectName, fileName));
        }
        return name;
    }

    private static byte[] DeriveSigningKey(string secretKey, string dateStamp, string region, string service)
    {
        byte[] kDate = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + secretKey), dateStamp);
        byte[] kRegion = HmacSha256(kDate, region);
        byte[] kService = HmacSha256(kRegion, service);
        return HmacSha256(kService, "aws4_request");
    }

    private static byte[] HmacSha256(byte[] key, string data)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
    }

    private static string ComputeSha256Hex(string text)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static async Task<string> ComputeFileSha256HexAsync(string filePath, CancellationToken cancellationToken)
    {
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        byte[] hash = await SHA256.HashDataAsync(fs, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    private static string AwsUriEncode(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (byte b in Encoding.UTF8.GetBytes(value))
        {
            if ((b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z') || (b >= '0' && b <= '9') || b == '_' || b == '-' || b == '~' || b == '.')
            {
                sb.Append((char)b);
            }
            else
            {
                sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }
        return sb.ToString();
    }
}
