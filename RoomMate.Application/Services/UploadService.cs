using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;
using RoomMate.Domain.Settings;

namespace RoomMate.Application.Services;

/// <summary>
/// NFR-09: app nén ảnh về cạnh dài tối đa 1.600 px rồi tải thẳng lên Cloudinary bằng chữ ký do backend cấp.
/// Chữ ký khóa cố định thư mục (theo mục đích và người tải), định dạng JPG/PNG/WEBP (BR-12) và phép thu nhỏ khi nhận ảnh
/// (incoming transformation): ảnh lưu trên Cloudinary không bao giờ lớn hơn giới hạn và không còn metadata EXIF (vị trí GPS...).
/// </summary>
public sealed class UploadService(IOptions<CloudinarySettings> options, TimeProvider time) : IUploadService
{
    /// <summary>Định dạng ảnh nhận (BR-12, BR-31); Cloudinary từ chối tệp khác.</summary>
    public const string AllowedFormats = "jpg,png,webp";

    /// <summary>NFR-09: cạnh dài tối đa của ảnh phòng, chat, đồng hồ, chứng từ.</summary>
    public const int MaxDimension = 1600;

    /// <summary>Ảnh đại diện chỉ hiện nhỏ nên giữ tối đa 800 px.</summary>
    public const int AvatarMaxDimension = 800;

    /// <summary>Cloudinary nhận chữ ký có timestamp trong vòng 1 giờ.</summary>
    public static readonly TimeSpan SignatureLifetime = TimeSpan.FromHours(1);

    private static readonly Dictionary<string, (string Folder, string[] Roles, int MaxDimension)> Purposes = new()
    {
        [UploadPurpose.Avatar] = ("avatars", [UserRole.Tenant, UserRole.Landlord, UserRole.Staff, UserRole.Admin], AvatarMaxDimension),
        [UploadPurpose.Room] = ("rooms", [UserRole.Landlord], MaxDimension),
        [UploadPurpose.Chat] = ("chat", [UserRole.Tenant, UserRole.Landlord], MaxDimension),
        [UploadPurpose.Meter] = ("meters", [UserRole.Tenant, UserRole.Landlord], MaxDimension),
        [UploadPurpose.PaymentProof] = ("payments", [UserRole.Tenant], MaxDimension),
    };

    public UploadSignatureResponse CreateSignature(Guid userId, string role, UploadSignatureRequest request)
    {
        var purpose = UploadPurpose.All.FirstOrDefault(p => string.Equals(p, request.Purpose?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (purpose is null)
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            {
                Errors = new Dictionary<string, string[]> { ["purpose"] = [$"Purpose must be one of: {string.Join(", ", UploadPurpose.All)}."] },
            };

        var rule = Purposes[purpose];
        if (!rule.Roles.Contains(role))
            throw new AppException(403, "FORBIDDEN", "Your account can't upload this kind of photo.");

        var settings = options.Value;
        if (!settings.IsConfigured)
            throw new AppException(503, "UPLOAD_UNAVAILABLE", "Photo upload is not available right now. Please try again later.");

        var now = time.GetUtcNow();
        var timestamp = now.ToUnixTimeSeconds();
        var folder = $"{settings.UploadFolder.Trim('/')}/{rule.Folder}/{userId:N}";
        var transformation = $"c_limit,h_{rule.MaxDimension},w_{rule.MaxDimension}";

        // Chữ ký Cloudinary: các tham số (trừ file, api_key, cloud_name, resource_type) xếp theo tên, nối bằng &, thêm API secret, băm SHA-1.
        var toSign = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["allowed_formats"] = AllowedFormats,
            ["folder"] = folder,
            ["timestamp"] = timestamp.ToString(),
            ["transformation"] = transformation,
        };
        var signature = Sign(toSign, settings.ApiSecret);

        return new UploadSignatureResponse(
            purpose,
            $"https://api.cloudinary.com/v1_1/{settings.CloudName}/image/upload",
            settings.CloudName,
            settings.ApiKey,
            timestamp,
            signature,
            folder,
            AllowedFormats,
            transformation,
            settings.MaxImageBytes,
            rule.MaxDimension,
            DateTimeOffset.FromUnixTimeSeconds(timestamp).Add(SignatureLifetime).UtcDateTime);
    }

    /// <summary>Chữ ký theo quy tắc của Cloudinary (https://cloudinary.com/documentation/authentication_signatures).</summary>
    public static string Sign(IEnumerable<KeyValuePair<string, string>> parameters, string apiSecret)
    {
        var payload = string.Join("&", parameters.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}")) + apiSecret;
        return Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}
