using System.Globalization;
using System.Text.Json;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Services;

/// <summary>
/// FR-SPL-01 đến FR-SPL-07, BR-60 đến BR-66. Chỉ thành viên có tài khoản của lượt thuê mới tạo chi tiêu và xem số dư; người trả và
/// người tham gia là thành viên bất kỳ của lượt thuê (kể cả thành viên tạm, người đã rời). Số tiền luôn là số nguyên VNĐ.
/// </summary>
public sealed class ExpenseService(
    IExpenseRepository expenses,
    ITenancyRepository tenancies,
    IInvoiceRepository invoices,
    IAuditLogRepository audit,
    INotificationService notifications,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IExpenseService
{
    public const int PageSize = 20;
    public const long MinExpense = 1000, MaxMoney = 1_000_000_000;

    /// <summary>BR-65: trả nợ chưa xác nhận sau 7 ngày thì người trả được nhắc; nhắc lại cách nhau ít nhất 1 ngày.</summary>
    public static readonly TimeSpan RemindAfter = TimeSpan.FromDays(7), RemindEvery = TimeSpan.FromDays(1);

    private static readonly string[] Categories = [ExpenseCategory.Groceries, ExpenseCategory.Utilities, ExpenseCategory.Household, ExpenseCategory.Other];
    private static readonly string[] SplitTypes = [SplitType.Equal, SplitType.Exact, SplitType.Percentage, SplitType.ByDays];
    private static readonly string[] BilledStatuses = [InvoiceStatus.Sent, InvoiceStatus.PartiallyPaid, InvoiceStatus.Overdue, InvoiceStatus.Paid];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Split(string Type, List<(TenancyMember Member, decimal? Value)> Participants, List<long> Shares);

    // ---------- Chi tiêu chung (FR-SPL-01, FR-SPL-05) ----------

    public async Task<PagedResponse<ExpenseResponse>> GetPageAsync(Guid userId, Guid tenancyId, string? kind, int page, CancellationToken ct)
    {
        var (tenancy, me) = await ViewerAsync(tenancyId, userId, ct);
        var k = kind is null ? null : new[] { ExpenseKind.Expense, ExpenseKind.Settlement }.FirstOrDefault(x => string.Equals(x, kind.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw Invalid("kind", "Kind must be Expense or Settlement.");
        page = Math.Max(1, page);
        var (items, total) = await expenses.GetPageAsync(tenancy.Id, k, page, PageSize, ct);
        return new PagedResponse<ExpenseResponse>(items.Select(e => ToResponse(e, tenancy, me)).ToList(), page, PageSize, total);
    }

    public async Task<ExpenseResponse> GetAsync(Guid userId, Guid expenseId, CancellationToken ct)
    {
        var (expense, tenancy, me) = await FindAsync(expenseId, userId, ct);
        return ToResponse(expense, tenancy, me);
    }

    public async Task<ExpenseResponse> CreateAsync(Guid userId, Guid tenancyId, ExpenseRequest r, CancellationToken ct)
    {
        var (tenancy, me) = await ViewerAsync(tenancyId, userId, ct);
        EnsureActiveMember(tenancy, me);
        var errors = new Dictionary<string, string[]>();
        var title = Text(r.Title, 150, "title", required: true, errors);
        var amount = r.Amount ?? 0;
        if (amount is < MinExpense or > MaxMoney) errors["amount"] = ["Amount must be between 1,000 and 1,000,000,000 VND."];
        var category = Categories.FirstOrDefault(c => string.Equals(c, r.Category?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (category is null) errors["category"] = [$"Category must be one of: {string.Join(", ", Categories)}."];
        var payer = Member(tenancy, r.PaidByMemberId, "paidByMemberId", errors);
        var date = Date(r.ExpenseDate, tenancy, "expenseDate", errors);
        var receipt = Url(r.ReceiptUrl, errors);
        var note = Text(r.Note, 300, "note", required: false, errors);
        var split = errors.Count == 0 ? BuildSplit(tenancy, amount, payer!, r.SplitType, r.Participants, errors) : null;
        Throw(errors);

        var now = Now();
        var expense = new SharedExpense
        {
            Id = Guid.CreateVersion7(), TenancyId = tenancy.Id, Kind = ExpenseKind.Expense, Title = title, Category = category, Amount = amount,
            PaidByMemberId = payer!.Id, PaidByMember = payer, ExpenseDate = date, ReceiptUrl = receipt, Note = note,
            Status = ExpenseStatus.Confirmed, ConfirmedAt = now, CreatedById = userId, CreatedAt = now, UpdatedAt = now,
        };
        ApplySplit(expense, split!, isNew: true);
        expenses.Add(expense);
        await unitOfWork.SaveChangesAsync(ct);
        await NotifyParticipantsAsync(expense, me, NotificationType.ExpenseAdded, [], ct);
        return ToResponse((await expenses.GetAsync(expense.Id, ct))!, tenancy, me);
    }

    /// <summary>BR-66: chỉ người tạo sửa được; chi tiêu gắn hóa đơn chỉ đổi cách chia (các trường khác bỏ qua).</summary>
    public async Task<ExpenseResponse> UpdateAsync(Guid userId, Guid expenseId, ExpenseRequest r, CancellationToken ct)
    {
        var (expense, tenancy, me) = await FindAsync(expenseId, userId, ct);
        EnsureCreator(expense, userId);
        if (expense.Kind == ExpenseKind.Settlement)
            throw new AppException(409, "SETTLEMENT_NOT_EDITABLE", "A payment cannot be edited. Delete it and record it again.");
        var before = Snapshot(expense);
        var oldParticipants = expense.ExpenseShares.Select(s => s.MemberId).ToHashSet();
        var errors = new Dictionary<string, string[]>();
        if (expense.InvoiceId is null)
        {
            var title = Text(r.Title, 150, "title", required: true, errors);
            var amount = r.Amount ?? 0;
            if (amount is < MinExpense or > MaxMoney) errors["amount"] = ["Amount must be between 1,000 and 1,000,000,000 VND."];
            var category = Categories.FirstOrDefault(c => string.Equals(c, r.Category?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (category is null) errors["category"] = [$"Category must be one of: {string.Join(", ", Categories)}."];
            var payer = Member(tenancy, r.PaidByMemberId, "paidByMemberId", errors);
            var date = Date(r.ExpenseDate, tenancy, "expenseDate", errors);
            var receipt = Url(r.ReceiptUrl, errors);
            var note = Text(r.Note, 300, "note", required: false, errors);
            if (errors.Count == 0)
            {
                expense.Title = title;
                expense.Amount = amount;
                expense.Category = category;
                expense.PaidByMemberId = payer!.Id;
                expense.PaidByMember = payer;
                expense.ExpenseDate = date;
                expense.ReceiptUrl = receipt;
                expense.Note = note;
            }
        }
        var split = errors.Count == 0 ? BuildSplit(tenancy, expense.Amount, expense.PaidByMember, r.SplitType, r.Participants, errors) : null;
        Throw(errors);

        ApplySplit(expense, split!, isNew: false);
        expense.UpdatedAt = Now();
        Log(userId, AuditAction.UpdateExpense, expense, before, Snapshot(expense));
        await unitOfWork.SaveChangesAsync(ct);
        await NotifyParticipantsAsync(expense, me, NotificationType.ExpenseUpdated, oldParticipants, ct);
        return ToResponse((await expenses.GetAsync(expense.Id, ct))!, tenancy, me);
    }

    public async Task DeleteAsync(Guid userId, Guid expenseId, CancellationToken ct)
    {
        var (expense, _, me) = await FindAsync(expenseId, userId, ct);
        EnsureCreator(expense, userId);
        if (expense.Kind == ExpenseKind.Settlement)
        {
            // Trả nợ đã xác nhận đã tính vào số dư: không xóa được.
            if (expense.Status == ExpenseStatus.Confirmed)
                throw new AppException(409, "SETTLEMENT_CONFIRMED", "A confirmed payment cannot be deleted.");
        }
        else if (expense.InvoiceId is not null)
            throw new AppException(409, "INVOICE_EXPENSE_LOCKED", "An invoice split can only change how it is split. Cancel the invoice to remove it.");

        expense.DeletedAt = Now();
        expense.UpdatedAt = Now();
        if (expense.Kind == ExpenseKind.Expense) Log(userId, AuditAction.DeleteExpense, expense, Snapshot(expense), null);
        await unitOfWork.SaveChangesAsync(ct);
        if (expense.Kind == ExpenseKind.Expense) await NotifyParticipantsAsync(expense, me, NotificationType.ExpenseDeleted, [], ct);
    }

    public async Task<List<ExpenseHistoryItem>> GetHistoryAsync(Guid userId, Guid expenseId, CancellationToken ct)
    {
        await FindAsync(expenseId, userId, ct);
        return (await expenses.GetHistoryAsync(expenseId, ct)).Select(l => new ExpenseHistoryItem(
            l.Id, ChatService.Person(l.Actor), l.Action, l.Reason, Parse(l.OldData), Parse(l.NewData), l.CreatedAt)).ToList();
    }

    // ---------- Chia hóa đơn tiền phòng (FR-SPL-02, BR-63) ----------

    public async Task<ExpenseResponse> SplitInvoiceAsync(Guid userId, Guid invoiceId, SplitInvoiceRequest r, CancellationToken ct)
    {
        var invoice = await invoices.GetAsync(invoiceId, ct) ?? throw new AppException(404, "INVOICE_NOT_FOUND", "Invoice not found.");
        var (tenancy, me) = await ViewerAsync(invoice.TenancyId, userId, ct);
        EnsureActiveMember(tenancy, me);
        if (!BilledStatuses.Contains(invoice.Status))
            throw new AppException(409, "INVOICE_NOT_SENT", "Only a sent invoice can be split.");
        // BR-63: mỗi hóa đơn chỉ được chia một lần (unique index chặn khi hai người bấm cùng lúc).
        if (await expenses.InvoiceIsSplitAsync(invoice.Id, ct))
            throw new AppException(409, "INVOICE_ALREADY_SPLIT", "This invoice has already been split.");
        if (invoice.TotalAmount < MinExpense) throw new AppException(409, "INVOICE_TOO_SMALL", "The invoice total is below 1,000 VND.");

        var errors = new Dictionary<string, string[]>();
        TenancyMember? payer;
        if (r.PaidByMemberId is not null) payer = Member(tenancy, r.PaidByMemberId, "paidByMemberId", errors);
        else
        {
            // Người đã chuyển tiền cho chủ trọ: lấy từ các khoản đã xác nhận nếu chỉ có một người trả.
            var payers = invoice.InvoicePayments.Where(p => p.Status == PaymentStatus.Confirmed && p.PayerMemberId is not null)
                .Select(p => p.PayerMemberId!.Value).Distinct().ToList();
            payer = payers.Count == 1 ? tenancy.TenancyMembers.FirstOrDefault(m => m.Id == payers[0]) : null;
            if (payer is null) errors["paidByMemberId"] = ["Choose who paid the landlord."];
        }

        var participants = r.Participants;
        var type = r.SplitType ?? SplitType.Equal;
        if (participants is null or { Count: 0 })
        {
            if (!string.Equals(type, SplitType.Equal, StringComparison.OrdinalIgnoreCase))
                errors["participants"] = ["Choose the participants for this split type."];
            // BR-63: mặc định chia đều cho các thành viên đang ở tại ngày chốt (giống số người tính trên hóa đơn).
            var billingDate = new DateOnly(invoice.Period.Year, invoice.Period.Month, tenancy.BillingDay);
            participants = tenancy.TenancyMembers.Where(m => m.Status != TenancyMemberStatus.Invited && m.JoinedAt <= billingDate
                    && (m.LeftAt is null || m.LeftAt > billingDate))
                .OrderBy(m => m.CreatedAt).Select(m => new SplitParticipantInput(m.Id, null)).ToList();
            if (participants.Count == 0 && !errors.ContainsKey("participants")) errors["participants"] = ["Nobody was living in the room on the billing day."];
        }
        var split = errors.Count == 0 ? BuildSplit(tenancy, invoice.TotalAmount, payer!, type, participants, errors) : null;
        Throw(errors);

        var now = Now();
        var expense = new SharedExpense
        {
            Id = Guid.CreateVersion7(), TenancyId = tenancy.Id, Kind = ExpenseKind.Expense, Title = $"Invoice {invoice.Period:MM/yyyy}",
            Category = ExpenseCategory.Invoice, Amount = invoice.TotalAmount, PaidByMemberId = payer!.Id, PaidByMember = payer,
            ExpenseDate = Today(), InvoiceId = invoice.Id, Status = ExpenseStatus.Confirmed, ConfirmedAt = now, CreatedById = userId,
            CreatedAt = now, UpdatedAt = now,
        };
        ApplySplit(expense, split!, isNew: true);
        expenses.Add(expense);
        await unitOfWork.SaveChangesAsync(ct);
        await NotifyParticipantsAsync(expense, me, NotificationType.ExpenseAdded, [], ct);
        return ToResponse((await expenses.GetAsync(expense.Id, ct))!, tenancy, me);
    }

    // ---------- Số dư, gợi ý chuyển khoản (FR-SPL-03, BR-64) ----------

    public async Task<BalancesResponse> GetBalancesAsync(Guid userId, Guid tenancyId, CancellationToken ct)
    {
        var (tenancy, me) = await ViewerAsync(tenancyId, userId, ct);
        var balances = await expenses.GetBalancesAsync(tenancy.Id, ct);
        var members = Members(tenancy);
        var list = members.Select(m => (m, Balance: balances.GetValueOrDefault(m.Id))).ToList();
        var transfers = SplitCalculator.SuggestTransfers(list.Select(x => (x.m.Id, x.Balance)).ToList());
        var byId = members.ToDictionary(m => m.Id);
        var pending = await expenses.GetPendingSettlementsAsync(tenancy.Id, ct);
        return new BalancesResponse(
            balances.GetValueOrDefault(me.Id),
            list.Select(x => new MemberBalance(Ref(x.m), x.Balance)).ToList(),
            transfers.Select(t => new TransferSuggestion(Ref(byId[t.From]), Ref(byId[t.To]), t.Amount, VietQr(byId[t.From], byId[t.To], t.Amount))).ToList(),
            pending.Select(e => ToResponse(e, tenancy, me)).ToList());
    }

    /// <summary>FR-SPL-06: người đang được nợ nhắc một người đang nợ.</summary>
    public async Task RemindDebtAsync(Guid userId, Guid tenancyId, DebtReminderRequest r, CancellationToken ct)
    {
        var (tenancy, me) = await ViewerAsync(tenancyId, userId, ct);
        var target = tenancy.TenancyMembers.FirstOrDefault(m => m.Id == r.MemberId && m.Status != TenancyMemberStatus.Invited)
            ?? throw new AppException(404, "MEMBER_NOT_FOUND", "Member not found.");
        var balances = await expenses.GetBalancesAsync(tenancy.Id, ct);
        var mine = balances.GetValueOrDefault(me.Id);
        var theirs = balances.GetValueOrDefault(target.Id);
        if (mine <= 0 || theirs >= 0 || target.Id == me.Id)
            throw new AppException(409, "NOTHING_OWED", "This member does not owe money to you.");
        if (target.UserId is null)
            throw new AppException(409, "MEMBER_HAS_NO_ACCOUNT", "This member has no account to receive a reminder.");
        // shortcut: chưa giới hạn số lần nhắc; thêm giới hạn nếu bị lạm dụng.
        var amount = Math.Min(mine, -theirs);
        await notifications.NotifyAsync(target.UserId.Value, NotificationType.DebtReminder,
            new Dictionary<string, string> { ["name"] = me.DisplayName, ["amount"] = Money(amount), ["room"] = tenancy.DisplayName },
            new Dictionary<string, string> { ["tenancyId"] = tenancy.Id.ToString() }, ct);
    }

    // ---------- Trả nợ (FR-SPL-04, BR-65) ----------

    public async Task<ExpenseResponse> CreateSettlementAsync(Guid userId, Guid tenancyId, SettlementRequest r, CancellationToken ct)
    {
        var (tenancy, me) = await ViewerAsync(tenancyId, userId, ct);
        var errors = new Dictionary<string, string[]>();
        var to = Member(tenancy, r.ToMemberId, "toMemberId", errors);
        if (to is not null && to.Id == me.Id) errors["toMemberId"] = ["You cannot pay yourself."];
        if (r.Amount is not (> 0 and <= MaxMoney)) errors["amount"] = ["Amount must be between 1 and 1,000,000,000 VND."];
        var date = Date(r.Date, tenancy, "date", errors);
        var note = Text(r.Note, 300, "note", required: false, errors);
        Throw(errors);

        var now = Now();
        var settlement = new SharedExpense
        {
            Id = Guid.CreateVersion7(), TenancyId = tenancy.Id, Kind = ExpenseKind.Settlement, Amount = r.Amount!.Value, PaidByMemberId = me.Id,
            PaidByMember = me, ExpenseDate = date, Note = note, Status = ExpenseStatus.Pending, CreatedById = userId, CreatedAt = now, UpdatedAt = now,
        };
        // Trả nợ có đúng một dòng phần chia: người nhận, đúng số tiền (công thức số dư dùng chung với chi tiêu).
        settlement.ExpenseShares.Add(new ExpenseShare { ExpenseId = settlement.Id, MemberId = to!.Id, Member = to, Amount = settlement.Amount });
        expenses.Add(settlement);
        await unitOfWork.SaveChangesAsync(ct);
        await NotifyConfirmerAsync(tenancy, to, NotificationType.SettlementRecorded, me.DisplayName, settlement, ct);
        return ToResponse((await expenses.GetAsync(settlement.Id, ct))!, tenancy, me);
    }

    public Task<ExpenseResponse> ConfirmSettlementAsync(Guid userId, Guid settlementId, CancellationToken ct) =>
        DecideAsync(userId, settlementId, ExpenseStatus.Confirmed, ct);

    public Task<ExpenseResponse> RejectSettlementAsync(Guid userId, Guid settlementId, CancellationToken ct) =>
        DecideAsync(userId, settlementId, ExpenseStatus.Rejected, ct);

    /// <summary>BR-65: người trả nhắc người nhận xác nhận khi đã chờ quá 7 ngày; mỗi ngày tối đa một lần.</summary>
    public async Task RemindSettlementAsync(Guid userId, Guid settlementId, CancellationToken ct)
    {
        var (s, tenancy, me) = await FindAsync(settlementId, userId, ct);
        if (s.Kind != ExpenseKind.Settlement || s.CreatedById != userId)
            throw new AppException(403, "NOT_SETTLEMENT_PAYER", "Only the person who paid can send a reminder.");
        if (s.Status != ExpenseStatus.Pending) throw new AppException(409, "SETTLEMENT_NOT_PENDING", "This payment was already handled.");
        var now = Now();
        if (now - s.CreatedAt < RemindAfter)
            throw new AppException(409, "REMINDER_TOO_EARLY", "You can send a reminder 7 days after recording the payment.");
        if (s.LastRemindedAt is { } last && now - last < RemindEvery)
            throw new AppException(409, "REMINDER_TOO_SOON", "You already sent a reminder today.");
        s.LastRemindedAt = now;
        await unitOfWork.SaveChangesAsync(ct);
        await NotifyConfirmerAsync(tenancy, Receiver(s, tenancy), NotificationType.SettlementReminder, me.DisplayName, s, ct);
    }

    private async Task<ExpenseResponse> DecideAsync(Guid userId, Guid settlementId, string status, CancellationToken ct)
    {
        var (s, tenancy, me) = await FindAsync(settlementId, userId, ct);
        if (s.Kind != ExpenseKind.Settlement) throw new AppException(404, "SETTLEMENT_NOT_FOUND", "Payment not found.");
        if (!CanConfirm(s, tenancy, userId))
            throw new AppException(403, "NOT_SETTLEMENT_RECEIVER", "Only the person who received the money can confirm it.");
        if (s.Status != ExpenseStatus.Pending) throw new AppException(409, "SETTLEMENT_NOT_PENDING", "This payment was already handled.");
        var now = Now();
        s.Status = status;
        s.ConfirmedAt = status == ExpenseStatus.Confirmed ? now : null;
        s.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(ct);
        if (s.PaidByMember.UserId is { } payer)
            await notifications.NotifyAsync(payer, status == ExpenseStatus.Confirmed ? NotificationType.SettlementConfirmed : NotificationType.SettlementRejected,
                new Dictionary<string, string> { ["name"] = me.DisplayName, ["amount"] = Money(s.Amount) },
                new Dictionary<string, string> { ["tenancyId"] = tenancy.Id.ToString(), ["expenseId"] = s.Id.ToString() }, ct);
        return ToResponse(s, tenancy, me);
    }

    // ---------- Thống kê (FR-SPL-07) ----------

    public async Task<ExpenseStatsResponse> GetStatsAsync(Guid userId, Guid tenancyId, int? year, CancellationToken ct)
    {
        var (tenancy, me) = await ViewerAsync(tenancyId, userId, ct);
        var y = year ?? Today().Year;
        if (y is < 2000 or > 2100) throw Invalid("year", "Year is invalid.");
        var list = await expenses.GetExpensesOfYearAsync(tenancy.Id, y, ct);
        return new ExpenseStatsResponse(y, list.Sum(e => e.Amount),
            list.SelectMany(e => e.ExpenseShares).Where(s => s.MemberId == me.Id).Sum(s => s.Amount),
            Enumerable.Range(1, 12).Select(m => new AmountByKey($"{y:D4}-{m:D2}", list.Where(e => e.ExpenseDate.Month == m).Sum(e => e.Amount))).ToList(),
            list.GroupBy(e => e.Category!).OrderByDescending(g => g.Sum(e => e.Amount)).ThenBy(g => g.Key)
                .Select(g => new AmountByKey(g.Key, g.Sum(e => e.Amount))).ToList());
    }

    // ---------- Hỗ trợ ----------

    /// <summary>Tính phần chia; lỗi đầu vào ghi vào errors theo tên trường.</summary>
    private static Split? BuildSplit(Tenancy tenancy, long amount, TenancyMember payer, string? splitType, List<SplitParticipantInput>? inputs,
        Dictionary<string, string[]> errors)
    {
        var type = SplitTypes.FirstOrDefault(t => string.Equals(t, splitType?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (type is null) { errors["splitType"] = [$"Split type must be one of: {string.Join(", ", SplitTypes)}."]; return null; }
        if (inputs is null or { Count: 0 }) { errors["participants"] = ["Choose at least one participant."]; return null; }
        if (inputs.Count > 20) { errors["participants"] = ["At most 20 participants."]; return null; }
        var members = new List<(TenancyMember, decimal?)>();
        foreach (var (input, i) in inputs.Select((x, i) => (x, i)))
        {
            var m = Member(tenancy, input.MemberId, $"participants[{i}].memberId", errors);
            if (m is not null) members.Add((m, type == SplitType.Equal ? null : input.Value));
        }
        if (errors.Count > 0) return null;
        try
        {
            var shares = SplitCalculator.Split(amount, type, members.Select(x => new SplitInput(x.Item1.Id, x.Item2)).ToList(), payer.Id);
            return new Split(type, members, shares);
        }
        catch (ArgumentException ex)
        {
            errors[ex.ParamName ?? "participants"] = [ex.Message.Split(" (Parameter")[0]];
            return null;
        }
    }

    /// <summary>Ghi phần chia: sửa dòng của người vẫn tham gia, bỏ dòng của người không còn, thêm dòng mới (khóa là expense + thành viên).</summary>
    private void ApplySplit(SharedExpense expense, Split split, bool isNew)
    {
        expense.SplitType = split.Type;
        var keep = new HashSet<Guid>();
        for (var i = 0; i < split.Participants.Count; i++)
        {
            var (member, value) = split.Participants[i];
            keep.Add(member.Id);
            var share = expense.ExpenseShares.FirstOrDefault(s => s.MemberId == member.Id);
            if (share is null)
            {
                share = new ExpenseShare { ExpenseId = expense.Id, MemberId = member.Id, Member = member };
                expense.ExpenseShares.Add(share);
                if (!isNew) expenses.AddShare(share);
            }
            share.Amount = split.Shares[i];
            share.Percentage = split.Type == SplitType.Percentage ? value : null;
            share.DaysStayed = split.Type == SplitType.ByDays ? (short?)value : null;
        }
        foreach (var gone in expense.ExpenseShares.Where(s => !keep.Contains(s.MemberId)).ToList())
        {
            expense.ExpenseShares.Remove(gone);
            expenses.RemoveShare(gone);
        }
    }

    private static object Snapshot(SharedExpense e) => new
    {
        e.Title, e.Amount, e.PaidByMemberId, Date = e.ExpenseDate, e.Category, e.SplitType, e.ReceiptUrl, e.Note,
        Shares = e.ExpenseShares.Select(s => new { s.MemberId, s.Amount, s.Percentage, s.DaysStayed }).ToList(),
    };

    private void Log(Guid userId, string action, SharedExpense e, object? before, object? after) => audit.Add(new AuditLog
    {
        ActorId = userId, Action = action, TargetType = AuditTarget.SharedExpense, TargetId = e.Id.ToString(),
        OldData = before is null ? null : JsonSerializer.Serialize(before, Json), NewData = after is null ? null : JsonSerializer.Serialize(after, Json),
        CreatedAt = Now(),
    });

    /// <summary>FR-SPL-06, BR-66: báo cho người tham gia có tài khoản (trừ người làm), kèm phần của họ.</summary>
    private async Task NotifyParticipantsAsync(SharedExpense e, TenancyMember actor, string type, HashSet<Guid> previous, CancellationToken ct)
    {
        var tenancy = await tenancies.GetAsync(e.TenancyId, ct);
        var targets = e.ExpenseShares.Select(s => s.MemberId).Union(previous).Distinct();
        foreach (var memberId in targets)
        {
            var member = tenancy!.TenancyMembers.FirstOrDefault(m => m.Id == memberId);
            if (member?.UserId is not { } uid || member.Id == actor.Id) continue;
            var share = e.ExpenseShares.FirstOrDefault(s => s.MemberId == memberId)?.Amount ?? 0;
            await notifications.NotifyAsync(uid, type,
                new Dictionary<string, string> { ["name"] = actor.DisplayName, ["title"] = e.Title ?? "", ["amount"] = Money(share), ["total"] = Money(e.Amount) },
                new Dictionary<string, string> { ["tenancyId"] = e.TenancyId.ToString(), ["expenseId"] = e.Id.ToString() }, ct);
        }
    }

    /// <summary>Người nhận tiền xác nhận; người nhận chưa có tài khoản thì người đại diện xác nhận thay.</summary>
    private async Task NotifyConfirmerAsync(Tenancy tenancy, TenancyMember receiver, string type, string payerName, SharedExpense s, CancellationToken ct)
    {
        var confirmer = receiver.UserId ?? tenancy.TenancyMembers.FirstOrDefault(m => m.IsRepresentative && m.Status == TenancyMemberStatus.Active)?.UserId;
        if (confirmer is null) return;
        await notifications.NotifyAsync(confirmer.Value, type,
            new Dictionary<string, string> { ["name"] = payerName, ["amount"] = Money(s.Amount) },
            new Dictionary<string, string> { ["tenancyId"] = tenancy.Id.ToString(), ["expenseId"] = s.Id.ToString() }, ct);
    }

    private static TenancyMember Receiver(SharedExpense s, Tenancy t) => t.TenancyMembers.First(m => m.Id == s.ExpenseShares.Single().MemberId);

    private static bool CanConfirm(SharedExpense s, Tenancy t, Guid userId)
    {
        if (s.Kind != ExpenseKind.Settlement || s.Status != ExpenseStatus.Pending) return false;
        var receiver = Receiver(s, t);
        return receiver.UserId == userId
            || (receiver.UserId is null && t.TenancyMembers.Any(m => m.UserId == userId && m.IsRepresentative && m.Status == TenancyMemberStatus.Active));
    }

    private static void EnsureCreator(SharedExpense e, Guid userId)
    {
        if (e.CreatedById != userId) throw new AppException(403, "NOT_EXPENSE_CREATOR", "Only the person who added this can change it.");
    }

    private static void EnsureActiveMember(Tenancy tenancy, TenancyMember me)
    {
        if (tenancy.Status != TenancyStatus.Active) throw new AppException(409, "TENANCY_ENDED", "This tenancy has ended.");
        if (me.Status != TenancyMemberStatus.Active) throw new AppException(403, "NOT_CURRENT_MEMBER", "Only current members can add expenses.");
    }

    /// <summary>BR-60: người xem là thành viên có tài khoản của lượt thuê (đang ở hoặc đã rời, để còn trả nợ).</summary>
    private async Task<(Tenancy Tenancy, TenancyMember Me)> ViewerAsync(Guid tenancyId, Guid userId, CancellationToken ct)
    {
        var tenancy = await tenancies.GetAsync(tenancyId, ct);
        var me = tenancy?.TenancyMembers.FirstOrDefault(m => m.UserId == userId && m.Status != TenancyMemberStatus.Invited);
        if (tenancy is null || me is null) throw new AppException(404, "TENANCY_NOT_FOUND", "Tenancy not found.");
        if (me.User?.Status == UserStatus.Locked)
            throw new AppException(403, "ACCOUNT_LOCKED", $"Your account has been locked. Reason: {me.User.LockReason}");
        return (tenancy, me);
    }

    private async Task<(SharedExpense Expense, Tenancy Tenancy, TenancyMember Me)> FindAsync(Guid expenseId, Guid userId, CancellationToken ct)
    {
        var expense = await expenses.GetAsync(expenseId, ct) ?? throw new AppException(404, "EXPENSE_NOT_FOUND", "Expense not found.");
        var (tenancy, me) = await ViewerAsync(expense.TenancyId, userId, ct);
        return (expense, tenancy, me);
    }

    /// <summary>BR-60: người trả và người tham gia là thành viên của lượt thuê (kể cả thành viên tạm, người đã rời; không tính lời mời).</summary>
    private static TenancyMember? Member(Tenancy tenancy, Guid? id, string field, Dictionary<string, string[]> errors)
    {
        var member = tenancy.TenancyMembers.FirstOrDefault(m => m.Id == id && m.Status != TenancyMemberStatus.Invited);
        if (member is null) errors[field] = ["Choose a member of this room."];
        return member;
    }

    private static List<TenancyMember> Members(Tenancy t) => t.TenancyMembers.Where(m => m.Status != TenancyMemberStatus.Invited)
        .OrderBy(m => m.Status == TenancyMemberStatus.Left).ThenBy(m => m.CreatedAt).ToList();

    private DateOnly Date(DateOnly? value, Tenancy tenancy, string field, Dictionary<string, string[]> errors)
    {
        var date = value ?? Today();
        var last = tenancy.EndDate is { } end && end < Today() ? end : Today();
        if (date < tenancy.StartDate.AddDays(-31) || date > last) errors[field] = ["The date must be within the tenancy and not in the future."];
        return date;
    }

    private static string? Text(string? value, int max, string field, bool required, Dictionary<string, string[]> errors)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : string.Join(' ', value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (required && text is null) errors[field] = [$"{char.ToUpperInvariant(field[0]) + field[1..]} is required."];
        else if (text is { Length: var n } && n > max) errors[field] = [$"Must not exceed {max} characters."];
        return text;
    }

    private static string? Url(string? value, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var url = value.Trim();
        if (url.Length > 500 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            errors["receiptUrl"] = ["Must be an https URL."];
        return url;
    }

    /// <summary>FR-SPL-03: mã VietQR khi người nhận đã khai báo tài khoản nhận tiền; nội dung chữ không dấu.</summary>
    private static VietQrResponse? VietQr(TenancyMember from, TenancyMember to, long amount)
    {
        if (to.User is not { BankBin: not null, BankAccountNumber: not null, BankAccountName: not null, BankName: not null } u) return null;
        var content = "RoomMate shared expenses";
        var url = $"https://img.vietqr.io/image/{u.BankBin}-{u.BankAccountNumber}-compact2.png?amount={amount}"
            + $"&addInfo={Uri.EscapeDataString(content)}&accountName={Uri.EscapeDataString(u.BankAccountName)}";
        return new VietQrResponse(url, u.BankBin, u.BankName, u.BankAccountNumber, u.BankAccountName, amount, content);
    }

    private ExpenseResponse ToResponse(SharedExpense e, Tenancy tenancy, TenancyMember me) => new(
        e.Id, e.Kind, e.Title, e.Category, e.Amount, Ref(e.PaidByMember), e.ExpenseDate, e.SplitType,
        e.ExpenseShares.Select(s => new ExpenseShareResponse(Ref(s.Member), s.Amount, s.Percentage, s.DaysStayed))
            .OrderBy(s => s.Member.DisplayName).ToList(),
        e.InvoiceId, e.ReceiptUrl, e.Note, e.Status, e.ConfirmedAt, ChatService.Person(e.CreatedBy),
        e.CreatedById == me.UserId && (e.Kind == ExpenseKind.Expense || e.Status != ExpenseStatus.Confirmed),
        CanConfirm(e, tenancy, me.UserId!.Value), e.CreatedAt, e.UpdatedAt);

    private static MemberRef Ref(TenancyMember m) =>
        new(m.Id, m.UserId, m.User?.DeletedAt is null ? m.DisplayName : UserService.DeletedUserName, m.User?.DeletedAt is null ? m.User?.AvatarUrl : null);

    private static JsonElement? Parse(string? json) => json is null ? null : JsonDocument.Parse(json).RootElement.Clone();

    private static string Money(long amount) => amount.ToString("N0", CultureInfo.InvariantCulture);

    private static AppException Invalid(string field, string message) =>
        new(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = new Dictionary<string, string[]> { [field] = [message] } };

    private static void Throw(Dictionary<string, string[]> errors)
    {
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
    }

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private DateOnly Today() => DateOnly.FromDateTime(Now().AddHours(7));
}
