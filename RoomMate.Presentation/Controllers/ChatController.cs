using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Enums;

namespace RoomMate.Presentation.Controllers;

/// <summary>
/// Chat (FR-CHAT-01 đến FR-CHAT-04). Tin mới và "đã xem" tới client qua SignalR /hubs/realtime (sự kiện "message", "read");
/// gửi tin và đánh dấu đã xem đi qua các endpoint dưới đây.
/// </summary>
[ApiController]
[Authorize]
public sealed class ChatController(IChatService chat) : ControllerBase
{
    /// <summary>Người thuê mở chat với chủ trọ từ trang chi tiết phòng; đã có thì trả hội thoại cũ (200), mới thì 201.</summary>
    [HttpPost("api/rooms/{roomId:guid}/conversations")]
    [Authorize(Roles = UserRole.Tenant)]
    [ProducesResponseType<ConversationResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ConversationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Start(Guid roomId, CancellationToken ct)
    {
        var (conversation, created) = await chat.StartRoomInquiryAsync(UserId(), roomId, ct);
        return created ? StatusCode(StatusCodes.Status201Created, conversation) : Ok(conversation);
    }

    /// <summary>Danh sách hội thoại, tin nhắn mới nhất trước, kèm số tin chưa đọc.</summary>
    [HttpGet("api/conversations")]
    [ProducesResponseType<List<ConversationResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await chat.GetConversationsAsync(UserId(), ct));

    [HttpGet("api/conversations/{id:guid}")]
    [ProducesResponseType<ConversationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await chat.GetConversationAsync(UserId(), id, ct));

    /// <summary>Tin nhắn mới nhất trước; tải tin cũ hơn bằng before = nextBefore.</summary>
    [HttpGet("api/conversations/{id:guid}/messages")]
    [ProducesResponseType<MessagePageResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Messages(Guid id, [FromQuery] long? before, [FromQuery] int limit = 50, CancellationToken ct = default) =>
        Ok(await chat.GetMessagesAsync(UserId(), id, before, limit, ct));

    /// <summary>Gửi tin: { content?, imageUrls? (tối đa 5 ảnh) }.</summary>
    [HttpPost("api/conversations/{id:guid}/messages")]
    [ProducesResponseType<ChatMessageResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Send(Guid id, SendMessageRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await chat.SendAsync(UserId(), id, request, ct));

    /// <summary>Đã xem tới tin: { lastMessageId }.</summary>
    [HttpPost("api/conversations/{id:guid}/read")]
    [ProducesResponseType<ConversationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Read(Guid id, MarkConversationReadRequest request, CancellationToken ct) =>
        Ok(await chat.MarkReadAsync(UserId(), id, request, ct));

    [HttpPost("api/users/{userId:guid}/block")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Block(Guid userId, CancellationToken ct)
    {
        await chat.BlockAsync(UserId(), userId, ct);
        return NoContent();
    }

    [HttpDelete("api/users/{userId:guid}/block")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Unblock(Guid userId, CancellationToken ct)
    {
        await chat.UnblockAsync(UserId(), userId, ct);
        return NoContent();
    }

    [HttpGet("api/users/me/blocks")]
    [ProducesResponseType<List<BlockedUserResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Blocks(CancellationToken ct) => Ok(await chat.GetBlocksAsync(UserId(), ct));

    /// <summary>Báo cáo hội thoại, tin nhắn hoặc người dùng: { targetType, targetId, reason, description? }.</summary>
    [HttpPost("api/reports")]
    [ProducesResponseType<ReportResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Report(CreateReportRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await chat.ReportAsync(UserId(), request, ct));

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);
}
