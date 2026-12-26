using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MealPlanner.UnitTests;

/// <summary>Writes down everything it is asked, and answers what the test wants.</summary>
public sealed class PretendBackblaze : IAsyncDisposable
{
    public sealed record Request(string Method, string Path, Dictionary<string, string> Headers, string Body);

    private readonly HttpListener _http = new();
    private readonly Task _answering;
    public string Address { get; }
    public ConcurrentQueue<Request> Requests { get; } = new();

    /// <summary>The answer to a GET, PUT or DELETE.</summary>
    public Func<string, (HttpStatusCode Status, string Text)> Answer { get; set; }

    public PretendBackblaze(HttpStatusCode status = HttpStatusCode.OK, string text = "")
    {
        Answer = _ => (status, text);
        using (var free = new TcpListener(IPAddress.Loopback, 0)) { free.Start(); Address = $"http://localhost:{((IPEndPoint)free.LocalEndpoint).Port}"; }
        _http.Prefixes.Add($"{Address}/");
        _http.Start();
        _answering = Task.Run(async () =>
        {
            while (_http.IsListening)
            {
                HttpListenerContext context;
                try { context = await _http.GetContextAsync(); } catch (Exception) when (!_http.IsListening) { return; }
                using var body = new StreamReader(context.Request.InputStream);
                var headers = context.Request.Headers;
                Requests.Enqueue(new(context.Request.HttpMethod, context.Request.Url!.AbsolutePath,
                    headers.AllKeys.ToDictionary(k => k!, k => headers[k]!, StringComparer.OrdinalIgnoreCase), await body.ReadToEndAsync()));
                var answer = Answer(context.Request.HttpMethod);
                context.Response.StatusCode = (int)answer.Status;
                context.Response.ContentType = "application/xml";
                context.Response.Close(Encoding.UTF8.GetBytes(answer.Text), willBlock: false);
            }
        });
    }

    public async ValueTask DisposeAsync() { _http.Stop(); await _answering; _http.Close(); }
}
