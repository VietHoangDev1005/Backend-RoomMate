using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Dòng hóa đơn; đơn giá chép lúc lập, đổi giá sau không ảnh hưởng - BR-52, BR-56.
/// </summary>
public partial class InvoiceItem
{
    public Guid Id { get; set; }

    public Guid InvoiceId { get; set; }

    public string ItemType { get; set; } = null!;

    public string Description { get; set; } = null!;

    public decimal Quantity { get; set; }

    public long UnitPrice { get; set; }

    public long Amount { get; set; }

    public int? PreviousReading { get; set; }

    public int? CurrentReading { get; set; }

    public short SortOrder { get; set; }

    public virtual Invoice Invoice { get; set; } = null!;
}
