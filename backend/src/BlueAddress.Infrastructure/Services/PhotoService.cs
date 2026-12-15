using BlueAddress.Application.Common;
using BlueAddress.Application.Numbering;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace BlueAddress.Infrastructure.Services;

/// <summary>HS-04: upload photos — resize to ≤1920 px, 320 px thumbnail, GPS + time from EXIF. Idempotent by client photo id.</summary>
public class PhotoService(AppDbContext db, IFileStorage storage, ICurrentUser me)
{
    public const int MaxSide = 1920, ThumbSide = 320;

    public async Task<HousePhoto> AddAsync(Guid houseId, PhotoType type, Stream input, Guid? clientId, double? lng, double? lat, DateTime? takenAt, CancellationToken ct = default)
    {
        if (!me.Has(Perms.HousePhotoAdd)) throw new ForbiddenException("Bạn không có quyền thêm ảnh");
        if (clientId is { } cid)
        {
            var existing = await db.HousePhotos.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == cid, ct);
            if (existing is not null) return existing; // idempotent re-upload (DD-06)
        }
        if (!await db.Houses.AnyAsync(h => h.Id == houseId, ct)) throw new NotFoundException("Không tìm thấy hồ sơ");

        using var ms = new MemoryStream();
        await input.CopyToAsync(ms, ct);
        if (ms.Length > 25_000_000) throw new BusinessException("FILE_TOO_LARGE", "Ảnh tối đa 25 MB");
        var bytes = ms.ToArray();

        var (exifLng, exifLat, exifTime) = ReadExif(bytes);
        var (full, w, hgt) = Resize(bytes, MaxSide, 85);
        var (thumb, _, _) = Resize(bytes, ThumbSide, 75);

        var id = clientId ?? Guid.CreateVersion7();
        var key = $"houses/{houseId}/{id}.jpg";
        var tkey = $"houses/{houseId}/{id}_t.jpg";
        await storage.PutAsync(key, new MemoryStream(full), "image/jpeg", ct);
        await storage.PutAsync(tkey, new MemoryStream(thumb), "image/jpeg", ct);

        var useLng = exifLng ?? lng; var useLat = exifLat ?? lat;
        var photo = new HousePhoto
        {
            Id = id, HouseId = houseId, PhotoType = type, ObjectKey = key, ThumbnailKey = tkey, TakenAt = exifTime ?? takenAt?.ToUniversalTime(),
            Location = useLng is not null && useLat is not null ? GeoMath.Pt(useLng.Value, useLat.Value) : null,
            UploadedBy = me.UserId, UploadedAt = DateTime.UtcNow, Width = w, Height = hgt,
        };
        db.HousePhotos.Add(photo);
        db.AuditLogs.Add(new AuditLog { At = DateTime.UtcNow, UserId = me.UserId, Username = me.Username, Ip = me.Ip, EntityType = nameof(House), EntityId = houseId.ToString(), Action = "Update", Summary = $"Thêm ảnh {EnumLabels.Label(type)}" });
        await db.SaveChangesAsync(ct);
        return photo;
    }

    public async Task DeleteAsync(Guid photoId, CancellationToken ct = default)
    {
        if (!me.Has(Perms.HousePhotoDelete)) throw new ForbiddenException("Bạn không có quyền xóa ảnh");
        var p = await db.HousePhotos.FirstOrDefaultAsync(x => x.Id == photoId, ct) ?? throw new NotFoundException();
        if (!await db.Houses.AnyAsync(h => h.Id == p.HouseId, ct)) throw new NotFoundException();
        p.IsDeleted = true;
        db.AuditLogs.Add(new AuditLog { At = DateTime.UtcNow, UserId = me.UserId, Username = me.Username, Ip = me.Ip, EntityType = nameof(House), EntityId = p.HouseId.ToString(), Action = "Update", Summary = $"Xóa ảnh {EnumLabels.Label(p.PhotoType)}" });
        await db.SaveChangesAsync(ct);
    }

    public static (double? lng, double? lat, DateTime? time) ReadExif(byte[] bytes)
    {
        try
        {
            var dirs = ImageMetadataReader.ReadMetadata(new MemoryStream(bytes));
            var gps = dirs.OfType<GpsDirectory>().FirstOrDefault();
            var loc = gps?.GetGeoLocation();
            DateTime? t = null;
            var sub = dirs.OfType<ExifSubIfdDirectory>().FirstOrDefault();
            if (sub is not null && sub.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var dt)) t = DateTime.SpecifyKind(dt.AddHours(-7), DateTimeKind.Utc);
            return (loc?.Longitude, loc?.Latitude, t);
        }
        catch { return (null, null, null); }
    }

    public static (byte[] data, int w, int h) Resize(byte[] bytes, int maxSide, int quality)
    {
        using var codec = SKCodec.Create(new MemoryStream(bytes)) ?? throw new BusinessException("IMAGE_INVALID", "Tệp không phải ảnh hợp lệ");
        using var src = SKBitmap.Decode(codec) ?? throw new BusinessException("IMAGE_INVALID", "Không đọc được ảnh");
        using var oriented = Orient(src, codec.EncodedOrigin);
        var scale = Math.Min(1.0, (double)maxSide / Math.Max(oriented.Width, oriented.Height));
        var w = Math.Max(1, (int)(oriented.Width * scale)); var h = Math.Max(1, (int)(oriented.Height * scale));
        using var resized = scale < 1 ? oriented.Resize(new SKImageInfo(w, h), new SKSamplingOptions(SKCubicResampler.Mitchell)) : oriented.Copy();
        using var img = SKImage.FromBitmap(resized);
        using var enc = img.Encode(SKEncodedImageFormat.Jpeg, quality);
        return (enc.ToArray(), w, h);
    }

    private static SKBitmap Orient(SKBitmap src, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft) return src.Copy();
        var rotate = origin is SKEncodedOrigin.RightTop or SKEncodedOrigin.LeftBottom;
        var bmp = new SKBitmap(rotate ? src.Height : src.Width, rotate ? src.Width : src.Height);
        using var c = new SKCanvas(bmp);
        switch (origin)
        {
            case SKEncodedOrigin.BottomRight: c.RotateDegrees(180, bmp.Width / 2f, bmp.Height / 2f); break;
            case SKEncodedOrigin.RightTop: c.Translate(bmp.Width, 0); c.RotateDegrees(90); break;
            case SKEncodedOrigin.LeftBottom: c.Translate(0, bmp.Height); c.RotateDegrees(270); break;
        }
        c.DrawBitmap(src, 0, 0);
        return bmp;
    }
}
