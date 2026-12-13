using System.Collections.Concurrent;
using System.Net;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using ChatProtocol;

namespace ChatServer;

internal sealed class ClientSession(TcpClient client)
{
    public TcpClient Client { get; } = client;
    public NetworkStream Stream { get; } = client.GetStream();
    public SemaphoreSlim WriteLock { get; } = new(1, 1);

    public async Task SendAsync(ChatMessage message)
    {
        await WriteLock.WaitAsync();
        try
        {
            await Protocol.SendAsync(Stream, message);
        }
        finally
        {
            WriteLock.Release();
        }
    }
}

internal static class Program
{
    private static readonly ConcurrentDictionary<string, ClientSession> Clients = new(StringComparer.OrdinalIgnoreCase);

    public static async Task Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        int port = args.Length > 0 && int.TryParse(args[0], out int value) ? value : 8888;
        using CancellationTokenSource shutdown = new();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            shutdown.Cancel();
        };

        TcpListener listener = new(IPAddress.Any, port);
        listener.Start();
        Console.WriteLine($"TCP-сервер чата запущен на порту {port}. Ctrl+C — остановка.");
        try
        {
            while (!shutdown.IsCancellationRequested)
            {
                TcpClient client = await listener.AcceptTcpClientAsync(shutdown.Token);
                _ = Task.Run(() => ProcessClientAsync(client));
            }
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("Остановка сервера.");
        }
        finally
        {
            listener.Stop();
            foreach (ClientSession session in Clients.Values)
                session.Client.Close();
        }
    }

    private static async Task ProcessClientAsync(TcpClient tcpClient)
    {
        string userName = "";
        try
        {
            ClientSession session = new(tcpClient);
            ChatMessage? join = await Protocol.ReceiveAsync(session.Stream);
            userName = join?.From.Trim() ?? "";
            if (join?.Type != "Join" || userName.Length == 0)
                throw new InvalidDataException("Первым должно быть сообщение Join с именем.");
            if (!Clients.TryAdd(userName, session))
            {
                await session.SendAsync(new ChatMessage { Type = "Error", Text = "Это имя уже занято." });
                return;
            }

            Console.WriteLine($"Подключился {userName}. Клиентов: {Clients.Count}");
            await BroadcastUsersAsync();
            while (true)
            {
                ChatMessage? message = await Protocol.ReceiveAsync(session.Stream);
                if (message is null)
                    break;
                if (message.Type == "Message")
                    await RouteMessageAsync(userName, message, session);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException or JsonException)
        {
            Console.WriteLine($"Соединение завершено: {ex.Message}");
        }
        finally
        {
            if (userName.Length > 0 && Clients.TryRemove(userName, out _))
            {
                Console.WriteLine($"Отключился {userName}. Клиентов: {Clients.Count}");
                await BroadcastUsersAsync();
            }
            tcpClient.Close();
        }
    }

    private static async Task RouteMessageAsync(string sender, ChatMessage message, ClientSession senderSession)
    {
        string text = message.Text.Trim();
        if (text.Length == 0)
            return;
        string[] recipients = message.Recipients.Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        List<string> missing = new();
        foreach (string recipient in recipients)
        {
            if (!Clients.TryGetValue(recipient, out ClientSession? target))
            {
                missing.Add(recipient);
                continue;
            }
            await target.SendAsync(new ChatMessage
            {
                Type = "Message",
                From = sender,
                Recipients = recipients,
                Text = text
            });
        }
        Console.WriteLine($"{sender} → {string.Join(", ", recipients)}: {text}");
        if (missing.Count > 0)
        {
            await senderSession.SendAsync(new ChatMessage
            {
                Type = "Error",
                Text = "Получатели не найдены: " + string.Join(", ", missing)
            });
        }
    }

    private static async Task BroadcastUsersAsync()
    {
        ChatMessage update = new() { Type = "Users", Users = Clients.Keys.Order().ToArray() };
        foreach (ClientSession client in Clients.Values)
        {
            try
            {
                await client.SendAsync(update);
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                Console.WriteLine($"Не удалось отправить список пользователей: {ex.Message}");
            }
        }
    }
}
