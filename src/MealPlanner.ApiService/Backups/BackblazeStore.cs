using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;

namespace MealPlanner.ApiService.Backups;

/// <summary>Where Backblaze B2 keeps our backups. The AppHost fills it in from the parameters that start with <c>b2-</c>.</summary>
public sealed class BackblazeOptions
{
    /// <summary>The bucket's own "Endpoint" on Backblaze's website, such as <c>s3.us-west-004.backblazeb2.com</c>.</summary>
    public string? Endpoint { get; set; }
    public string? Bucket { get; set; }
    public string? KeyId { get; set; }
    public string? ApplicationKey { get; set; }

    /// <summary>Asks Backblaze to store each file encrypted, also when that is off for the bucket. The tests' stand-in can't.</summary>
    public bool EncryptAtRest { get; set; } = true;

    /// <summary>The Aspire parameters that still need a value. All four: nobody has set it up.</summary>
    public string[] Missing =>
        [.. new[] { ("b2-endpoint", Endpoint), ("b2-bucket", Bucket), ("b2-key-id", KeyId), ("b2-application-key", ApplicationKey) }
            .Where(p => string.IsNullOrWhiteSpace(p.Item2)).Select(p => p.Item1)];
}

/// <summary>A backup in the bucket. Its name says when it was made and of which database.</summary>
public sealed record StoredBackup(string Name, DateTimeOffset MadeAt, string Database, long Bytes);

/// <summary>Backblaze didn't do what we asked. The message is for the person who runs the app.</summary>
public sealed class BackblazeException(string message, Exception inner) : Exception(message, inner);

/// <summary>
/// Our backups in a Backblaze B2 bucket. B2 speaks the same language as Amazon S3, so this uses Amazon's library with Backblaze's
/// address. It only sees files whose names it made up itself, so the bucket can hold other things too.
/// </summary>
public sealed partial class BackblazeStore(IOptions<BackblazeOptions> options) : IDisposable
{
    private const string Folder = "palm-and-pine/";
    private readonly Lazy<AmazonS3Client> _client = new(() => Connect(options.Value));

    public string Bucket => options.Value.Bucket?.Trim() ?? "";
    public string[] Missing => options.Value.Missing;
    public bool IsSetUp => Missing.Length == 0;

    public static string NameFor(DateTimeOffset madeAt, string database) => $"{madeAt.UtcDateTime:yyyy-MM-dd'T'HHmmss'Z'}_{database}.zip";

    [GeneratedRegex(@"^(\d{4}-\d\d-\d\dT\d{6}Z)_([0-9a-f]{0,8})\.zip\z", RegexOptions.CultureInvariant)]
    private static partial Regex OurName { get; }

    public static StoredBackup? Read(string name, long bytes) =>
        OurName.Match(name) is { Success: true } match && DateTimeOffset.TryParseExact(match.Groups[1].Value, "yyyy-MM-dd'T'HHmmss'Z'",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var madeAt)
            ? new(name, madeAt, match.Groups[2].Value, bytes) : null;

    /// <summary>Newest first.</summary>
    public Task<List<StoredBackup>> ListAsync(CancellationToken ct) => AskAsync(async client =>
    {
        var found = new List<StoredBackup>();
        var request = new ListObjectsV2Request { BucketName = Bucket, Prefix = Folder };
        ListObjectsV2Response page;
        do
        {
            page = await client.ListObjectsV2Async(request, ct);
            found.AddRange((page.S3Objects ?? []).Select(o => Read(o.Key[Folder.Length..], o.Size ?? 0)).OfType<StoredBackup>());
            request.ContinuationToken = page.NextContinuationToken;
        }
        while (page.IsTruncated == true);
        return found.OrderByDescending(b => b.MadeAt).ToList();
    });

    public Task SaveAsync(string name, string file, CancellationToken ct) => AskAsync(client => client.PutObjectAsync(new()
    {
        BucketName = Bucket,
        Key = Folder + name,
        FilePath = file,
        ContentType = "application/zip",
        UseChunkEncoding = false,
        ServerSideEncryptionMethod = options.Value.EncryptAtRest ? ServerSideEncryptionMethod.AES256 : null,
    }, ct));

    /// <summary>False when there is no such backup.</summary>
    public Task<bool> LoadAsync(string name, Stream destination, CancellationToken ct) => AskAsync(async client =>
    {
        if (Read(name, 0) is null) return false;
        try
        {
            using var found = await client.GetObjectAsync(Bucket, Folder + name, ct);
            await found.ResponseStream.CopyToAsync(destination, ct);
            return true;
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode is "NoSuchKey") { return false; }
    });

    /// <summary>One at a time: B2 refuses some of what Amazon's library sends to delete several at once.</summary>
    public Task DeleteAsync(string name, CancellationToken ct) => AskAsync(client => client.DeleteObjectAsync(Bucket, Folder + name, ct));

    private async Task<T> AskAsync<T>(Func<AmazonS3Client, Task<T>> ask)
    {
        try { return await ask(_client.Value); }
        catch (Exception ex) when (ex is AmazonServiceException or AmazonClientException or HttpRequestException or IOException or UriFormatException or TimeoutException or XmlException)
        {
            throw new BackblazeException(Explain(ex), ex);
        }
    }

    private string Explain(Exception ex) => ex switch
    {
        UriFormatException => "b2-endpoint is not an address. Copy the bucket’s “Endpoint” from Backblaze, such as s3.us-west-004.backblazeb2.com.",
        AmazonServiceException { ErrorCode: "NoSuchBucket" } => $"Backblaze has no bucket “{Bucket}” at this endpoint. Check b2-bucket and b2-endpoint.",
        AmazonServiceException { ErrorCode: "InvalidAccessKeyId" or "SignatureDoesNotMatch" } or AmazonServiceException { StatusCode: HttpStatusCode.Unauthorized } =>
            "Backblaze doesn’t accept the key. Check b2-key-id and b2-application-key.",
        AmazonServiceException { StatusCode: HttpStatusCode.Forbidden } => $"The key may not use the bucket “{Bucket}”. It needs access to read and write there.",
        XmlException => "The answer didn’t come from Backblaze. Check b2-endpoint, and whether this network asks for a sign-in first.",
        AmazonServiceException { StatusCode: not 0 } refused => $"Backblaze refused: {refused.Message}",
        _ => "Backblaze can’t be reached. Check the internet connection and b2-endpoint.",
    };

    private static AmazonS3Client Connect(BackblazeOptions options)
    {
        var endpoint = options.Endpoint!.Trim();
        var address = new Uri(endpoint.Contains("://") ? endpoint : $"https://{endpoint}");
        if (address.Scheme != Uri.UriSchemeHttps && !address.IsLoopback) throw new UriFormatException("Only https.");
        return new(new BasicAWSCredentials(options.KeyId!.Trim(), options.ApplicationKey!.Trim()), new AmazonS3Config
        {
            ServiceURL = address.GetLeftPart(UriPartial.Authority),
            ForcePathStyle = true,
            AuthenticationRegion = address.Host.Split('.') is ["s3", var region, ..] ? region : "us-east-1",
            // Without these two, Amazon's library adds checksum headers of its own that B2 refuses.
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
            MaxErrorRetry = 2,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            Timeout = TimeSpan.FromMinutes(10),
        });
    }

    public void Dispose() { if (_client.IsValueCreated) _client.Value.Dispose(); }
}
