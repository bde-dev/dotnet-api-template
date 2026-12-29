namespace BdeDev.Testing.Discord;

internal sealed class LoopbackTransport(Uri address) : DelegatingHandler(new SocketsHttpHandler())
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.RequestUri = new Uri(address, request.RequestUri?.PathAndQuery);
        return base.SendAsync(request, cancellationToken);
    }
}
