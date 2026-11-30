using System.Security.Cryptography;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Application.Validators;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Services;

/// <summary>
/// FR-TEN-01 đến FR-TEN-07, BR-50 đến BR-54, BR-59, BR-67. Người quản lý lượt thuê là chủ trọ của phòng hoặc người đại diện.
/// </summary>
public sealed class TenancyService(
    ITenancyRepository tenancies,
    IExpenseRepository expenses,
    IChatRepository chat,
    IUserRepository users,
    INotificationService notifications,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ITenancyService
{
    /// <summary>BR-51: phòng tự quản tối đa 10 người.</summary>
    public const int SelfManagedMaxMembers = 10;

    /// <summary>BR-51: mã mời và lời mời hiệu lực 48 giờ.</summary>
    public static readonly TimeSpan InviteLifetime = TimeSpan.FromHours(48);

    public const int RecentInvoiceCount = 6;

    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    // ---------- Tạo ----------

    public async Task<TenancyResponse> CreateForRoomAsync(Guid landlordId, Guid roomId, CreateTenancyRequest request, CancellationToken ct)
    {
        var landlord = await EnsureActiveAsync(landlordId, ct);
        var room = await tenancies.GetLandlordRoomAsync(roomId, landlordId, ct) ?? throw new AppException(404, "ROOM_NOT_FOUND", "Room not found.");
        var input = TenancyValidator.ValidateCreate(request, room.MonthlyRent, room.Deposit,
            room.Property.WaterBillingType == WaterBillingType.PerCubicMeter, Today());
        // BR-50: một phòng tối đa một lượt thuê đang hoạt động (unique index chặn thêm khi hai request cùng lúc).
        if (await tenancies.RoomHasActiveTenancyAsync(room.Id, ct))
            throw new AppException(409, "ROOM_HAS_TENANCY", "This room already has an active tenancy.");
        if (input.Members.Count > room.MaxOccupants) throw TooManyMembers(room.MaxOccupants);

        var now = Now();
        var tenancy = NewTenancy(landlordId, $"{room.Property.Name} - {room.Title}", null, input.StartDate, input.MonthlyRent,
            input.Deposit, input.BillingDay, input.PaymentDueDays, now);
        tenancy.RoomId = room.Id;
        tenancy.LandlordId = landlordId;
        await SetNewCodeAsync(tenancy, now, ct);
        tenancies.Add(tenancy);

        // BR-54: chỉ số đầu kỳ, do chủ trọ nhập nên đã xác nhận.
        tenancies.AddReading(new MeterReading
        {
            Id = Guid.CreateVersion7(), TenancyId = tenancy.Id, Period = new DateOnly(input.StartDate.Year, input.StartDate.Month, 1),
            IsInitial = true, ElectricityReading = input.ElectricityReading!.Value, WaterReading = input.WaterReading,
            SubmittedById = landlordId, Status = MeterReadingStatus.Confirmed, ConfirmedById = landlordId, ConfirmedAt = now, CreatedAt = now,
        });

        var invited = new List<(TenancyMember Member, User? User)>();
        foreach (var m in input.Members)
        {
            // Có email thì người đó tự chấp nhận để vào phòng; chưa có thì là thành viên tạm, mời gộp sau (BR-51).
            var member = NewMember(tenancy.Id, m.FullName, m.Phone, input.StartDate, now);
            if (m.Email is not null)
            {
                var user = await users.GetByEmailAsync(m.Email, ct);
                SetInvite(member, user is { IsVerified: true } ? user : null, m.Email, null, landlordId, now);
                invited.Add((member, user is { IsVerified: true } ? user : null));
            }
            tenancies.AddMember(member);
        }

        AddHousehold(tenancy, now);
        // Tạo lượt thuê thì phòng tự chuyển Đã cho thuê.
        room.Status = RoomStatus.Rented;
        room.AvailableFrom = null;
        room.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(ct);

        foreach (var (member, user) in invited)
            if (user is not null) await NotifyInvitationAsync(user.Id, landlord, tenancy, member, ct);
        return await ResponseAsync(tenancy.Id, landlordId, ct);
    }

    public async Task<TenancyResponse> CreateSelfManagedAsync(Guid userId, CreateSelfManagedTenancyRequest request, CancellationToken ct)
    {
        var user = await EnsureActiveAsync(userId, ct);
        if (user.Role != UserRole.Tenant) throw new AppException(403, "FORBIDDEN", "Only tenants can create a self-managed room.");
        var input = TenancyValidator.ValidateSelfManaged(request, Today());
        await EnsureNotInTenancyAsync(userId, ct);

        var now = Now();
        var tenancy = NewTenancy(userId, input.DisplayName, input.AddressText, input.StartDate, input.MonthlyRent, input.Deposit,
            input.BillingDay, 5, now);
        await SetNewCodeAsync(tenancy, now, ct);
        tenancies.Add(tenancy);
        var me = NewMember(tenancy.Id, user.FullName, user.Phone, input.StartDate, now);
        me.UserId = userId;
        me.IsRepresentative = true;
        tenancies.AddMember(me);
        AddHousehold(tenancy, now);
        await unitOfWork.SaveChangesAsync(ct);
        return await ResponseAsync(tenancy.Id, userId, ct);
    }

    // ---------- Xem ----------

    public async Task<TenancyResponse> GetMineAsync(Guid userId, CancellationToken ct)
    {
        var id = await tenancies.GetActiveTenancyIdAsync(userId, ct)
            ?? throw new AppException(404, "NO_ACTIVE_TENANCY", "You are not a member of any room yet.");
        return await ResponseAsync(id, userId, ct);
    }

    public async Task<TenancyResponse> GetAsync(Guid userId, Guid tenancyId, CancellationToken ct)
    {
        var tenancy = await FindAsync(tenancyId, ct);
        if (tenancy.LandlordId != userId && !tenancy.TenancyMembers.Any(m => m.UserId == userId && m.Status != TenancyMemberStatus.Invited))
            throw NotFound();
        return ToResponse(tenancy, userId, await tenancies.GetRecentInvoicesAsync(tenancy.Id, RecentInvoiceCount, ct));
    }

    public async Task<List<LandlordTenancyGroup>> GetLandlordTenanciesAsync(Guid landlordId, Guid? propertyId, CancellationToken ct)
    {
        var list = await tenancies.GetLandlordActiveAsync(landlordId, propertyId, ct);
        var latest = await tenancies.GetLatestInvoicesAsync(list.Select(t => t.Id).ToList(), ct);
        return list.GroupBy(t => t.Room!.Property)
            .OrderBy(g => g.Key.Name)
            .Select(g => new LandlordTenancyGroup(g.Key.Id, g.Key.Name, g.OrderBy(t => t.Room!.Title).Select(t => new LandlordTenancyItem(
                t.Id, t.Room!.Id, t.Room.Title, t.StartDate, t.MonthlyRent, ActiveCount(t), t.Room.MaxOccupants,
                t.TenancyMembers.FirstOrDefault(m => m.IsRepresentative) is { } rep ? ToMember(rep, true) : null,
                latest.TryGetValue(t.Id, out var invoice) ? ToInvoice(invoice) : null)).ToList()))
            .ToList();
    }

    // ---------- Lời mời (FR-TEN-03) ----------

    public async Task<List<TenancyInvitationResponse>> GetInvitationsAsync(Guid userId, CancellationToken ct)
    {
        var user = await EnsureActiveAsync(userId, ct);
        var rows = await tenancies.GetInvitationsAsync(userId, user.Email, user.Phone, Now(), ct);
        return rows.Select(m => new TenancyInvitationResponse(m.Id, m.TenancyId, m.Tenancy.DisplayName, Room(m.Tenancy),
            m.InvitedBy is null ? null : ChatService.Person(m.InvitedBy), m.InviteExpiresAt!.Value)).ToList();
    }

    public async Task<TenancyResponse> InviteAsync(Guid actorId, Guid tenancyId, InviteTenancyMemberRequest request, CancellationToken ct)
    {
        var (email, phone) = TenancyValidator.ValidateInvite(request);
        var actor = await EnsureActiveAsync(actorId, ct);
        var tenancy = await FindManagedAsync(tenancyId, actorId, ct);
        var now = Now();
        var target = email is not null ? await users.GetByEmailAsync(email, ct) : await users.GetByPhoneAsync(phone!, ct);
        if (target is { IsVerified: false }) target = null;

        if (target is not null && tenancy.TenancyMembers.Any(m => m.UserId == target.Id && m.Status == TenancyMemberStatus.Active))
            throw new AppException(409, "ALREADY_MEMBER", "This person is already a member of the room.");
        if (tenancy.TenancyMembers.Any(m => IsPending(m, now) && ((email != null && m.InviteEmail == email) || (phone != null && m.InvitePhone == phone)
                || (target != null && m.UserId == target.Id))))
            throw new AppException(409, "INVITATION_EXISTS", "This person already has a pending invitation.");

        TenancyMember member;
        if (request.MemberId is { } memberId)
        {
            // Gộp tài khoản vào thành viên tạm: người được mời chấp nhận thì nhận luôn lịch sử của thành viên tạm (BR-51).
            member = tenancy.TenancyMembers.FirstOrDefault(m => m.Id == memberId && m.Status == TenancyMemberStatus.Active && m.UserId == null)
                ?? throw new AppException(404, "MEMBER_NOT_FOUND", "Temporary member not found.");
        }
        else
        {
            // Lời mời tính vào số chỗ để không mời quá số người ở tối đa.
            if (ActiveCount(tenancy) + tenancy.TenancyMembers.Count(m => IsPending(m, now) && m.Status == TenancyMemberStatus.Invited) >= MaxMembers(tenancy))
                throw TooManyMembers(MaxMembers(tenancy));
            member = NewMember(tenancy.Id, target?.FullName ?? email ?? phone!, null, null, now);
            tenancies.AddMember(member);
        }
        SetInvite(member, target, email, phone, actorId, now);
        tenancy.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(ct);

        if (target is not null) await NotifyInvitationAsync(target.Id, actor, tenancy, member, ct);
        return await ResponseAsync(tenancy.Id, actorId, ct);
    }

    public async Task<TenancyResponse> AcceptAsync(Guid userId, Guid memberId, CancellationToken ct)
    {
        var user = await EnsureActiveAsync(userId, ct);
        var invitation = (await tenancies.GetInvitationsAsync(userId, user.Email, user.Phone, Now(), ct)).FirstOrDefault(m => m.Id == memberId)
            ?? throw new AppException(404, "INVITATION_NOT_FOUND", "Invitation not found or expired.");
        var tenancy = await FindAsync(invitation.TenancyId, ct);
        var member = tenancy.TenancyMembers.First(m => m.Id == memberId);
        await JoinAsync(user, tenancy, member, ct);
        return await ResponseAsync(tenancy.Id, userId, ct);
    }

    public async Task DeclineAsync(Guid userId, Guid memberId, CancellationToken ct)
    {
        var user = await EnsureActiveAsync(userId, ct);
        var invitation = (await tenancies.GetInvitationsAsync(userId, user.Email, user.Phone, Now(), ct)).FirstOrDefault(m => m.Id == memberId)
            ?? throw new AppException(404, "INVITATION_NOT_FOUND", "Invitation not found or expired.");
        var tenancy = await FindAsync(invitation.TenancyId, ct);
        var member = tenancy.TenancyMembers.First(m => m.Id == memberId);
        if (member.Status == TenancyMemberStatus.Invited) tenancies.RemoveMember(member);
        else ClearInvite(member);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<TenancyResponse> JoinByCodeAsync(Guid userId, JoinTenancyRequest request, CancellationToken ct)
    {
        var code = TenancyValidator.ValidateCode(request.Code);
        var user = await EnsureActiveAsync(userId, ct);
        var tenancy = await tenancies.GetByInviteCodeAsync(code, ct);
        if (tenancy is null || tenancy.Status != TenancyStatus.Active || tenancy.InviteCodeExpiresAt <= Now())
            throw new AppException(404, "INVITE_CODE_INVALID", "This invite code is invalid or has expired.");

        // Đang có lời mời riêng thì dùng luôn dòng đó (giữ thành viên tạm nếu là lời mời gộp).
        var pending = tenancy.TenancyMembers.FirstOrDefault(m => IsPending(m, Now())
            && (m.UserId == userId || m.InviteEmail == user.Email || (user.Phone != null && m.InvitePhone == user.Phone)));
        var member = pending ?? NewMember(tenancy.Id, user.FullName, user.Phone, null, Now());
        if (pending is null) member.Status = TenancyMemberStatus.Invited;
        await JoinAsync(user, tenancy, member, ct, isNew: pending is null);
        return await ResponseAsync(tenancy.Id, userId, ct);
    }

    public async Task<TenancyResponse> AddTemporaryAsync(Guid actorId, Guid tenancyId, AddTemporaryMemberRequest request, CancellationToken ct)
    {
        var input = TenancyValidator.ValidateTemporary(request);
        await EnsureActiveAsync(actorId, ct);
        var tenancy = await FindManagedAsync(tenancyId, actorId, ct);
        if (ActiveCount(tenancy) >= MaxMembers(tenancy)) throw TooManyMembers(MaxMembers(tenancy));
        tenancies.AddMember(NewMember(tenancy.Id, input.FullName, input.Phone, JoinDate(tenancy), Now()));
        tenancy.UpdatedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);
        return await ResponseAsync(tenancy.Id, actorId, ct);
    }

    public async Task<TenancyResponse> RegenerateInviteCodeAsync(Guid actorId, Guid tenancyId, CancellationToken ct)
    {
        await EnsureActiveAsync(actorId, ct);
        var tenancy = await FindManagedAsync(tenancyId, actorId, ct);
        await SetNewCodeAsync(tenancy, Now(), ct);
        tenancy.UpdatedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);
        return await ResponseAsync(tenancy.Id, actorId, ct);
    }

    // ---------- Thành viên (FR-TEN-04) ----------

    public async Task<TenancyResponse> ChangeRepresentativeAsync(Guid actorId, Guid tenancyId, ChangeRepresentativeRequest request, CancellationToken ct)
    {
        await EnsureActiveAsync(actorId, ct);
        var tenancy = await FindManagedAsync(tenancyId, actorId, ct);
        var next = tenancy.TenancyMembers.FirstOrDefault(m => m.Id == request.MemberId)
            ?? throw new AppException(404, "MEMBER_NOT_FOUND", "Member not found.");
        if (next.Status != TenancyMemberStatus.Active || next.UserId is null)
            throw new AppException(409, "MEMBER_CANNOT_REPRESENT", "The representative must be a current member with an account.");

        foreach (var m in tenancy.TenancyMembers.Where(m => m.IsRepresentative)) m.IsRepresentative = false;
        // Hai lệnh UPDATE trong một lần lưu có thể chạy sai thứ tự với unique index một người đại diện: lưu bỏ cờ cũ trước.
        await unitOfWork.SaveChangesAsync(ct);
        next.IsRepresentative = true;
        tenancy.UpdatedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);
        return await ResponseAsync(tenancy.Id, actorId, ct);
    }

    /// <summary>
    /// Thành viên tự rời, hoặc người quản lý cho một thành viên rời. Lời mời đang chờ thì bị hủy.
    /// BR-67: còn số dư chia tiền thì chỉ rời được khi người đại diện xác nhận (AllowUnsettledBalance).
    /// </summary>
    public async Task<TenancyResponse> LeaveAsync(Guid actorId, Guid tenancyId, Guid memberId, LeaveTenancyRequest request, CancellationToken ct)
    {
        await EnsureActiveAsync(actorId, ct);
        var tenancy = await FindAsync(tenancyId, ct);
        var member = tenancy.TenancyMembers.FirstOrDefault(m => m.Id == memberId && m.Status != TenancyMemberStatus.Left) ?? throw NotFound();
        var self = member.UserId == actorId;
        if (!self) EnsureManager(tenancy, actorId);
        EnsureActiveTenancy(tenancy);

        if (member.Status == TenancyMemberStatus.Invited)
        {
            tenancies.RemoveMember(member);
            await unitOfWork.SaveChangesAsync(ct);
            return await ResponseAsync(tenancy.Id, actorId, ct);
        }

        var leftOn = request.LeftOn ?? Today();
        if (leftOn < member.JoinedAt || leftOn > Today())
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["leftOn"] = ["The leave date must be between the join date and today."] } };
        var balance = (await expenses.GetBalancesAsync(tenancy.Id, ct)).GetValueOrDefault(member.Id);
        var representative = tenancy.TenancyMembers.Any(m => m.UserId == actorId && m.IsRepresentative && m.Status == TenancyMemberStatus.Active);
        if (balance != 0 && !(request.AllowUnsettledBalance && representative))
            throw new AppException(409, "BALANCE_NOT_SETTLED", balance > 0
                ? $"This member is still owed {balance:N0} VND. Settle up first, or the representative can allow leaving anyway."
                : $"This member still owes {-balance:N0} VND. Settle up first, or the representative can allow leaving anyway.");
        if (member.IsRepresentative)
        {
            var others = tenancy.TenancyMembers.Any(m => m.Id != member.Id && m.Status == TenancyMemberStatus.Active && m.UserId != null);
            if (others) throw new AppException(409, "TRANSFER_REPRESENTATIVE_FIRST", "Choose a new representative before leaving.");
            // Phòng tự quản không còn ai quản lý: phải kết thúc lượt thuê thay vì rời.
            if (tenancy.RoomId is null) throw new AppException(409, "END_TENANCY_INSTEAD", "You are the last member: end the tenancy instead.");
        }

        member.Status = TenancyMemberStatus.Left;
        member.LeftAt = leftOn;
        member.IsRepresentative = false;
        ClearInvite(member);
        tenancy.UpdatedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);
        return await ResponseAsync(tenancy.Id, actorId, ct);
    }

    /// <summary>Chủ trọ kết thúc lượt thuê của phòng; phòng tự quản do người đại diện kết thúc. Dữ liệu vẫn giữ để xem (BR-50).</summary>
    public async Task<TenancyResponse> EndAsync(Guid actorId, Guid tenancyId, EndTenancyRequest request, CancellationToken ct)
    {
        await EnsureActiveAsync(actorId, ct);
        var tenancy = await FindManagedAsync(tenancyId, actorId, ct);
        if (tenancy.RoomId is not null && tenancy.LandlordId != actorId)
            throw new AppException(403, "FORBIDDEN", "Only the landlord can end this tenancy.");
        var end = request.EndDate ?? Today();
        if (end < tenancy.StartDate || end > Today())
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["endDate"] = ["The end date must be between the start date and today."] } };

        var now = Now();
        tenancy.Status = TenancyStatus.Ended;
        tenancy.EndDate = end;
        tenancy.InviteCode = null;
        tenancy.InviteCodeExpiresAt = null;
        tenancy.UpdatedAt = now;
        // Trigger trong database cho mọi thành viên rời phòng và xóa lời mời đang chờ; làm giống vậy trên bản đang theo dõi
        // để response trả đúng (không xóa lời mời ở đây vì trigger đã xóa, xóa lần nữa sẽ lỗi).
        foreach (var m in tenancy.TenancyMembers.Where(m => m.Status == TenancyMemberStatus.Active))
        {
            m.Status = TenancyMemberStatus.Left;
            m.LeftAt = end > m.JoinedAt ? end : m.JoinedAt;
            m.IsRepresentative = false;
        }
        // Kết thúc lượt thuê thì phòng tự chuyển Còn trống.
        if (tenancy.Room is { } room)
        {
            room.Status = RoomStatus.Available;
            room.UpdatedAt = now;
        }
        await unitOfWork.SaveChangesAsync(ct);
        return await ResponseAsync(tenancy.Id, actorId, ct);
    }

    // ---------- Hỗ trợ ----------

    private async Task JoinAsync(User user, Tenancy tenancy, TenancyMember member, CancellationToken ct, bool isNew = false)
    {
        EnsureActiveTenancy(tenancy);
        await EnsureNotInTenancyAsync(user.Id, ct);
        // Gộp vào thành viên tạm không tăng số người; lời mời mới thì phải còn chỗ.
        if (member.Status == TenancyMemberStatus.Invited && ActiveCount(tenancy) >= MaxMembers(tenancy)) throw TooManyMembers(MaxMembers(tenancy));

        if (member.Status == TenancyMemberStatus.Invited)
        {
            member.Status = TenancyMemberStatus.Active;
            member.JoinedAt = JoinDate(tenancy);
            member.DisplayName = user.FullName;
            member.Phone = user.Phone;
        }
        member.UserId = user.Id;
        ClearInvite(member);
        if (isNew) tenancies.AddMember(member);
        // Chưa ai làm đại diện (lượt thuê do chủ trọ tạo) thì người có tài khoản vào đầu tiên làm đại diện.
        if (!tenancy.TenancyMembers.Any(m => m.IsRepresentative && m.Id != member.Id)) member.IsRepresentative = true;
        tenancy.UpdatedAt = Now();
        // Hai lời mời được chấp nhận cùng lúc: unique index một người một lượt thuê, một người đại diện chặn (409).
        await unitOfWork.SaveChangesAsync(ct);
    }

    private Tenancy NewTenancy(Guid createdBy, string name, string? address, DateOnly start, long rent, long deposit, short billingDay,
        short dueDays, DateTime now) => new()
    {
        Id = Guid.CreateVersion7(), CreatedById = createdBy, DisplayName = name.Length > 150 ? name[..150] : name, AddressText = address,
        StartDate = start, MonthlyRent = rent, Deposit = deposit, BillingDay = billingDay, PaymentDueDays = dueDays,
        Status = TenancyStatus.Active, CreatedAt = now, UpdatedAt = now,
    };

    private static TenancyMember NewMember(Guid tenancyId, string name, string? phone, DateOnly? joinedAt, DateTime now) => new()
    {
        Id = Guid.CreateVersion7(), TenancyId = tenancyId, DisplayName = name, Phone = phone,
        Status = TenancyMemberStatus.Active, JoinedAt = joinedAt, CreatedAt = now,
    };

    /// <summary>Lời mời mới (Invited) hoặc lời mời gộp trên thành viên tạm (Active, chưa có tài khoản).</summary>
    private static void SetInvite(TenancyMember member, User? target, string? email, string? phone, Guid invitedBy, DateTime now)
    {
        if (member.JoinedAt is null) member.Status = TenancyMemberStatus.Invited;
        member.UserId = member.Status == TenancyMemberStatus.Invited ? target?.Id : null;
        member.InviteEmail = email ?? target?.Email;
        member.InvitePhone = phone;
        member.InvitedById = invitedBy;
        member.InviteExpiresAt = now + InviteLifetime;
    }

    private static void ClearInvite(TenancyMember member)
    {
        member.InviteEmail = null;
        member.InvitePhone = null;
        member.InviteExpiresAt = null;
    }

    private void AddHousehold(Tenancy tenancy, DateTime now) => chat.AddConversation(new Conversation
    {
        Id = Guid.CreateVersion7(), Type = ConversationType.Household, TenancyId = tenancy.Id, CreatedAt = now, UpdatedAt = now,
    });

    private Task NotifyInvitationAsync(Guid userId, User inviter, Tenancy tenancy, TenancyMember member, CancellationToken ct) =>
        notifications.NotifyAsync(userId, NotificationType.TenancyInvitation,
            new Dictionary<string, string> { ["name"] = inviter.FullName, ["room"] = tenancy.DisplayName },
            new Dictionary<string, string> { ["tenancyId"] = tenancy.Id.ToString(), ["memberId"] = member.Id.ToString() }, ct);

    /// <summary>BR-51: mã mời 6 ký tự (bỏ chữ dễ nhầm như O/0, I/1), hiệu lực 48 giờ; mã mới thay mã cũ.</summary>
    private async Task SetNewCodeAsync(Tenancy tenancy, DateTime now, CancellationToken ct)
    {
        string code;
        do
        {
            code = string.Create(6, 0, (span, _) =>
            {
                for (var i = 0; i < span.Length; i++) span[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
            });
        }
        while (await tenancies.InviteCodeExistsAsync(code, ct));
        tenancy.InviteCode = code;
        tenancy.InviteCodeExpiresAt = now + InviteLifetime;
    }

    private static bool IsPending(TenancyMember m, DateTime now) => m.InviteExpiresAt > now && m.Status != TenancyMemberStatus.Left;

    private static int ActiveCount(Tenancy t) => t.TenancyMembers.Count(m => m.Status == TenancyMemberStatus.Active);

    private static int MaxMembers(Tenancy t) => t.Room?.MaxOccupants ?? SelfManagedMaxMembers;

    private static bool IsManager(Tenancy t, Guid userId) =>
        t.LandlordId == userId || t.TenancyMembers.Any(m => m.UserId == userId && m.IsRepresentative && m.Status == TenancyMemberStatus.Active);

    private static void EnsureManager(Tenancy t, Guid userId)
    {
        if (!IsManager(t, userId)) throw new AppException(403, "NOT_TENANCY_MANAGER", "Only the landlord or the representative can do this.");
    }

    private static void EnsureActiveTenancy(Tenancy t)
    {
        // BR-50: lượt thuê đã kết thúc chỉ còn xem.
        if (t.Status != TenancyStatus.Active) throw new AppException(409, "TENANCY_ENDED", "This tenancy has ended.");
    }

    private async Task<Tenancy> FindManagedAsync(Guid tenancyId, Guid userId, CancellationToken ct)
    {
        var tenancy = await FindAsync(tenancyId, ct);
        if (tenancy.LandlordId != userId && !tenancy.TenancyMembers.Any(m => m.UserId == userId && m.Status != TenancyMemberStatus.Invited))
            throw NotFound();
        EnsureManager(tenancy, userId);
        EnsureActiveTenancy(tenancy);
        return tenancy;
    }

    private async Task<Tenancy> FindAsync(Guid tenancyId, CancellationToken ct) => await tenancies.GetAsync(tenancyId, ct) ?? throw NotFound();

    private async Task EnsureNotInTenancyAsync(Guid userId, CancellationToken ct)
    {
        // BR-51: một người chỉ đang ở tối đa một lượt thuê.
        if (await tenancies.IsActiveMemberAsync(userId, ct))
            throw new AppException(409, "ALREADY_IN_TENANCY", "You are already a member of another room. Leave it first.");
    }

    private async Task<User> EnsureActiveAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(userId, ct) ?? throw new AppException(401, "UNAUTHORIZED", "Please sign in again.");
        if (user.Status == UserStatus.Locked)
            throw new AppException(403, "ACCOUNT_LOCKED", $"Your account has been locked. Reason: {user.LockReason}");
        return user;
    }

    private async Task<TenancyResponse> ResponseAsync(Guid tenancyId, Guid userId, CancellationToken ct) =>
        ToResponse(await FindAsync(tenancyId, ct), userId, await tenancies.GetRecentInvoicesAsync(tenancyId, RecentInvoiceCount, ct));

    private TenancyResponse ToResponse(Tenancy t, Guid userId, List<Invoice> invoices)
    {
        var manager = IsManager(t, userId) && t.Status == TenancyStatus.Active;
        var now = Now();
        // Lời mời đã hết hạn không còn hiện; thành viên đã rời xếp sau cùng.
        var members = t.TenancyMembers
            .Where(m => m.Status != TenancyMemberStatus.Invited || (t.Status == TenancyStatus.Active && m.InviteExpiresAt > now))
            .OrderBy(m => m.Status == TenancyMemberStatus.Left).ThenByDescending(m => m.IsRepresentative).ThenBy(m => m.CreatedAt)
            .Select(m => ToMember(m, manager)).ToList();
        return new TenancyResponse(
            t.Id, t.DisplayName, t.AddressText, Room(t),
            t.Landlord is null ? null : new LandlordSummary(t.Landlord.Id, t.Landlord.FullName, t.Landlord.Phone, t.Landlord.Email),
            t.StartDate, t.EndDate, t.MonthlyRent, t.Deposit, t.BillingDay, t.PaymentDueDays, t.Status, MaxMembers(t), ActiveCount(t),
            members, t.TenancyMembers.FirstOrDefault(m => m.UserId == userId && m.Status != TenancyMemberStatus.Invited)?.Id, manager,
            manager && t.InviteCodeExpiresAt > now ? t.InviteCode : null, manager && t.InviteCodeExpiresAt > now ? t.InviteCodeExpiresAt : null,
            t.Conversation?.Id,
            // Hóa đơn nháp chỉ người lập thấy: chủ trọ với phòng, người đại diện với phòng tự quản (BR-59).
            invoices.Where(i => i.Status != InvoiceStatus.Draft || (t.RoomId is null ? manager : t.LandlordId == userId)).Select(ToInvoice).ToList(),
            t.CreatedAt);
    }

    private static TenancyMemberResponse ToMember(TenancyMember m, bool manager) => new(
        m.Id, m.UserId, m.User?.DeletedAt is null ? m.DisplayName : UserService.DeletedUserName, m.User?.AvatarUrl, m.Phone,
        m.IsRepresentative, m.Status, manager ? m.InviteEmail : null, manager ? m.InvitePhone : null,
        m.InviteExpiresAt, m.JoinedAt, m.LeftAt);

    private static TenancyRoomSummary? Room(Tenancy t) => t.Room is not { } r ? null : new(
        r.Id, r.Title, r.PropertyId, r.Property.Name,
        string.Join(", ", new[] { r.Property.AddressLine, r.Property.Ward?.Name, r.Property.Ward?.ProvinceName }.Where(s => !string.IsNullOrEmpty(s))),
        r.MaxOccupants);

    private static InvoiceSummary ToInvoice(Invoice i) => new(i.Id, i.Period.ToString("yyyy-MM"), i.Status, i.TotalAmount, i.PaidAmount, i.DueDate);

    private static AppException NotFound() => new(404, "TENANCY_NOT_FOUND", "Tenancy not found.");

    private static AppException TooManyMembers(int max) =>
        new(409, "ROOM_FULL", $"This room allows at most {max} people.");

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>Vào sau ngày bắt đầu thì tính từ hôm nay; lượt thuê chưa bắt đầu thì từ ngày bắt đầu.</summary>
    private DateOnly JoinDate(Tenancy t) => Today() < t.StartDate ? t.StartDate : Today();

    /// <summary>Ngày hôm nay theo giờ Việt Nam.</summary>
    private DateOnly Today() => DateOnly.FromDateTime(Now().AddHours(7));
}
