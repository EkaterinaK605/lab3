using System.IO;
using System.Text;
using System.Text.Json;

namespace ChatProtocol;

public sealed class ChatMessage
{
    public string Type { get; set; } = "";
    public string From { get; set; } = "";
    public string[] Recipients { get; set; } = [];
    public string[] Users { get; set; } = [];
    public string Text { get; set; } = "";
}

public static class Protocol
{
    private const int MaximumMessageSize = 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task SendAsync(Stream stream, ChatMessage message, CancellationToken cancellationToken = default)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);
        if (payload.Length > MaximumMessageSize)
            throw new InvalidDataException("Сообщение превышает допустимый размер.");
        byte[] header = BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(payload.Length));
        await stream.WriteAsync(header, cancellationToken);
        await stream.WriteAsync(payload, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    public static async Task<ChatMessage?> ReceiveAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        byte[] header = new byte[4];
        if (!await TryReadExactlyAsync(stream, header, cancellationToken))
            return null;
        int length = System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(header));
        if (length <= 0 || length > MaximumMessageSize)
            throw new InvalidDataException("Некорректный размер сообщения.");
        byte[] payload = new byte[length];
        await stream.ReadExactlyAsync(payload, cancellationToken);
        return JsonSerializer.Deserialize<ChatMessage>(payload, JsonOptions)
            ?? throw new InvalidDataException("Пустое сообщение протокола.");
    }

    private static async Task<bool> TryReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        try
        {
            await stream.ReadExactlyAsync(buffer, cancellationToken);
            return true;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
    }
}
