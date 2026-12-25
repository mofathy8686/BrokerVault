using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;

namespace BrokerVault.Web.Infrastructure.Storage;

public sealed class R2Options
{
    public const string SectionName = "R2";
    public string AccountId { get; set; } = string.Empty;
    public string AccessKeyId { get; set; } = string.Empty;
    public string SecretAccessKey { get; set; } = string.Empty;
    public string BucketName { get; set; } = "broker-vault-media";
    public string PublicBaseUrl { get; set; } = string.Empty;
}

public interface IR2StorageService
{
    bool IsConfigured { get; }
    Task UploadWebpAsync(string objectKey, Stream webpStream, CancellationToken ct = default);
    Task<Stream?> OpenReadAsync(string objectKey, CancellationToken ct = default);
    Task DeleteObjectAsync(string objectKey, CancellationToken ct = default);
    string GetPublicUrl(string objectKey);
}

public sealed class CloudflareR2StorageService : IR2StorageService, IDisposable
{
    private readonly R2Options _opts;
    private readonly IAmazonS3? _s3Client;

    public CloudflareR2StorageService(IOptions<R2Options> options)
    {
        _opts = options.Value;
        if (IsConfigured)
        {
            var credentials = new BasicAWSCredentials(_opts.AccessKeyId, _opts.SecretAccessKey);
            var config = new AmazonS3Config
            {
                ServiceURL = $"https://{_opts.AccountId}.r2.cloudflarestorage.com",
                ForcePathStyle = true
            };
            _s3Client = new AmazonS3Client(credentials, config);
        }
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_opts.AccountId)
        && !string.IsNullOrWhiteSpace(_opts.AccessKeyId)
        && !string.IsNullOrWhiteSpace(_opts.SecretAccessKey)
        && !string.IsNullOrWhiteSpace(_opts.BucketName);

    public async Task UploadWebpAsync(string objectKey, Stream webpStream, CancellationToken ct = default)
    {
        if (_s3Client is null)
            throw new InvalidOperationException("Cloudflare R2 credentials are awaiting configuration.");

        webpStream.Position = 0;
        var request = new PutObjectRequest
        {
            BucketName = _opts.BucketName,
            Key = objectKey,
            InputStream = webpStream,
            ContentType = "image/webp",
            DisablePayloadSigning = true,
            Headers =
            {
                CacheControl = "public, max-age=31536000, immutable"
            }
        };

        await _s3Client.PutObjectAsync(request, ct);
    }

    public async Task<Stream?> OpenReadAsync(string objectKey, CancellationToken ct = default)
    {
        if (_s3Client is null)
            return null;

        try
        {
            var response = await _s3Client.GetObjectAsync(_opts.BucketName, objectKey, ct);
            // Wrap ResponseStream so disposing the returned stream also disposes GetObjectResponse and its HTTP socket
            return new DisposingStreamWrapper(response.ResponseStream, response);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteObjectAsync(string objectKey, CancellationToken ct = default)
    {
        if (_s3Client is null)
            throw new InvalidOperationException("Cloudflare R2 credentials are awaiting configuration.");

        await _s3Client.DeleteObjectAsync(_opts.BucketName, objectKey, ct);
    }

    public string GetPublicUrl(string objectKey)
    {
        if (!string.IsNullOrWhiteSpace(_opts.PublicBaseUrl))
            return $"{_opts.PublicBaseUrl.TrimEnd('/')}/{objectKey}";

        return $"/media/{objectKey}";
    }

    public void Dispose() => _s3Client?.Dispose();

    private sealed class DisposingStreamWrapper(Stream inner, IDisposable owner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                owner.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync();
            owner.Dispose();
            await base.DisposeAsync();
        }
    }
}
