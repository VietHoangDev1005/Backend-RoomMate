using System.Globalization;
using System.Text;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Services;

/// <summary>
/// FR-INV-01 đến FR-INV-09, BR-52 đến BR-59. Lượt thuê của phòng: chủ trọ nhập hoặc xác nhận chỉ số, lập, gửi, hủy hóa đơn và
/// xác nhận thanh toán; người đại diện gửi chỉ số kèm ảnh. Phòng tự quản: người đại diện lập hóa đơn bằng các dòng nhập tay và
/// tự ghi nhận đã thanh toán (BR-59).
/// </summary>
public sealed class InvoiceService(
    IInvoiceRepository invoices,
    IExpenseRepository expenses,
    IAuditLogRepository audit,
    ITenancyRepository tenancies,
    IUserRepository users,
    INotificationService notifications,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IInvoiceService
{
    public const long MaxMoney = 1_000_000_000;
    public const int MaxReading = 99_999_999, MaxManualItems = 20;

    /// <summary>BR-54: tiêu thụ hơn 3 lần trung bình 3 kỳ gần nhất thì hỏi lại.</summary>
    public const int HighUsageFactor = 3, HighUsagePeriods = 3;

    private static readonly string[] Payable = [InvoiceStatus.Sent, InvoiceStatus.PartiallyPaid, InvoiceStatus.Overdue];
    private static readonly string[] RoomManualTypes = [InvoiceItemType.Other, InvoiceItemType.Discount];
    private static readonly string[] SelfManagedManualTypes =
    [
        InvoiceItemType.Electricity, InvoiceItemType.Water, InvoiceItemType.Internet, InvoiceItemType.Trash, InvoiceItemType.Parking,
        InvoiceItemType.Other, InvoiceItemType.Discount,
    ];

    // ---------- Chỉ số điện nước (FR-INV-01, BR-54) ----------

    public async Task<List<MeterReadingResponse>> GetReadingsAsync(Guid userId, Guid tenancyId, CancellationToken ct)
    {
        var tenancy = await FindTenancyAsync(tenancyId, ct);
        EnsureViewer(tenancy, userId);
        var readings = await invoices.GetReadingsAsync(tenancy.Id, ct);
        return Chronological(readings).Reverse().Select(r => ToResponse(r, Previous(readings, r))).ToList();
    }

    public async Task<MeterReadingResponse> SubmitReadingAsync(Guid userId, Guid tenancyId, SubmitMeterReadingRequest r, CancellationToken ct)
    {
        var user = await EnsureActiveAsync(userId, ct);
        var tenancy = await FindTenancyAsync(tenancyId, ct);
        EnsureActiveTenancy(tenancy);
        if (tenancy.Room is null) throw new AppException(409, "SELF_MANAGED_ROOM", "Self-managed rooms enter bills by hand, without meter readings.");
        var isLandlord = tenancy.LandlordId == userId;
        if (!isLandlord && !IsRepresentative(tenancy, userId))
            throw new AppException(403, "NOT_TENANCY_MANAGER", "Only the landlord or the representative can submit meter readings.");

        var errors = new Dictionary<string, string[]>();
        var period = Period(r.Period, tenancy, errors);
        var metered = tenancy.Room.Property.WaterBillingType == WaterBillingType.PerCubicMeter;
        if (r.ElectricityReading is not (>= 0 and <= MaxReading)) errors["electricityReading"] = ["Enter the electricity meter reading."];
        if (metered && r.WaterReading is not (>= 0 and <= MaxReading)) errors["waterReading"] = ["Enter the water meter reading."];
        var photo = Url(r.PhotoUrl, "photoUrl", errors);
        // FR-INV-01: người đại diện gửi kèm ảnh đồng hồ làm bằng chứng.
        if (!isLandlord && photo is null && !errors.ContainsKey("photoUrl")) errors["photoUrl"] = ["Attach a photo of the meters."];
        Throw(errors);

        if (await invoices.ExistsAsync(tenancy.Id, period, false, ct))
            throw new AppException(409, "INVOICE_EXISTS", "This period already has an invoice. Cancel it before changing the readings.");
        var readings = await invoices.GetReadingsAsync(tenancy.Id, ct);
        var reading = readings.FirstOrDefault(x => !x.IsInitial && x.Period == period);
        if (reading is { Status: MeterReadingStatus.Confirmed } && !isLandlord)
            throw new AppException(409, "READING_CONFIRMED", "The landlord has already confirmed this period's readings.");

        var now = Now();
        var isNew = reading is null;
        reading ??= new MeterReading { Id = Guid.CreateVersion7(), TenancyId = tenancy.Id, Period = period, CreatedAt = now };
        reading.ElectricityReading = r.ElectricityReading!.Value;
        reading.WaterReading = metered ? r.WaterReading : null;
        reading.ElectricityOldFinal = r.ElectricityReplaced?.OldFinal;
        reading.ElectricityNewStart = r.ElectricityReplaced?.NewStart;
        reading.WaterOldFinal = metered ? r.WaterReplaced?.OldFinal : null;
        reading.WaterNewStart = metered ? r.WaterReplaced?.NewStart : null;
        reading.PhotoUrl = photo;
        reading.SubmittedById = userId;
        reading.SubmittedBy = user;
        reading.Status = isLandlord ? MeterReadingStatus.Confirmed : MeterReadingStatus.PendingConfirmation;
        reading.ConfirmedById = isLandlord ? userId : null;
        reading.ConfirmedAt = isLandlord ? now : null;

        var previous = Previous(readings, reading);
        ValidateAgainst(previous, reading, readings, r.ConfirmHighUsage);
        if (isNew) tenancies.AddReading(reading);
        await unitOfWork.SaveChangesAsync(ct);

        if (!isLandlord)
            await notifications.NotifyAsync(tenancy.LandlordId!.Value, NotificationType.MeterReadingSubmitted,
                new Dictionary<string, string> { ["room"] = tenancy.DisplayName, ["period"] = period.ToString("MM/yyyy") },
                new Dictionary<string, string> { ["tenancyId"] = tenancy.Id.ToString(), ["readingId"] = reading.Id.ToString() }, ct);
        return ToResponse(reading, previous);
    }

    public async Task<MeterReadingResponse> ConfirmReadingAsync(Guid userId, Guid tenancyId, Guid readingId, CancellationToken ct)
    {
        await EnsureActiveAsync(userId, ct);
        var tenancy = await FindTenancyAsync(tenancyId, ct);
        EnsureActiveTenancy(tenancy);
        if (tenancy.LandlordId != userId) throw new AppException(403, "FORBIDDEN", "Only the landlord can confirm meter readings.");
        var readings = await invoices.GetReadingsAsync(tenancy.Id, ct);
        var reading = readings.FirstOrDefault(x => x.Id == readingId) ?? throw new AppException(404, "READING_NOT_FOUND", "Meter reading not found.");
        if (reading.Status != MeterReadingStatus.PendingConfirmation)
            throw new AppException(409, "READING_CONFIRMED", "This reading is already confirmed.");

        // Kỳ trước có thể đã đổi sau khi người thuê gửi: kiểm tra lại (chủ trọ xác nhận là đã chấp nhận mức tiêu thụ).
        var previous = Previous(readings, reading);
        ValidateAgainst(previous, reading, readings, confirmHighUsage: true);
        reading.Status = MeterReadingStatus.Confirmed;
        reading.ConfirmedById = userId;
        reading.ConfirmedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);
        return ToResponse(reading, previous);
    }

    // ---------- Hóa đơn (FR-INV-02, 03, 06, 08) ----------

    public async Task<List<InvoiceResponse>> GetTenancyInvoicesAsync(Guid userId, Guid tenancyId, CancellationToken ct)
    {
        var tenancy = await FindTenancyAsync(tenancyId, ct);
        EnsureViewer(tenancy, userId);
        var biller = CanBill(tenancy, userId);
        var list = new List<InvoiceResponse>();
        foreach (var i in (await invoices.GetForTenancyAsync(tenancy.Id, ct)).Where(i => biller || i.Status != InvoiceStatus.Draft))
            list.Add(ToResponse((await invoices.GetAsync(i.Id, ct))!, tenancy, userId, await PayoutAsync(tenancy, ct)));
        return list;
    }

    public async Task<InvoiceResponse> GetAsync(Guid userId, Guid invoiceId, CancellationToken ct)
    {
        var (invoice, tenancy) = await FindAsync(invoiceId, userId, ct);
        return ToResponse(invoice, tenancy, userId, await PayoutAsync(tenancy, ct));
    }

    public async Task<InvoiceResponse> CreateDraftAsync(Guid userId, Guid tenancyId, CreateInvoiceRequest request, CancellationToken ct)
    {
        await EnsureActiveAsync(userId, ct);
        var tenancy = await FindTenancyAsync(tenancyId, ct);
        EnsureBiller(tenancy, userId);
        EnsureActiveTenancy(tenancy);
        var errors = new Dictionary<string, string[]>();
        var period = Period(request.Period, tenancy, errors);
        Throw(errors);
        var invoice = await BuildDraftAsync(tenancy, period, userId, ct);
        return ToResponse(invoice, tenancy, userId, await PayoutAsync(tenancy, ct));
    }

    public async Task<InvoiceResponse> UpdateDraftAsync(Guid userId, Guid invoiceId, UpdateInvoiceRequest r, CancellationToken ct)
    {
        await EnsureActiveAsync(userId, ct);
        var (invoice, tenancy) = await FindAsync(invoiceId, userId, ct);
        EnsureBiller(tenancy, userId);
        // BR-57: chỉ hóa đơn Nháp sửa được.
        if (invoice.Status != InvoiceStatus.Draft) throw new AppException(409, "INVOICE_NOT_DRAFT", "Only draft invoices can be edited.");

        var errors = new Dictionary<string, string[]>();
        if (r.RentAmount is < 0 or > MaxMoney) errors["rentAmount"] = ["Rent must be between 0 and 1,000,000,000 VND."];
        var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        if (note is { Length: > 1000 }) errors["note"] = ["Note must not exceed 1,000 characters."];
        var allowed = tenancy.Room is null ? SelfManagedManualTypes : RoomManualTypes;
        var items = r.Items ?? [];
        if (items.Count > MaxManualItems) errors["items"] = [$"An invoice can have at most {MaxManualItems} extra lines."];
        var manual = new List<(string Type, string Description, long Amount)>();
        foreach (var (item, i) in items.Select((x, i) => (x, i)))
        {
            var type = allowed.FirstOrDefault(t => string.Equals(t, item.Type?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (type is null) errors[$"items[{i}].type"] = [$"Type must be one of: {string.Join(", ", allowed)}."];
            var description = (item.Description ?? "").Trim();
            if (description.Length is 0 or > 200) errors[$"items[{i}].description"] = ["Description is required (at most 200 characters)."];
            if (item.Amount is null || Math.Abs(item.Amount.Value) > MaxMoney) errors[$"items[{i}].amount"] = ["Amount is required and at most 1,000,000,000 VND."];
            else if (type != InvoiceItemType.Discount && item.Amount < 0) errors[$"items[{i}].amount"] = ["Only discounts can be negative."];
            // Giảm trừ lưu số âm dù gửi số dương hay âm (BR-56).
            if (type is not null) manual.Add((type, description, type == InvoiceItemType.Discount ? -Math.Abs(item.Amount ?? 0) : item.Amount ?? 0));
        }
        Throw(errors);

        if (r.RentAmount is { } rent && invoice.InvoiceItems.FirstOrDefault(x => x.ItemType == InvoiceItemType.Rent) is { } rentLine)
        {
            rentLine.UnitPrice = rent;
            rentLine.Amount = rent;
        }
        foreach (var old in invoice.InvoiceItems.Where(x => IsManual(x, tenancy)).ToList())
        {
            invoice.InvoiceItems.Remove(old);
            invoices.RemoveItem(old);
        }
        var order = (short)(invoice.InvoiceItems.Count == 0 ? 0 : invoice.InvoiceItems.Max(x => x.SortOrder) + 1);
        // Hóa đơn đã lưu: thêm dòng mới qua repository (khóa đã có giá trị nên EF không tự coi là dòng mới).
        foreach (var (type, description, amount) in manual)
            invoices.AddItem(AddLine(invoice, type, description, 1, amount, null, null, order++));
        invoice.Note = note;

        var total = invoice.InvoiceItems.Sum(x => x.Amount);
        // BR-56: tổng hóa đơn không âm.
        if (total < 0) throw new AppException(400, "INVOICE_TOTAL_NEGATIVE", "Discounts cannot exceed the invoice total.");
        invoice.TotalAmount = total;
        invoice.UpdatedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);
        return ToResponse(invoice, tenancy, userId, await PayoutAsync(tenancy, ct));
    }

    public async Task<InvoiceResponse> SendAsync(Guid userId, Guid invoiceId, CancellationToken ct)
    {
        await EnsureActiveAsync(userId, ct);
        var (invoice, tenancy) = await FindAsync(invoiceId, userId, ct);
        EnsureBiller(tenancy, userId);
        if (invoice.Status != InvoiceStatus.Draft) throw new AppException(409, "INVOICE_NOT_DRAFT", "Only draft invoices can be sent.");
        if (invoice.TotalAmount <= 0) throw new AppException(409, "INVOICE_EMPTY", "The invoice total must be greater than 0.");
        // BR-58: chủ trọ khai báo tài khoản nhận tiền trước khi gửi hóa đơn.
        var payout = await PayoutAsync(tenancy, ct);
        if (tenancy.Room is not null && payout is null)
            throw new AppException(409, "PAYOUT_ACCOUNT_REQUIRED", "Add your payout bank account before sending invoices.");

        var today = Today();
        invoice.Status = InvoiceStatus.Sent;
        invoice.SentAt = Now();
        invoice.DueDate = today.AddDays(tenancy.PaymentDueDays);
        invoice.UpdatedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);

        await NotifyMembersAsync(tenancy, userId, NotificationType.InvoiceSent, invoice, invoice.TotalAmount, ct);
        return ToResponse(invoice, tenancy, userId, payout);
    }

    public async Task<InvoiceResponse> CancelAsync(Guid userId, Guid invoiceId, CancellationToken ct)
    {
        await EnsureActiveAsync(userId, ct);
        var (invoice, tenancy) = await FindAsync(invoiceId, userId, ct);
        EnsureBiller(tenancy, userId);
        // BR-57: hủy được khi chưa có khoản thanh toán nào được xác nhận; Đã thanh toán, Đã hủy không đổi nữa.
        if (invoice.Status is InvoiceStatus.Paid or InvoiceStatus.Cancelled || invoice.PaidAmount > 0)
            throw new AppException(409, "INVOICE_CANNOT_CANCEL", "Invoices with a confirmed payment cannot be cancelled.");

        var now = Now();
        invoice.Status = InvoiceStatus.Cancelled;
        invoice.CancelledAt = now;
        invoice.UpdatedAt = now;
        foreach (var p in invoice.InvoicePayments.Where(p => p.Status == PaymentStatus.Pending)) p.Status = PaymentStatus.Rejected;
        // BR-63: hóa đơn bị hủy thì chi tiêu chia hóa đơn đó cũng bị hủy (ghi lịch sử BR-66).
        foreach (var e in await expenses.GetForInvoiceAsync(invoice.Id, ct))
        {
            e.DeletedAt = now;
            e.UpdatedAt = now;
            audit.Add(new AuditLog
            {
                ActorId = userId, Action = AuditAction.DeleteExpense, TargetType = AuditTarget.SharedExpense, TargetId = e.Id.ToString(),
                Reason = "Invoice cancelled", CreatedAt = now,
            });
        }
        await unitOfWork.SaveChangesAsync(ct);
        return ToResponse(invoice, tenancy, userId, await PayoutAsync(tenancy, ct));
    }

    // ---------- Thanh toán (FR-INV-04, 05, BR-58) ----------

    public async Task<InvoiceResponse> ReportPaymentAsync(Guid userId, Guid invoiceId, ReportPaymentRequest r, CancellationToken ct)
    {
        await EnsureActiveAsync(userId, ct);
        var (invoice, tenancy) = await FindAsync(invoiceId, userId, ct);
        if (tenancy.Room is null) throw new AppException(409, "SELF_MANAGED_ROOM", "In a self-managed room the representative records payments.");
        var member = tenancy.TenancyMembers.FirstOrDefault(m => m.UserId == userId && m.Status == TenancyMemberStatus.Active)
            ?? throw new AppException(403, "FORBIDDEN", "Only current members can report a payment.");
        EnsurePayable(invoice);

        var errors = new Dictionary<string, string[]>();
        var amount = Amount(r.Amount, invoice, errors);
        var proof = Url(r.ProofImageUrl, "proofImageUrl", errors);
        Throw(errors);

        invoices.AddPayment(new InvoicePayment
        {
            Id = Guid.CreateVersion7(), InvoiceId = invoice.Id, PayerMemberId = member.Id, PayerMember = member, Amount = amount,
            Method = PaymentMethod.BankTransfer, ProofImageUrl = proof, Status = PaymentStatus.Pending, CreatedAt = Now(),
        });
        await unitOfWork.SaveChangesAsync(ct);
        await notifications.NotifyAsync(tenancy.LandlordId!.Value, NotificationType.PaymentSubmitted, Args(tenancy, invoice, amount),
            new Dictionary<string, string> { ["invoiceId"] = invoice.Id.ToString() }, ct);
        return ToResponse(invoice, tenancy, userId, await PayoutAsync(tenancy, ct));
    }

    public async Task<InvoiceResponse> ConfirmPaymentAsync(Guid userId, Guid invoiceId, Guid paymentId, ConfirmPaymentRequest r, CancellationToken ct)
    {
        await EnsureActiveAsync(userId, ct);
        var (invoice, tenancy) = await FindAsync(invoiceId, userId, ct);
        var payment = PendingPayment(invoice, tenancy, userId, paymentId);
        EnsurePayable(invoice);
        var errors = new Dictionary<string, string[]>();
        // Chủ trọ nhận ít hơn số người thuê báo: ghi đúng số thực nhận (xác nhận một phần).
        var amount = Amount(r.Amount ?? Math.Min(payment.Amount, invoice.TotalAmount - invoice.PaidAmount), invoice, errors);
        Throw(errors);

        payment.Amount = amount;
        payment.Status = PaymentStatus.Confirmed;
        payment.ConfirmedById = userId;
        payment.ConfirmedAt = Now();
        Recalculate(invoice);
        await unitOfWork.SaveChangesAsync(ct);
        if (payment.PayerMember?.UserId is { } payer)
            await notifications.NotifyAsync(payer, NotificationType.PaymentConfirmed, Args(tenancy, invoice, amount),
                new Dictionary<string, string> { ["invoiceId"] = invoice.Id.ToString() }, ct);
        return ToResponse(invoice, tenancy, userId, await PayoutAsync(tenancy, ct));
    }

    public async Task<InvoiceResponse> RejectPaymentAsync(Guid userId, Guid invoiceId, Guid paymentId, CancellationToken ct)
    {
        await EnsureActiveAsync(userId, ct);
        var (invoice, tenancy) = await FindAsync(invoiceId, userId, ct);
        var payment = PendingPayment(invoice, tenancy, userId, paymentId);
        payment.Status = PaymentStatus.Rejected;
        await unitOfWork.SaveChangesAsync(ct);
        if (payment.PayerMember?.UserId is { } payer)
            await notifications.NotifyAsync(payer, NotificationType.PaymentRejected, Args(tenancy, invoice, payment.Amount),
                new Dictionary<string, string> { ["invoiceId"] = invoice.Id.ToString() }, ct);
        return ToResponse(invoice, tenancy, userId, await PayoutAsync(tenancy, ct));
    }

    /// <summary>Chủ trọ ghi nhận tiền mặt; phòng tự quản: người đại diện ghi nhận đã thanh toán (BR-59).</summary>
    public async Task<InvoiceResponse> RecordCashAsync(Guid userId, Guid invoiceId, ConfirmPaymentRequest r, CancellationToken ct)
    {
        await EnsureActiveAsync(userId, ct);
        var (invoice, tenancy) = await FindAsync(invoiceId, userId, ct);
        EnsureBiller(tenancy, userId);
        EnsurePayable(invoice);
        var errors = new Dictionary<string, string[]>();
        var amount = Amount(r.Amount, invoice, errors);
        Throw(errors);

        var now = Now();
        invoices.AddPayment(new InvoicePayment
        {
            Id = Guid.CreateVersion7(), InvoiceId = invoice.Id, Amount = amount, Method = PaymentMethod.Cash,
            Status = PaymentStatus.Confirmed, ConfirmedById = userId, ConfirmedAt = now, CreatedAt = now,
        });
        Recalculate(invoice);
        await unitOfWork.SaveChangesAsync(ct);
        return ToResponse(invoice, tenancy, userId, await PayoutAsync(tenancy, ct));
    }

    // ---------- Chủ trọ (FR-INV-09) ----------

    public async Task<LandlordIncomeResponse> GetIncomeAsync(Guid landlordId, int? year, CancellationToken ct)
    {
        var y = year ?? Today().Year;
        if (y is < 2000 or > 2100)
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["year"] = ["Year is invalid."] } };
        var billed = await invoices.GetLandlordInvoicesAsync(landlordId, y, ct);
        // Tiền thu tính theo tháng (giờ Việt Nam) chủ trọ xác nhận đã nhận.
        var from = new DateTime(y, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
        var payments = await invoices.GetLandlordConfirmedPaymentsAsync(landlordId, from, from.AddYears(1), ct);
        var months = Enumerable.Range(1, 12).Select(m => new MonthlyIncome($"{y:D4}-{m:D2}",
            billed.Where(i => i.Period.Month == m).Sum(i => i.TotalAmount),
            payments.Where(p => p.ConfirmedAt!.Value.AddHours(7).Month == m).Sum(p => p.Amount))).ToList();
        var unpaid = (await invoices.GetLandlordUnpaidAsync(landlordId, ct)).Select(i => new UnpaidInvoice(
            i.Id, i.TenancyId, i.Tenancy.DisplayName, i.Period.ToString("yyyy-MM"), i.Status, i.DueDate, i.TotalAmount, i.TotalAmount - i.PaidAmount)).ToList();
        return new LandlordIncomeResponse(y, months, months.Sum(m => m.Collected), unpaid);
    }

    // ---------- Job (FR-INV-02, FR-INV-07, BR-53) ----------

    public async Task<(int Drafts, int Overdue, int Reminders)> RunScheduledAsync(CancellationToken ct)
    {
        var today = Today();
        var period = new DateOnly(today.Year, today.Month, 1);
        var drafts = 0;
        foreach (var (tenancyId, landlordId) in await invoices.GetDueForDraftAsync(period, today.Day, ct))
        {
            var tenancy = await tenancies.GetAsync(tenancyId, ct);
            if (tenancy is null) continue;
            try
            {
                await BuildDraftAsync(tenancy, period, landlordId, ct);
                drafts++;
            }
            catch (AppException)
            {
                // Hai lần chạy chồng nhau hoặc chủ trọ vừa tự lập: bỏ qua, lượt sau không còn thấy lượt thuê này.
            }
        }

        var overdue = await invoices.MarkOverdueAsync(today, ct);

        var reminders = 0;
        foreach (var invoice in await invoices.GetReminderCandidatesAsync(today, ct))
        {
            var due = invoice.DueDate!.Value;
            var daysLate = today.DayNumber - due.DayNumber;
            // FR-INV-07: trước hạn 1 ngày, đúng ngày hạn, và mỗi 3 ngày khi quá hạn.
            if (daysLate is not (-1 or 0) && (daysLate < 0 || daysLate % 3 != 0)) continue;
            invoice.LastReminderDate = today;
            await unitOfWork.SaveChangesAsync(ct);
            await NotifyMembersAsync(invoice.Tenancy, null, NotificationType.InvoiceReminder, invoice, invoice.TotalAmount - invoice.PaidAmount, ct);
            reminders++;
        }

        return (drafts, overdue, reminders);
    }

    // ---------- Lập hóa đơn ----------

    /// <summary>BR-55, BR-56, bảng 12.6a. Phòng tự quản chỉ có dòng tiền phòng, các dòng khác nhập tay. Mô tả lưu tiếng Anh; app hiển thị theo ItemType.</summary>
    private async Task<Invoice> BuildDraftAsync(Tenancy tenancy, DateOnly period, Guid createdBy, CancellationToken ct)
    {
        if (await invoices.ExistsAsync(tenancy.Id, period, false, ct))
            throw new AppException(409, "INVOICE_EXISTS", "This period already has an invoice.");

        var now = Now();
        var invoice = new Invoice
        {
            Id = Guid.CreateVersion7(), TenancyId = tenancy.Id, Period = period, Status = InvoiceStatus.Draft, CreatedById = createdBy,
            CreatedAt = now, UpdatedAt = now,
        };
        short order = 0;
        AddLine(invoice, InvoiceItemType.Rent, $"Rent {period:MM/yyyy}", 1, tenancy.MonthlyRent, null, null, order++);

        if (tenancy.Room is { } room)
        {
            var readings = await invoices.GetReadingsAsync(tenancy.Id, ct);
            var reading = readings.FirstOrDefault(r => !r.IsInitial && r.Period == period && r.Status == MeterReadingStatus.Confirmed)
                ?? throw new AppException(409, "READING_REQUIRED", "Enter or confirm this period's meter readings first.");
            var previous = Previous(readings, reading)!;
            var p = room.Property;
            // BR-56: "số thành viên đang ở" là số thành viên chưa rời phòng tại ngày chốt.
            var billingDate = new DateOnly(period.Year, period.Month, tenancy.BillingDay);
            var people = tenancy.TenancyMembers.Count(m => m.Status != TenancyMemberStatus.Invited && m.JoinedAt <= billingDate
                && (m.LeftAt is null || m.LeftAt > billingDate));

            var kwh = Usage(previous.ElectricityReading, reading.ElectricityReading, reading.ElectricityOldFinal, reading.ElectricityNewStart);
            AddLine(invoice, InvoiceItemType.Electricity, "Electricity", kwh, p.ElectricityPrice, previous.ElectricityReading, reading.ElectricityReading, order++);
            switch (p.WaterBillingType)
            {
                case WaterBillingType.PerCubicMeter:
                    var m3 = Usage(previous.WaterReading ?? 0, reading.WaterReading ?? 0, reading.WaterOldFinal, reading.WaterNewStart);
                    AddLine(invoice, InvoiceItemType.Water, "Water", m3, p.WaterPrice, previous.WaterReading, reading.WaterReading, order++);
                    break;
                case WaterBillingType.PerPerson:
                    AddLine(invoice, InvoiceItemType.Water, $"Water ({people} people)", people, p.WaterPrice, null, null, order++);
                    break;
                default:
                    AddLine(invoice, InvoiceItemType.Water, "Water (flat rate)", 1, p.WaterPrice, null, null, order++);
                    break;
            }
            foreach (var (type, name, fee, billing) in new[]
                     {
                         (InvoiceItemType.Internet, "Internet", p.InternetFee, p.InternetBillingType),
                         (InvoiceItemType.Trash, "Trash", p.TrashFee, p.TrashBillingType),
                         (InvoiceItemType.Parking, "Parking", p.ParkingFee, p.ParkingBillingType),
                     })
            {
                if (fee <= 0) continue;
                var perPerson = billing == FeeBillingType.PerPerson;
                AddLine(invoice, type, perPerson ? $"{name} ({people} people)" : name, perPerson ? people : 1, fee, null, null, order++);
            }
        }

        invoice.TotalAmount = invoice.InvoiceItems.Sum(x => x.Amount);
        invoices.Add(invoice);
        // Hai request cùng lúc: unique index ux_invoices_one_per_period chặn bản thứ hai (409).
        await unitOfWork.SaveChangesAsync(ct);
        return invoice;
    }

    private static InvoiceItem AddLine(Invoice invoice, string type, string description, decimal quantity, long unitPrice, int? previous, int? current, short order)
    {
        var item = new InvoiceItem
        {
            Id = Guid.CreateVersion7(), InvoiceId = invoice.Id, ItemType = type, Description = description, Quantity = quantity,
            UnitPrice = unitPrice, Amount = (long)(quantity * unitPrice), PreviousReading = previous, CurrentReading = current, SortOrder = order,
        };
        invoice.InvoiceItems.Add(item);
        return item;
    }

    // ---------- Hỗ trợ chỉ số ----------

    /// <summary>BR-54: thay đồng hồ thì tiêu thụ = (cuối đồng hồ cũ - kỳ trước) + (mới - khởi điểm đồng hồ mới).</summary>
    private static int Usage(int previous, int current, int? oldFinal, int? newStart) =>
        oldFinal is { } f && newStart is { } s ? f - previous + (current - s) : current - previous;

    private static void ValidateAgainst(MeterReading? previous, MeterReading reading, List<MeterReading> all, bool confirmHighUsage)
    {
        if (previous is null) throw new AppException(409, "INITIAL_READING_MISSING", "The starting meter reading is missing.");
        var errors = new Dictionary<string, string[]>();
        Check("electricity", previous.ElectricityReading, reading.ElectricityReading, reading.ElectricityOldFinal, reading.ElectricityNewStart);
        if (reading.WaterReading is { } water) Check("water", previous.WaterReading ?? 0, water, reading.WaterOldFinal, reading.WaterNewStart);
        Throw(errors);

        if (confirmHighUsage) return;
        var high = new Dictionary<string, string[]>();
        HighUsage("electricityReading", r => r.ElectricityReading, r => r.ElectricityOldFinal, r => r.ElectricityNewStart);
        if (reading.WaterReading is not null) HighUsage("waterReading", r => r.WaterReading ?? 0, r => r.WaterOldFinal, r => r.WaterNewStart);
        // BR-54: không chặn, chỉ yêu cầu xác nhận lại (gửi lại với confirmHighUsage = true).
        if (high.Count > 0)
            throw new AppException(409, "HIGH_USAGE_CONFIRMATION_REQUIRED", "Usage is much higher than usual. Check the readings and confirm.") { Errors = high };

        void Check(string meter, int prev, int current, int? oldFinal, int? newStart)
        {
            if ((oldFinal is null) != (newStart is null))
                errors[$"{meter}Replaced"] = ["Enter both the old meter's final reading and the new meter's starting reading."];
            else if (oldFinal is { } f && newStart is { } s)
            {
                if (f < prev || f > MaxReading) errors[$"{meter}Replaced.oldFinal"] = [$"The old meter's final reading must be at least {prev}."];
                if (s < 0 || s > current) errors[$"{meter}Replaced.newStart"] = ["The new meter's starting reading must be between 0 and the current reading."];
            }
            else if (current < prev)
                errors[$"{meter}Reading"] = [$"The reading must be at least the previous one ({prev}), unless the meter was replaced."];
        }

        void HighUsage(string field, Func<MeterReading, int> value, Func<MeterReading, int?> oldFinal, Func<MeterReading, int?> newStart)
        {
            var history = Chronological(all.Where(r => r.Status == MeterReadingStatus.Confirmed && r.Id != reading.Id && r.Period < reading.Period))
                .ToList();
            var usages = history.Skip(1).Select((r, i) => Usage(value(history[i]), value(r), oldFinal(r), newStart(r)))
                .TakeLast(HighUsagePeriods).ToList();
            var usage = Usage(value(previous), value(reading), oldFinal(reading), newStart(reading));
            if (usages.Count > 0 && usages.Average() > 0 && usage > HighUsageFactor * usages.Average())
                high[field] = [$"This period used {usage}, more than {HighUsageFactor} times the recent average ({usages.Average():0.#})."];
        }
    }

    /// <summary>Chỉ số đầu kỳ trước, sau đó các kỳ theo thứ tự thời gian.</summary>
    private static IEnumerable<MeterReading> Chronological(IEnumerable<MeterReading> readings) =>
        readings.OrderBy(r => r.Period).ThenBy(r => r.IsInitial ? 0 : 1);

    /// <summary>Chỉ số đã xác nhận ngay trước kỳ của reading (chỉ số đầu kỳ nếu là kỳ đầu).</summary>
    private static MeterReading? Previous(List<MeterReading> all, MeterReading reading) => reading.IsInitial
        ? null
        : Chronological(all.Where(r => r.Status == MeterReadingStatus.Confirmed && r.Id != reading.Id && (r.IsInitial ? r.Period <= reading.Period : r.Period < reading.Period)))
            .LastOrDefault();

    // ---------- Hỗ trợ chung ----------

    private void Recalculate(Invoice invoice)
    {
        // BR-58: số đã thanh toán = tổng các khoản đã xác nhận; đủ thì Đã thanh toán.
        invoice.PaidAmount = invoice.InvoicePayments.Where(p => p.Status == PaymentStatus.Confirmed).Sum(p => p.Amount);
        invoice.Status = invoice.PaidAmount >= invoice.TotalAmount ? InvoiceStatus.Paid
            : invoice.Status == InvoiceStatus.Overdue ? InvoiceStatus.Overdue
            : InvoiceStatus.PartiallyPaid;
        invoice.UpdatedAt = Now();
    }

    private static InvoicePayment PendingPayment(Invoice invoice, Tenancy tenancy, Guid userId, Guid paymentId)
    {
        if (tenancy.LandlordId != userId) throw new AppException(403, "FORBIDDEN", "Only the landlord can confirm payments.");
        var payment = invoice.InvoicePayments.FirstOrDefault(p => p.Id == paymentId)
            ?? throw new AppException(404, "PAYMENT_NOT_FOUND", "Payment not found.");
        if (payment.Status != PaymentStatus.Pending) throw new AppException(409, "PAYMENT_NOT_PENDING", "This payment was already handled.");
        return payment;
    }

    private static void EnsurePayable(Invoice invoice)
    {
        if (!Payable.Contains(invoice.Status)) throw new AppException(409, "INVOICE_NOT_PAYABLE", "This invoice is not waiting for payment.");
    }

    private static long Amount(long? requested, Invoice invoice, Dictionary<string, string[]> errors)
    {
        var remaining = invoice.TotalAmount - invoice.PaidAmount;
        var amount = requested ?? remaining;
        if (amount < 1 || amount > remaining) errors["amount"] = [$"Amount must be between 1 and the remaining {remaining:N0} VND."];
        return amount;
    }

    private DateOnly Period(string? value, Tenancy tenancy, Dictionary<string, string[]> errors)
    {
        var today = Today();
        var current = new DateOnly(today.Year, today.Month, 1);
        if (!DateOnly.TryParseExact(value ?? "", "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var period))
        {
            errors["period"] = ["Period must look like 2026-11."];
            return current;
        }
        var start = new DateOnly(tenancy.StartDate.Year, tenancy.StartDate.Month, 1);
        if (period < start || period > current) errors["period"] = ["The period must be between the start month and this month."];
        return period;
    }

    private static string? Url(string? value, string field, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var url = value.Trim();
        if (url.Length > 500 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            errors[field] = ["Must be an https URL."];
        return url;
    }

    private async Task NotifyMembersAsync(Tenancy tenancy, Guid? except, string type, Invoice invoice, long amount, CancellationToken ct)
    {
        foreach (var userId in tenancy.TenancyMembers.Where(m => m.Status == TenancyMemberStatus.Active && m.UserId is { } id && id != except)
                     .Select(m => m.UserId!.Value))
            await notifications.NotifyAsync(userId, type, Args(tenancy, invoice, amount),
                new Dictionary<string, string> { ["invoiceId"] = invoice.Id.ToString(), ["tenancyId"] = tenancy.Id.ToString() }, ct);
    }

    private static Dictionary<string, string> Args(Tenancy tenancy, Invoice invoice, long amount) => new()
    {
        ["room"] = tenancy.DisplayName, ["period"] = invoice.Period.ToString("MM/yyyy"), ["amount"] = amount.ToString("N0", CultureInfo.InvariantCulture),
        ["due"] = invoice.DueDate?.ToString("dd/MM/yyyy") ?? "",
    };

    /// <summary>Tài khoản nhận tiền của chủ trọ (đủ 4 trường), null với phòng tự quản hoặc chưa khai báo.</summary>
    private async Task<User?> PayoutAsync(Tenancy tenancy, CancellationToken ct) =>
        tenancy.LandlordId is { } id && await users.GetByIdAsync(id, ct) is { BankBin: not null, BankAccountNumber: not null } landlord ? landlord : null;

    private InvoiceResponse ToResponse(Invoice i, Tenancy tenancy, Guid userId, User? payout)
    {
        var remaining = i.TotalAmount - i.PaidAmount;
        VietQrResponse? qr = null;
        if (payout is not null && remaining > 0 && Payable.Contains(i.Status))
        {
            // BR-58: nội dung "mã phòng + kỳ", chỉ chữ không dấu để mọi ngân hàng nhận đúng.
            var content = $"{RoomCode(tenancy)} T{i.Period:MMyyyy}";
            var url = $"https://img.vietqr.io/image/{payout.BankBin}-{payout.BankAccountNumber}-compact2.png?amount={remaining}"
                + $"&addInfo={Uri.EscapeDataString(content)}&accountName={Uri.EscapeDataString(payout.BankAccountName!)}";
            qr = new VietQrResponse(url, payout.BankBin!, payout.BankName!, payout.BankAccountNumber!, payout.BankAccountName!, remaining, content);
        }
        return new InvoiceResponse(
            i.Id, tenancy.Id, tenancy.DisplayName, i.Period.ToString("yyyy-MM"), i.Status, i.SentAt, i.DueDate, i.TotalAmount, i.PaidAmount,
            remaining, i.Note,
            i.InvoiceItems.OrderBy(x => x.SortOrder).Select(x => new InvoiceItemResponse(
                x.Id, x.ItemType, x.Description, x.Quantity, x.UnitPrice, x.Amount, x.PreviousReading, x.CurrentReading)).ToList(),
            i.InvoicePayments.OrderBy(p => p.CreatedAt).Select(p => new InvoicePaymentResponse(
                p.Id, p.PayerMember?.DisplayName, p.Amount, p.Method, p.ProofImageUrl, p.Status, p.ConfirmedAt, p.CreatedAt)).ToList(),
            qr, CanBill(tenancy, userId), i.CreatedAt);
    }

    /// <summary>Mã phòng trong nội dung chuyển khoản: chữ đầu tên phòng (bỏ dấu) và 4 ký tự cuối mã lượt thuê.</summary>
    private static string RoomCode(Tenancy t)
    {
        var name = (t.Room?.Title ?? t.DisplayName).Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var letters = new StringBuilder();
        foreach (var c in name.Where(c => char.IsAsciiLetterOrDigit(c)).Take(6)) letters.Append(char.ToUpperInvariant(c));
        return letters + t.Id.ToString("N")[^4..].ToUpperInvariant();
    }

    private static MeterReadingResponse ToResponse(MeterReading r, MeterReading? previous) => new(
        r.Id, r.Period.ToString("yyyy-MM"), r.IsInitial, r.ElectricityReading, r.WaterReading, r.ElectricityOldFinal, r.ElectricityNewStart,
        r.WaterOldFinal, r.WaterNewStart,
        previous is null ? null : Usage(previous.ElectricityReading, r.ElectricityReading, r.ElectricityOldFinal, r.ElectricityNewStart),
        previous is null || r.WaterReading is null ? null : Usage(previous.WaterReading ?? 0, r.WaterReading.Value, r.WaterOldFinal, r.WaterNewStart),
        r.PhotoUrl, r.Status, ChatService.Person(r.SubmittedBy), r.ConfirmedAt, r.CreatedAt);

    private static bool IsManual(InvoiceItem item, Tenancy tenancy) =>
        tenancy.Room is null ? item.ItemType != InvoiceItemType.Rent : RoomManualTypes.Contains(item.ItemType);

    private static bool IsRepresentative(Tenancy t, Guid userId) =>
        t.TenancyMembers.Any(m => m.UserId == userId && m.IsRepresentative && m.Status == TenancyMemberStatus.Active);

    /// <summary>Lập, sửa, gửi, hủy hóa đơn: chủ trọ với lượt thuê của phòng, người đại diện với phòng tự quản (BR-59).</summary>
    private static bool CanBill(Tenancy t, Guid userId) => t.Room is not null ? t.LandlordId == userId : IsRepresentative(t, userId);

    private static void EnsureBiller(Tenancy t, Guid userId)
    {
        if (!CanBill(t, userId))
            throw new AppException(403, "NOT_TENANCY_MANAGER", t.Room is not null ? "Only the landlord can manage invoices." : "Only the representative can manage invoices.");
    }

    private static void EnsureViewer(Tenancy t, Guid userId)
    {
        if (t.LandlordId != userId && !t.TenancyMembers.Any(m => m.UserId == userId && m.Status != TenancyMemberStatus.Invited))
            throw new AppException(404, "TENANCY_NOT_FOUND", "Tenancy not found.");
    }

    private static void EnsureActiveTenancy(Tenancy t)
    {
        // BR-50: lượt thuê đã kết thúc không lập thêm hóa đơn, không nhập chỉ số.
        if (t.Status != TenancyStatus.Active) throw new AppException(409, "TENANCY_ENDED", "This tenancy has ended.");
    }

    private async Task<(Invoice Invoice, Tenancy Tenancy)> FindAsync(Guid invoiceId, Guid userId, CancellationToken ct)
    {
        var invoice = await invoices.GetAsync(invoiceId, ct);
        var tenancy = invoice is null ? null : await tenancies.GetAsync(invoice.TenancyId, ct);
        // Người thuê không thấy hóa đơn nháp.
        if (invoice is null || tenancy is null
            || (tenancy.LandlordId != userId && !tenancy.TenancyMembers.Any(m => m.UserId == userId && m.Status != TenancyMemberStatus.Invited))
            || (invoice.Status == InvoiceStatus.Draft && !CanBill(tenancy, userId)))
            throw new AppException(404, "INVOICE_NOT_FOUND", "Invoice not found.");
        return (invoice, tenancy);
    }

    private async Task<Tenancy> FindTenancyAsync(Guid tenancyId, CancellationToken ct) =>
        await tenancies.GetAsync(tenancyId, ct) ?? throw new AppException(404, "TENANCY_NOT_FOUND", "Tenancy not found.");

    private async Task<User> EnsureActiveAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(userId, ct) ?? throw new AppException(401, "UNAUTHORIZED", "Please sign in again.");
        if (user.Status == UserStatus.Locked)
            throw new AppException(403, "ACCOUNT_LOCKED", $"Your account has been locked. Reason: {user.LockReason}");
        return user;
    }

    private static void Throw(Dictionary<string, string[]> errors)
    {
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
    }

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private DateOnly Today() => DateOnly.FromDateTime(Now().AddHours(7));
}
