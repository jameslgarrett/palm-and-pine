using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MealPlanner.UnitTests;

/// <summary>Writes down everything it is asked, and answers what the test wants.</summary>
public sealed class PretendBackblaze : IAsyncDisposable
{
    public sealed record Request(string Method, string Path, Dictionary<string, string> Headers, string Body);

    private readonly HttpListener _http;
    private readonly Task _answering;
    private volatile bool _over;
    public string Address { get; }
    public ConcurrentQueue<Request> Requests { get; } = new();

    /// <summary>The answer to a GET, PUT or DELETE.</summary>
    public Func<string, (HttpStatusCode Status, string Text)> Answer { get; set; }

    public PretendBackblaze(HttpStatusCode status = HttpStatusCode.OK, string text = "")
    {
        Answer = _ => (status, text);
        (_http, Address) = Start();
        _answering = Task.Run(async () =>
        {
            while (!_over)
            {
                HttpListenerContext context;
                try { context = await _http.GetContextAsync(); } catch (Exception) when (_over) { return; }
                using var body = new StreamReader(context.Request.InputStream);
                var headers = context.Request.Headers;
                Requests.Enqueue(new(context.Request.HttpMethod, context.Request.Url!.AbsolutePath,
                    headers.AllKeys.ToDictionary(k => k!, k => headers[k]!, StringComparer.OrdinalIgnoreCase), await body.ReadToEndAsync()));
                var answer = Answer(context.Request.HttpMethod);
                context.Response.StatusCode = (int)answer.Status;
                context.Response.ContentType = "application/xml";
                // The test can have read the answer, and stopped this, before the listener has tidied up after itself.
                try { context.Response.Close(Encoding.UTF8.GetBytes(answer.Text), willBlock: true); } catch (Exception) when (_over) { return; }
            }
        });
    }

    /// <summary>Tests run at the same time, so another one can take a free port just before this one does.</summary>
    private static (HttpListener, string) Start()
    {
        for (var tries = 1; ; tries++)
        {
            int port;
            using (var free = new TcpListener(IPAddress.Loopback, 0)) { free.Start(); port = ((IPEndPoint)free.LocalEndpoint).Port; }
            var http = new HttpListener { Prefixes = { $"http://localhost:{port}/" } };
            try { http.Start(); return (http, $"http://localhost:{port}"); }
            catch (HttpListenerException) when (tries < 5) { http.Close(); }
        }
    }

    /// <summary>Without a Stop before it: a Close after a Stop opens the port once more, and by then another test can have it.</summary>
    public async ValueTask DisposeAsync() { _over = true; _http.Close(); await _answering; }
}
