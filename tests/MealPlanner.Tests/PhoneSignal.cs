using System.Net;
using System.Net.Sockets;

namespace MealPlanner.Tests;

/// <summary>
/// What is between a phone and the web app: an address on this computer that passes everything on, until the signal is lost.
/// Chrome's own offline switch is not enough, because it leaves connections that are open alone and tells the page about it.
/// </summary>
internal sealed class PhoneSignal : IAsyncDisposable
{
    public enum Reception { Good, Weak, None }

    private readonly TcpListener _phone = new(IPAddress.Loopback, 0);
    private readonly Uri _app;
    private readonly Lock _lock = new();
    private readonly CancellationTokenSource _over = new();
    private readonly Task _listening;
    private CancellationTokenSource _connections = new();
    private Reception _now = Reception.Good;

    public PhoneSignal(string webUrl)
    {
        _app = new(webUrl);
        _phone.Start();
        _listening = ListenAsync();
    }

    /// <summary>What to open on the phone. As with an https address, browsers let an app keep a copy of itself here.</summary>
    public string Url => $"http://localhost:{((IPEndPoint)_phone.LocalEndpoint).Port}";

    /// <summary>With a weak signal, everything that is asked for goes out and nothing ever comes back.</summary>
    public void Becomes(Reception reception)
    {
        lock (_lock)
        {
            _now = reception;
            var before = _connections;
            _connections = new();
            before.Cancel();
        }
    }

    private async Task ListenAsync()
    {
        while (!_over.IsCancellationRequested)
        {
            var phone = await _phone.AcceptTcpClientAsync(_over.Token);
            lock (_lock) _ = ConnectAsync(phone, _now, _connections.Token);
        }
    }

    private async Task ConnectAsync(TcpClient phone, Reception reception, CancellationToken lost)
    {
        using var _ = phone;
        try
        {
            if (reception == Reception.None) return;
            if (reception == Reception.Weak) { await Task.Delay(Timeout.Infinite, lost); return; }
            using var app = new TcpClient();
            await app.ConnectAsync(_app.Host, _app.Port, lost);
            await Task.WhenAny(phone.GetStream().CopyToAsync(app.GetStream(), lost), app.GetStream().CopyToAsync(phone.GetStream(), lost));
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException) { }   // that is what losing it means
    }

    public async ValueTask DisposeAsync()
    {
        Becomes(Reception.None);
        await _over.CancelAsync();
        await _listening.ContinueWith(_ => { }, TaskScheduler.Default);
        _phone.Stop();
    }
}
