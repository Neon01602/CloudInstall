using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace CloudInstall.Uploader;

public sealed record PackageDto(string id, string name, long total_bytes)
{
    public override string ToString() => name;
}
public sealed class UploadJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string PackageId { get; set; } = "";
    public string SourcePath { get; set; } = "";
    public string RelativePath { get; set; } = "";
    public long SizeBytes { get; set; }
    public string UploadId { get; set; } = "";
    public string FileId { get; set; } = "";
    public int PartSize { get; set; }
    public List<UploadedPart> Parts { get; set; } = [];
    public string Status { get; set; } = "Pending";
    public string? Error { get; set; }
    public long UploadedBytes { get; set; }
}
public sealed class UploadedPart
{
    public int PartNumber { get; set; }
    public string ETag { get; set; } = "";
    public long Size { get; set; }
}
internal sealed record PackagesResponse(List<PackageDto> packages);
internal sealed record InitiateResponse(string fileId, string uploadId, int partSize);
internal sealed record PartUrlResponse(string url);

public sealed class UploadEngine : IDisposable
{
    private readonly HttpClient api = new() { Timeout = TimeSpan.FromMinutes(2) };
    private readonly HttpClient s3 = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web);
    private readonly string statePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CloudInstall", "Uploader", "queue.json");
    private readonly SemaphoreSlim runner = new(1, 1);
    private string apiBase = "http://13.50.241.205";
    private string? token;
    private bool stopping;

    public List<UploadJob> Jobs { get; private set; } = [];
    public event Action? Changed;
    public bool IsSignedIn => !string.IsNullOrWhiteSpace(token);

    public UploadEngine()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        try
        {
            if (File.Exists(statePath))
                Jobs = JsonSerializer.Deserialize<List<UploadJob>>(File.ReadAllText(statePath), json) ?? [];
        }
        catch { Jobs = []; }
    }

    public async Task SignInAsync(string baseUrl, string email, string password)
    {
        if (!Uri.TryCreate(baseUrl.TrimEnd('/'), UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https"))
            throw new InvalidOperationException("Enter a valid HTTP or HTTPS website URL.");
        apiBase = uri.AbsoluteUri.TrimEnd('/');
        using var response = await api.PostAsJsonAsync(apiBase + "/api/auth/login", new { email, password }, json);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Sign-in failed. Check your email and password.");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        token = doc.RootElement.GetProperty("token").GetString();
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("The API did not return a sign-in token.");
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public async Task<List<PackageDto>> GetPackagesAsync()
    {
        EnsureSignedIn();
        var result = await api.GetFromJsonAsync<PackagesResponse>(apiBase + "/api/packages", json);
        return result?.packages ?? [];
    }

    public void AddFolder(string packageId, string folder)
    {
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
        var root = Path.GetFullPath(folder);
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var info = new FileInfo(path);
            Jobs.Add(new UploadJob {
                PackageId = packageId,
                SourcePath = path,
                RelativePath = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'),
                SizeBytes = info.Length
            });
        }
        Save();
        Changed?.Invoke();
    }

    public async Task RunQueueAsync(CancellationToken cancellationToken)
    {
        await runner.WaitAsync(cancellationToken);
        try
        {
            stopping = false;
            while (!cancellationToken.IsCancellationRequested && !stopping)
            {
                var job = Jobs.FirstOrDefault(x => x.Status is "Pending" or "Retrying" or "Uploading");
                if (job is null) break;
                try
                {
                    job.Status = "Uploading";
                    job.Error = null;
                    Save(); Changed?.Invoke();
                    await UploadOneAsync(job, cancellationToken);
                    job.Status = "Completed";
                    job.UploadedBytes = job.SizeBytes;
                    Save(); Changed?.Invoke();
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    job.Status = "Retrying";
                    job.Error = ex.Message;
                    Save(); Changed?.Invoke();
                    await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken);
                }
            }
        }
        finally { runner.Release(); }
    }

    public void StopAfterCurrentPart() => stopping = true;

    private async Task UploadOneAsync(UploadJob job, CancellationToken ct)
    {
        EnsureSignedIn();
        if (!File.Exists(job.SourcePath)) throw new FileNotFoundException("The original source file is unavailable.", job.SourcePath);

        if (string.IsNullOrEmpty(job.UploadId))
        {
            var init = await SendJsonAsync<InitiateResponse>(
                $"/api/packages/{job.PackageId}/uploads/initiate",
                new { relativePath = job.RelativePath, sizeBytes = job.SizeBytes, contentType = "application/octet-stream" }, ct);
            job.FileId = init.fileId;
            job.UploadId = init.uploadId;
            job.PartSize = init.partSize;
            Save(); Changed?.Invoke();
        }

        var partSize = job.PartSize > 0 ? job.PartSize : 64 * 1024 * 1024;
        var partCount = checked((int)((job.SizeBytes + partSize - 1) / partSize));
        for (var number = 1; number <= partCount; number++)
        {
            ct.ThrowIfCancellationRequested();
            if (job.Parts.Any(p => p.PartNumber == number)) continue;

            var start = (long)(number - 1) * partSize;
            var length = Math.Min((long)partSize, job.SizeBytes - start);
            var signed = await SendJsonAsync<PartUrlResponse>(
                $"/api/packages/{job.PackageId}/uploads/{job.FileId}/part-url",
                new { uploadId = job.UploadId, partNumber = number }, ct);

            using var source = new FileStream(job.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            source.Position = start;
            using var segment = new SegmentStream(source, length);
            using var request = new HttpRequestMessage(HttpMethod.Put, signed.url);
            request.Content = new StreamContent(segment, 1024 * 1024);
            request.Content.Headers.ContentLength = length;
            using var response = await s3.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            var etag = response.Headers.ETag?.ToString();\n            if (string.IsNullOrWhiteSpace(etag) && response.Headers.TryGetValues("ETag", out var values)) etag = values.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(etag)) throw new InvalidOperationException("S3 did not return an ETag for an uploaded part.");

            job.Parts.Add(new UploadedPart { PartNumber = number, ETag = etag, Size = length });
            job.UploadedBytes = job.Parts.Sum(p => p.Size);
            Save(); Changed?.Invoke();
        }

        var completeParts = job.Parts.OrderBy(p => p.PartNumber)
            .Select(p => new { partNumber = p.PartNumber, etag = p.ETag }).ToArray();
        await SendJsonAsync<object>(
            $"/api/packages/{job.PackageId}/uploads/{job.FileId}/complete",
            new { uploadId = job.UploadId, parts = completeParts }, ct);
    }

    private async Task<T> SendJsonAsync<T>(string path, object body, CancellationToken ct)
    {
        using var response = await api.PostAsJsonAsync(apiBase + path, body, json, ct);
        var raw = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"CloudInstall API returned {(int)response.StatusCode}: {raw}");
        return JsonSerializer.Deserialize<T>(raw, json) ?? throw new InvalidOperationException("The API returned an empty response.");
    }

    private void EnsureSignedIn()
    {
        if (!IsSignedIn) throw new InvalidOperationException("Sign in again to resume queued uploads.");
    }

    private void Save()
    {
        var temp = statePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(Jobs, json));
        File.Move(temp, statePath, true);
    }

    public void Dispose()
    {
        stopping = true;
        api.Dispose();
        s3.Dispose();
        runner.Dispose();
    }

    private sealed class SegmentStream(Stream inner, long remaining) : Stream
    {
        private long left = remaining;
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => remaining;
        public override long Position { get => remaining - left; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (left <= 0) return 0;
            var read = inner.Read(buffer, offset, (int)Math.Min(count, left));
            left -= read; return read;
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (left <= 0) return 0;
            var read = await inner.ReadAsync(buffer[..(int)Math.Min(buffer.Length, left)], cancellationToken);
            left -= read; return read;
        }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { base.Dispose(disposing); }
    }
}
