using System.Threading.Channels;
using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using RoomMate.Application.ServiceInterfaces;

namespace RoomMate.Infrastructure.ExternalServices;

/// <summary>
/// Hàng đợi gửi đẩy trong bộ nhớ (PushDispatchJob đọc). Không chờ Firebase trong request.
/// shortcut: API khởi động lại thì tin đẩy chưa gửi bị mất (thông báo trong app vẫn còn); đổi sang hàng đợi bền nếu chạy nhiều instance.
/// </summary>
public sealed class InMemoryPushQueue : IPushQueue
{
    private readonly Channel<PushMessage> channel = Channel.CreateBounded<PushMessage>(
        new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropOldest });

    public ChannelReader<PushMessage> Reader => channel.Reader;

    public void Enqueue(PushMessage message) => channel.Writer.TryWrite(message);
}

/// <summary>Firebase Cloud Messaging (gói Spark miễn phí). Firebase được khởi tạo ở DependencyInjection khi có khóa service account.</summary>
public sealed class FirebasePushSender : IPushSender
{
    public bool IsConfigured => FirebaseApp.DefaultInstance is not null;

    public async Task<List<string>> SendAsync(IReadOnlyList<string> tokens, PushMessage message, CancellationToken ct)
    {
        var invalid = new List<string>();
        // FCM nhận tối đa 500 token mỗi lần gửi.
        foreach (var batch in tokens.Chunk(500))
        {
            var response = await FirebaseMessaging.DefaultInstance.SendEachForMulticastAsync(new MulticastMessage
            {
                Tokens = batch,
                Notification = new Notification { Title = message.Title, Body = message.Body },
                Data = message.Data,
                Android = new AndroidConfig { Priority = Priority.High },
            }, ct);

            for (var i = 0; i < response.Responses.Count; i++)
                if (response.Responses[i].Exception?.MessagingErrorCode is MessagingErrorCode.Unregistered or MessagingErrorCode.InvalidArgument)
                    invalid.Add(batch[i]);
        }

        return invalid;
    }
}
