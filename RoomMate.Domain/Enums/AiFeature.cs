namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class AiFeature
{
    public const string NlSearch = nameof(NlSearch);
    public const string MeterOcr = nameof(MeterOcr);
    public const string ListingDescription = nameof(ListingDescription);
}
