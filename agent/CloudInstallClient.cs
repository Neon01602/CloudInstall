using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CloudInstall.Agent;

public sealed record CloudPackage(string Id, string Name, [property: JsonPropertyName("total_bytes")] long TotalBytes, [property: JsonPropertyName("created_at")] string CreatedAt)
{
    public override string ToString() => $"{Name}  ({FormatBytes(TotalBytes)})";
    private static string FormatBytes(long value) => value < 1024 ? $"{value} B" : value < 1024L*1024 ? $"{value/1024d:0.0} KB" : value < 1024L*1024*1024 ? $"{value/1024d/1024:0.0} MB" : $"{value/1024d/1024/1024:0.00} GB";
}
public sealed record CloudFile(string Id, [property: JsonPropertyName("relative_path")] string RelativePath, [property: JsonPropertyName("size_bytes")] long SizeBytes, [property: JsonPropertyName("content_type")] string? ContentType)
{
    public override string ToString() => $"{RelativePath}  ({SizeBytes:N0} bytes)";
}
internal sealed record PackagesResponse(List<CloudPackage> Packages);
internal sealed record FilesResponse(List<CloudFile> Files);
internal sealed record ReadUrlResponse(string Url, int ExpiresIn);

public sealed class CloudInstallClient : IDisposable
{
    private readonly HttpClient apiClient = new();
    private readonly HttpClient objectClient = new();
    private readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web);
    private string? token;

    public CloudInstallClient()
    {
        apiClient.Timeout = TimeSpan.FromSeconds(45);
        objectClient.Timeout = Timeout.InfiniteTimeSpan;
    }

    public async Task SignInAsync(string apiBase, string email, string password, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(apiBase.TrimEnd('/'), UriKind.Absolute, out var baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("Enter a valid HTTP or HTTPS API URL.");

        apiClient.BaseAddress = new Uri(baseUri.AbsoluteUri.TrimEnd('/') + "/");
        var response = await apiClient.PostAsJsonAsync("api/auth/login", new { email, password }, json, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Sign-in failed. Check the API URL, email and password.");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        token = document.RootElement.GetProperty("token").GetString() ?? throw new InvalidOperationException("The server did not return an access token.");
        apiClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public async Task<IReadOnlyList<CloudPackage>> GetPackagesAsync(CancellationToken cancellationToken = default)
    {
        var result = await apiClient.GetFromJsonAsync<PackagesResponse>("api/packages", json, cancellationToken);
        return result?.Packages ?? [];
    }

    public async Task<IReadOnlyList<CloudFile>> GetFilesAsync(string packageId, CancellationToken cancellationToken = default)
    {
        var result = await apiClient.GetFromJsonAsync<FilesResponse>($"api/packages/{Uri.EscapeDataString(packageId)}/files", json, cancellationToken);
        return result?.Files ?? [];
    }

    public async Task<long> ReadRangeAsync(string packageId, CloudFile file, long offset, long requestedLength, string cacheRoot, CancellationToken cancellationToken = default)
    {
        if (offset < 0 || offset >= file.SizeBytes || requestedLength < 0 || requestedLength > file.SizeBytes - offset)
            throw new ArgumentOutOfRangeException(nameof(requestedLength), "Choose a valid byte range within the file. Use 0 for length to read through the end of the file.");

        var length = requestedLength == 0 ? file.SizeBytes - offset : requestedLength;
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(requestedLength), "The requested range is empty.");

        var folder = Path.Combine(cacheRoot, packageId, file.Id);
        Directory.CreateDirectory(folder);
        var cachePath = Path.Combine(folder, $"{offset}-{length}.bin");
        if (File.Exists(cachePath) && new FileInfo(cachePath).Length == length)
            return length;

        var readInfo = await apiClient.GetFromJsonAsync<ReadUrlResponse>(
            $"api/packages/{Uri.EscapeDataString(packageId)}/files/{Uri.EscapeDataString(file.Id)}/read-url", json, cancellationToken)
            ?? throw new InvalidOperationException("The API did not return a read URL.");

        using var request = new HttpRequestMessage(HttpMethod.Get, readInfo.Url);
        request.Headers.Range = new RangeHeaderValue(offset, checked(offset + length - 1));
        using var response = await objectClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode != HttpStatusCode.PartialContent &&
            !(offset == 0 && length == file.SizeBytes && response.StatusCode == HttpStatusCode.OK))
            throw new InvalidOperationException($"Object storage did not return the requested byte range (HTTP {(int)response.StatusCode}).");

        var tempPath = cachePath + ".tmp";
        try
        {
            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var output = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await input.CopyToAsync(output, 1024 * 1024, cancellationToken);
                await output.FlushAsync(cancellationToken);
            }

            var actualLength = new FileInfo(tempPath).Length;
            if (actualLength != length)
                throw new InvalidOperationException($"Expected {length:N0} bytes but received {actualLength:N0}.");

            File.Move(tempPath, cachePath, true);
            return actualLength;
        }
        catch
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
            throw;
        }
    }

    public void Dispose() { apiClient.Dispose(); objectClient.Dispose(); }
}
