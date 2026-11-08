using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Yarp.ReverseProxy.Forwarder;

namespace EnviroWatch.Gateway.Tests.Infrastructure;

public sealed record RecordedRequest(string Method, string PathAndQuery, string Authority, IReadOnlyDictionary<string, string[]> Headers)
{
    public bool Has(string header) => Headers.ContainsKey(header);

    public string? Header(string header) => Headers.TryGetValue(header, out var v) ? string.Join(",", v) : null;
}

/// <summary>
/// Đích GIẢ thay cho identity-api / environmental-api: YARP gửi qua <see cref="IForwarderHttpClientFactory"/> thay thế, không mở cổng nào,
/// không chạm mạng. Ghi lại request ĐI RA (đường nội bộ, query, header) để test khẳng định header đã bị xóa / đặt lại.
/// </summary>
public sealed class StubDestination : HttpMessageHandler
{
    private readonly ConcurrentQueue<RecordedRequest> _requests = new();

    public IReadOnlyList<RecordedRequest> Requests => _requests.ToArray();

    public RecordedRequest Last => Requests[^1];

    /// <summary>Mặc định: 200 JSON, kèm header nội bộ mà Gateway phải xóa khỏi phản hồi.</summary>
    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Respond { get; set; } = (_, _) => Task.FromResult(DefaultResponse());

    public static HttpResponseMessage DefaultResponse()
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"ok":true}""", Encoding.UTF8, "application/json") };
        response.Headers.TryAddWithoutValidation("Server", "Kestrel");
        response.Headers.TryAddWithoutValidation("X-Powered-By", "ASP.NET");
        response.Headers.TryAddWithoutValidation("X-Internal-Trace", "node-7");
        return response;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in request.Headers)
        {
            headers[name] = values.ToArray();
        }

        if (request.Content is not null)
        {
            foreach (var (name, values) in request.Content.Headers)
            {
                headers[name] = values.ToArray();
            }
        }

        _requests.Enqueue(new RecordedRequest(request.Method.Method, request.RequestUri!.PathAndQuery, request.RequestUri.Authority, headers));
        return Respond(request, cancellationToken);
    }

    public sealed class Factory(StubDestination stub) : IForwarderHttpClientFactory
    {
        public HttpMessageInvoker CreateClient(ForwarderHttpClientContext context) => new(stub, disposeHandler: false);
    }
}
