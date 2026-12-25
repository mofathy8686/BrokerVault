using System.Security.Cryptography;
using BrokerVault.Web.Features.Auth.Domain;
using BrokerVault.Web.Features.PropertyImages.Domain;
using BrokerVault.Web.Infrastructure.Audit;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Storage;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace BrokerVault.Web.Features.PropertyImages.Services;

public sealed class ImageProcessingOptions
{
    public const string SectionName = "ImageProcessing";
    public int MaxImagesPerBatch { get; set; } = 8;
    public long MaxFileSizeBytes { get; set; } = 10 * 1024 * 1024;
    public int MaxDimensionPx { get; set; } = 1280;
    public int TargetWebpBytes { get; set; } = 120 * 1024;
    public int InitialWebpQuality { get; set; } = 78;
    public string LicenseKey { get; set; } = string.Empty;
}

public sealed record ImageBatchResult(bool Success, string Message, IReadOnlyList<PropertyImage> Uploaded);

public sealed class PropertyImagePipelineService(
    VaultDbContext db,
    ITenantContext tenantContext,
    IR2StorageService r2Storage,
    IAuditLogger auditLogger,
    IOptions<ImageProcessingOptions> options,
    ILogger<PropertyImagePipelineService> logger)
{
    private readonly ImageProcessingOptions _opts = options.Value;
    private const int MinDimension = 120;
    private const int MaxSourceDimension = 12000;

    public async Task<ImageBatchResult> UploadBatchAsync(
        Guid propertyId,
        IReadOnlyList<IFormFile> files,
        string? ip = null,
        CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();

        if (!r2Storage.IsConfigured)
            return new ImageBatchResult(false, "خدمة تخزين الصور Cloudflare R2 قيد التجهيز ولم يتم ضبط مفاتيح الربط بعد.", []);

        var property = await db.Properties.FirstOrDefaultAsync(x => x.Id == propertyId && x.BrokerId == brokerId, ct);
        if (property is null)
            return new ImageBatchResult(false, "العقار غير موجود أو لا تملك صلاحية إضافة صور له.", []);

        var broker = await db.Brokers.AsNoTracking().FirstAsync(x => x.Id == brokerId, ct);

        if (files.Count == 0)
            return new ImageBatchResult(false, "يرجى اختيار صورة واحدة على الأقل.", []);

        if (files.Count > _opts.MaxImagesPerBatch)
            return new ImageBatchResult(false, $"الحد الأقصى للدفعة الواحدة هو {_opts.MaxImagesPerBatch} صور.", []);

        var watermarkLabel = BuildWatermarkLabel(broker);
        var currentMaxOrder = await db.PropertyImages
            .Where(x => x.BrokerId == brokerId && x.PropertyId == propertyId)
            .Select(x => (int?)x.SortOrder)
            .MaxAsync(ct) ?? 0;

        var uploaded = new List<PropertyImage>();

        // Sequential processing controls temporary memory pressure (PDF Section 6 & 14)
        foreach (var file in files)
        {
            if (file.Length <= 0 || file.Length > _opts.MaxFileSizeBytes)
                return new ImageBatchResult(false, $"حجم الملف {file.FileName} يتجاوز الحد المسموح (10 ميجابايت).", uploaded);

            await using var sourceStream = file.OpenReadStream();

            // Step 3: Verify magic bytes signature (never trust filename extension alone)
            if (!await HasValidImageSignatureAsync(sourceStream, ct))
                return new ImageBatchResult(false, $"نوع الملف غير مدعوم أو غير صالح: {file.FileName}", uploaded);

            sourceStream.Position = 0;

            // Step 2: Inspect header dimensions BEFORE full pixel decode
            ImageInfo info;
            try
            {
                info = await Image.IdentifyAsync(sourceStream, ct);
            }
            catch
            {
                return new ImageBatchResult(false, $"الملف تالف ولا يمكن قراءته كصورة: {file.FileName}", uploaded);
            }

            if (info.Width < MinDimension || info.Height < MinDimension ||
                info.Width > MaxSourceDimension || info.Height > MaxSourceDimension)
            {
                return new ImageBatchResult(false, $"أبعاد الصورة غير مقبولة ({info.Width}x{info.Height}).", uploaded);
            }

            sourceStream.Position = 0;

            // Generate random non-guessing R2 key strictly under public-watermarked/
            var randomKey = $"public-watermarked/{Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()}.webp";

            int outWidth;
            int outHeight;
            long outBytes;

            using (var processedBuffer = new MemoryStream())
            {
                using (var image = await Image.LoadAsync<Rgba32>(sourceStream, ct))
                {
                    // Step 3: Correct EXIF orientation, then strip ALL EXIF/GPS/IPTC/XMP metadata
                    image.Mutate(ctx => ctx.AutoOrient());
                    image.Metadata.ExifProfile = null;
                    image.Metadata.IptcProfile = null;
                    image.Metadata.XmpProfile = null;

                    // Step 4: Resize largest dimension to 1280px preserving aspect ratio
                    if (image.Width > _opts.MaxDimensionPx || image.Height > _opts.MaxDimensionPx)
                    {
                        image.Mutate(ctx => ctx.Resize(new ResizeOptions
                        {
                            Mode = ResizeMode.Max,
                            Size = new Size(_opts.MaxDimensionPx, _opts.MaxDimensionPx)
                        }));
                    }

                    // Step 5: Draw visible broker watermark
                    ApplyWatermark(image, watermarkLabel);

                    outWidth = image.Width;
                    outHeight = image.Height;

                    // Step 6: Encode to WebP aiming near TargetWebpBytes (~120KB)
                    await EncodeWebpNearTargetAsync(image, processedBuffer, ct);
                    outBytes = processedBuffer.Length;
                }

                // Step 7: Upload processed watermarked image to R2
                await r2Storage.UploadWebpAsync(randomKey, processedBuffer, ct);
            }

            // Step 8: Persist reference in PostgreSQL; clean up R2 object if DB save fails
            try
            {
                currentMaxOrder++;
                var entity = new PropertyImage
                {
                    Id = Guid.NewGuid(),
                    BrokerId = brokerId,
                    PropertyId = propertyId,
                    R2ObjectKey = randomKey,
                    SortOrder = currentMaxOrder,
                    Width = outWidth,
                    Height = outHeight,
                    ByteSize = outBytes,
                    UploadStatus = ImageUploadStatus.Uploaded,
                    CreatedAt = DateTimeOffset.UtcNow
                };

                db.PropertyImages.Add(entity);
                await db.SaveChangesAsync(ct);
                uploaded.Add(entity);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "DB save failed after R2 upload; queuing orphan deletion for {Key}", randomKey);
                db.PendingR2Deletions.Add(new PendingR2Deletion
                {
                    Id = Guid.NewGuid(),
                    R2ObjectKey = randomKey,
                    LastError = "Orphaned after DB save failure",
                    NextAttemptAt = DateTimeOffset.UtcNow,
                    CreatedAt = DateTimeOffset.UtcNow
                });
                await db.SaveChangesAsync(ct);
                throw;
            }
        }

        await auditLogger.LogAsync(brokerId, brokerId.ToString(), "PropertyImagesUploaded", "Property", propertyId.ToString(),
            new { count = uploaded.Count }, ip, ct);

        return new ImageBatchResult(true, $"تمت معالجة ورفع {uploaded.Count} صور بنجاح.", uploaded);
    }

    public async Task<bool> DeleteImageAsync(Guid propertyId, Guid imageId, string? ip = null, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var image = await db.PropertyImages
            .FirstOrDefaultAsync(x => x.Id == imageId && x.PropertyId == propertyId && x.BrokerId == brokerId, ct);

        if (image is null)
            return false;

        
        db.PendingR2Deletions.Add(new PendingR2Deletion
        {
            Id = Guid.NewGuid(),
            R2ObjectKey = image.R2ObjectKey,
            NextAttemptAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        });
        db.PropertyImages.Remove(image);
        await db.SaveChangesAsync(ct);
        

        await auditLogger.LogAsync(brokerId, brokerId.ToString(), "PropertyImageDeleted", "PropertyImage", imageId.ToString(), null, ip, ct);
        return true;
    }

    public async Task ReorderImagesAsync(Guid propertyId, IReadOnlyList<Guid> orderedImageIds, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var images = await db.PropertyImages
            .Where(x => x.BrokerId == brokerId && x.PropertyId == propertyId)
            .ToListAsync(ct);

        for (var i = 0; i < orderedImageIds.Count; i++)
        {
            var match = images.FirstOrDefault(x => x.Id == orderedImageIds[i]);
            if (match is not null)
                match.SortOrder = i + 1;
        }

        await db.SaveChangesAsync(ct);
    }

    private static string BuildWatermarkLabel(Broker broker) => broker.WatermarkMode switch
    {
        WatermarkMode.NameOnly => string.IsNullOrWhiteSpace(broker.WatermarkText) ? broker.FullName : broker.WatermarkText,
        WatermarkMode.PhoneOnly => broker.PhoneNormalized,
        _ => $"{(string.IsNullOrWhiteSpace(broker.WatermarkText) ? broker.FullName : broker.WatermarkText)} | {broker.PhoneNormalized}"
    };

    private static void ApplyWatermark(Image<Rgba32> image, string watermarkText)
    {
        var fontFamily = SystemFonts.Families.FirstOrDefault();
        if (fontFamily == default)
            return;

        var fontSize = Math.Clamp(image.Width / 34f, 16f, 34f);
        var font = fontFamily.CreateFont(fontSize, FontStyle.Bold);

        // Semi-transparent ribbon at bottom-right + subtle central watermark to prevent trivial cropping
        image.Mutate(ctx =>
        {
            var center = new PointF(image.Width * 0.5f, image.Height * 0.5f);
            var textOpts = new RichTextOptions(font)
            {
                Origin = center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            ctx.DrawText(textOpts, watermarkText, Color.FromRgba(255, 255, 255, 110));

            var cornerOpts = new RichTextOptions(fontFamily.CreateFont(fontSize * 0.78f, FontStyle.Bold))
            {
                Origin = new PointF(image.Width - 24f, image.Height - 24f),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            ctx.DrawText(cornerOpts, watermarkText, Color.FromRgba(255, 255, 255, 190));
        });
    }

    private async Task EncodeWebpNearTargetAsync(Image<Rgba32> image, MemoryStream output, CancellationToken ct)
    {
        int[] qualities = [_opts.InitialWebpQuality, 68, 56];
        foreach (var q in qualities)
        {
            output.SetLength(0);
            output.Position = 0;
            await image.SaveAsWebpAsync(output, new WebpEncoder
            {
                Quality = q,
                FileFormat = WebpFileFormatType.Lossy
            }, ct);

            if (output.Length <= _opts.TargetWebpBytes)
                break;
        }
        output.Position = 0;
    }

    private static async Task<bool> HasValidImageSignatureAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[12];
        var read = await stream.ReadAsync(header, ct);
        if (read < 12) return false;

        // JPEG: FF D8 FF
        if (header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
            return true;

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47)
            return true;

        // WebP: RIFF....WEBP
        if (header[0] == 'R' && header[1] == 'I' && header[2] == 'F' && header[3] == 'F' &&
            header[8] == 'W' && header[9] == 'E' && header[10] == 'B' && header[11] == 'P')
            return true;

        return false;
    }
}
