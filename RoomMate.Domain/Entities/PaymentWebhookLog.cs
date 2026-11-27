using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Mọi webhook SePay, kể cả giao dịch không khớp đơn, để đối soát - BR-93, BR-94.
/// </summary>
public partial class PaymentWebhookLog
{
    public Guid Id { get; set; }

    public string Provider { get; set; } = null!;

    public string ProviderTransactionId { get; set; } = null!;

    public long Amount { get; set; }

    public string? Content { get; set; }

    public string? ReferenceCode { get; set; }

    public DateTime? TransactionAt { get; set; }

    public DateTime ReceivedAt { get; set; }

    public Guid? MatchedOrderId { get; set; }

    public string Result { get; set; } = null!;

    public string RawPayload { get; set; } = null!;

    public virtual BoostOrder? MatchedOrder { get; set; }
}
