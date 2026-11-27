using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Dãy trọ: địa chỉ, vị trí và bảng giá dịch vụ dùng chung cho mọi phòng - BR-13, BR-16.
/// </summary>
public partial class Property
{
    public Guid Id { get; set; }

    public Guid LandlordId { get; set; }

    public string Name { get; set; } = null!;

    public string AddressLine { get; set; } = null!;

    public int WardId { get; set; }

    public Point Location { get; set; } = null!;

    public long ElectricityPrice { get; set; }

    public long WaterPrice { get; set; }

    public string WaterBillingType { get; set; } = null!;

    public long InternetFee { get; set; }

    public string InternetBillingType { get; set; } = null!;

    public long TrashFee { get; set; }

    public string TrashBillingType { get; set; } = null!;

    public long ParkingFee { get; set; }

    public string ParkingBillingType { get; set; } = null!;

    /// <summary>
    /// Giờ đóng cửa; null = giờ giấc tự do.
    /// </summary>
    public TimeOnly? CurfewTime { get; set; }

    public bool SharedWithLandlord { get; set; }

    public bool AllowPets { get; set; }

    /// <summary>
    /// null = chưa tính xong thời gian đi đến trường; giao diện tạm dùng khoảng cách chim bay - BR-24.
    /// </summary>
    public DateTime? TravelTimesComputedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public DateTime? DeletedAt { get; set; }

    public virtual User Landlord { get; set; } = null!;

    public virtual ICollection<PropertyCampusTravel> PropertyCampusTravels { get; set; } = new List<PropertyCampusTravel>();

    public virtual ICollection<Room> Rooms { get; set; } = new List<Room>();

    public virtual Ward Ward { get; set; } = null!;
}
