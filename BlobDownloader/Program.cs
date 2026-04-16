using System.Collections.Concurrent;
using System.Text.Json;
using Azure.Identity;
using Azure.Storage.Blobs;

const string configFile = "appsettings.json";

if (!File.Exists(configFile))
{
    Console.Error.WriteLine($"Configuration file '{configFile}' not found in current directory.");
    Console.Error.WriteLine("See appsettings.sample.json for the expected format.");
    return 1;
}

var config = JsonSerializer.Deserialize<AppConfig>(
    File.ReadAllText(configFile),
    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

if (config is null)
{
    Console.Error.WriteLine("Failed to parse configuration file.");
    return 1;
}

if (string.IsNullOrWhiteSpace(config.StorageAccountName))
{
    Console.Error.WriteLine("StorageAccountName is required.");
    return 1;
}

if (string.IsNullOrWhiteSpace(config.ContainerName))
{
    Console.Error.WriteLine("ContainerName is required.");
    return 1;
}

if (config.Blobs is null || config.Blobs.Count == 0)
{
    Console.Error.WriteLine("Blobs list is empty. Nothing to download.");
    return 1;
}

var authMethod = config.AuthMethod?.ToLowerInvariant() ?? "rbac";
if (authMethod is not ("rbac" or "key"))
{
    Console.Error.WriteLine($"Invalid AuthMethod '{config.AuthMethod}'. Use 'rbac' or 'key'.");
    return 1;
}

if (authMethod == "key" && string.IsNullOrWhiteSpace(config.StorageAccountKey))
{
    Console.Error.WriteLine("StorageAccountKey is required when AuthMethod is 'key'.");
    return 1;
}

int parallelism = config.MaxParallelDownloads is > 0 ? config.MaxParallelDownloads.Value : 8;

// Build the BlobServiceClient
BlobServiceClient serviceClient;

if (authMethod == "key")
{
    var connectionString =
        $"DefaultEndpointsProtocol=https;" +
        $"AccountName={config.StorageAccountName};" +
        $"AccountKey={config.StorageAccountKey};" +
        $"EndpointSuffix=core.windows.net";
    serviceClient = new BlobServiceClient(connectionString);
    Console.WriteLine("Auth: Storage Account Key");
}
else
{
    var serviceUri = new Uri($"https://{config.StorageAccountName}.blob.core.windows.net");
    serviceClient = new BlobServiceClient(serviceUri, new DefaultAzureCredential());
    Console.WriteLine("Auth: RBAC (DefaultAzureCredential)");
}

Console.WriteLine($"Storage Account : {config.StorageAccountName}");
Console.WriteLine($"Container       : {config.ContainerName}");

var outputDir = config.OutputDirectory ?? "downloads";
Directory.CreateDirectory(outputDir);
Console.WriteLine($"Output directory: {Path.GetFullPath(outputDir)}");
Console.WriteLine($"Blobs to download: {config.Blobs.Count}");
Console.WriteLine($"Parallel workers : {parallelism}");
Console.WriteLine(new string('-', 60));

var containerClient = serviceClient.GetBlobContainerClient(config.ContainerName);
var blobs = config.Blobs.Where(b => !string.IsNullOrWhiteSpace(b)).ToList();

int total = blobs.Count;
int completed = 0;
var failures = new ConcurrentBag<(string Blob, string Reason)>();
var semaphore = new SemaphoreSlim(parallelism, parallelism);
var consoleLock = new object();

void PrintProgress(string blobPath, bool ok, string? error = null)
{
    int done = Interlocked.Increment(ref completed);
    lock (consoleLock)
    {
        Console.Write($"\r  [{done,6}/{total}] ");
        if (ok)
        {
            Console.Write("OK      ");
        }
        else
        {
            Console.Write($"FAILED  ");
        }
        // Show current blob (truncated if too long)
        var display = blobPath.Length > 50 ? "..." + blobPath[^47..] : blobPath;
        Console.Write(display.PadRight(50));
        if (done == total) Console.WriteLine(); // final newline
    }
}

var tasks = blobs.Select(async blobPath =>
{
    await semaphore.WaitAsync();
    try
    {
        var blobClient = containerClient.GetBlobClient(blobPath);
        var localPath = Path.Combine(outputDir, blobPath.Replace('/', Path.DirectorySeparatorChar));
        var localDir = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(localDir))
            Directory.CreateDirectory(localDir);

        await blobClient.DownloadToAsync(localPath);
        PrintProgress(blobPath, ok: true);
    }
    catch (Azure.RequestFailedException ex)
    {
        failures.Add((blobPath, $"{ex.Status} - {ex.ErrorCode}"));
        PrintProgress(blobPath, ok: false, ex.ErrorCode);
    }
    finally
    {
        semaphore.Release();
    }
});

await Task.WhenAll(tasks);

int succeeded = total - failures.Count;
Console.WriteLine(new string('-', 60));
Console.WriteLine($"Done. Succeeded: {succeeded}, Failed: {failures.Count}");

if (!failures.IsEmpty)
{
    Console.WriteLine();
    Console.WriteLine("Failed blobs:");
    foreach (var (blob, reason) in failures.OrderBy(f => f.Blob))
        Console.WriteLine($"  {blob}  ({reason})");
}

return failures.IsEmpty ? 0 : 2;

// --- Configuration model ---

record AppConfig
{
    public string? AuthMethod { get; init; }
    public string? StorageAccountName { get; init; }
    public string? StorageAccountKey { get; init; }
    public string? ContainerName { get; init; }
    public string? OutputDirectory { get; init; }
    public int? MaxParallelDownloads { get; init; }
    public List<string>? Blobs { get; init; }
}
