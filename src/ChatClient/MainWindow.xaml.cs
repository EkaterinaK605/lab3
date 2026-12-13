using System.IO;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Input;
using ChatProtocol;

namespace ChatClient;

public partial class MainWindow : Window
{
    private TcpClient? _client;
    private CancellationTokenSource? _connectionCancellation;
    private string _userName = "";

    public MainWindow()
    {
        InitializeComponent();
    }

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        _userName = NameBox.Text.Trim();
        if (_userName.Length == 0 || !int.TryParse(PortBox.Text, out int port))
        {
            System.Windows.MessageBox.Show("Введите имя пользователя и корректный порт.", "Подключение");
            return;
        }

        try
        {
            _client = new TcpClient();
            await _client.ConnectAsync(AddressBox.Text.Trim(), port);
            _connectionCancellation = new CancellationTokenSource();
            await Protocol.SendAsync(_client.GetStream(), new ChatMessage { Type = "Join", From = _userName });
            Title = $"Сетевой чат — {_userName}";
            SetConnected(true);
            AddSystemMessage($"Подключение к {AddressBox.Text}:{port} установлено.");
            _ = Task.Run(() => ReceiveLoopAsync(_connectionCancellation.Token));
        }
        catch (Exception ex) when (ex is SocketException or IOException or InvalidOperationException)
        {
            AddSystemMessage("Ошибка подключения: " + ex.Message);
            Disconnect();
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested && _client is not null)
            {
                ChatMessage? message = await Protocol.ReceiveAsync(_client.GetStream(), cancellationToken);
                if (message is null)
                    break;
                await Dispatcher.InvokeAsync(() => ProcessMessage(message));
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidDataException)
        {
            if (!cancellationToken.IsCancellationRequested)
                await Dispatcher.InvokeAsync(() => AddSystemMessage("Соединение прервано: " + ex.Message));
        }
        finally
        {
            await Dispatcher.InvokeAsync(() =>
            {
                if (_client is not null)
                {
                    AddSystemMessage("Отключено от сервера.");
                    Disconnect();
                }
            });
        }
    }

    private void ProcessMessage(ChatMessage message)
    {
        switch (message.Type)
        {
            case "Users":
                string[] selected = RecipientsList.SelectedItems.Cast<string>().ToArray();
                RecipientsList.Items.Clear();
                foreach (string user in message.Users.Where(name => !name.Equals(_userName, StringComparison.OrdinalIgnoreCase)))
                {
                    RecipientsList.Items.Add(user);
                    if (selected.Contains(user, StringComparer.OrdinalIgnoreCase))
                        RecipientsList.SelectedItems.Add(user);
                }
                StatusText.Text = $"Подключено как {_userName}. Других участников: {RecipientsList.Items.Count}";
                break;
            case "Message":
                MessagesList.Items.Add($"{message.From}: {message.Text}");
                break;
            case "Error":
                AddSystemMessage(message.Text);
                break;
        }
    }

    private async void SendButton_Click(object sender, RoutedEventArgs e)
    {
        await SendCurrentMessageAsync();
    }

    private async void MessageBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            await SendCurrentMessageAsync();
            e.Handled = true;
        }
    }

    private async Task SendCurrentMessageAsync()
    {
        string text = MessageBox.Text.Trim();
        string[] recipients = RecipientsList.SelectedItems.Cast<string>().ToArray();
        if (_client is null || text.Length == 0 || recipients.Length == 0)
        {
            System.Windows.MessageBox.Show("Введите сообщение и выберите одного или нескольких получателей.", "Отправка");
            return;
        }
        try
        {
            await Protocol.SendAsync(_client.GetStream(), new ChatMessage
            {
                Type = "Message",
                From = _userName,
                Recipients = recipients,
                Text = text
            });
            MessagesList.Items.Add($"Я → {string.Join(", ", recipients)}: {text}");
            MessageBox.Clear();
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            AddSystemMessage("Ошибка отправки: " + ex.Message);
        }
    }

    private void DisconnectButton_Click(object sender, RoutedEventArgs e)
    {
        Disconnect();
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        Disconnect();
    }

    private void Disconnect()
    {
        _connectionCancellation?.Cancel();
        _connectionCancellation?.Dispose();
        _connectionCancellation = null;
        _client?.Close();
        _client = null;
        RecipientsList.Items.Clear();
        SetConnected(false);
        StatusText.Text = "Не подключено";
    }

    private void SetConnected(bool connected)
    {
        ConnectButton.IsEnabled = !connected;
        DisconnectButton.IsEnabled = connected;
        SendButton.IsEnabled = connected;
        AddressBox.IsEnabled = !connected;
        PortBox.IsEnabled = !connected;
        NameBox.IsEnabled = !connected;
    }

    private void AddSystemMessage(string text)
    {
        MessagesList.Items.Add($"[Система] {text}");
        StatusText.Text = text;
    }
}
