using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using BdeDev.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BdeDev.Api.Tests.Infrastructure;

public sealed class FloorHost : IAsyncDisposable
{
    public const string PublicName = "api.example.test";
    public const int RaisedBodyLimit = 4096;

    private readonly WebApplication _app;
    private readonly ProcessEnvironmentScope _environment;
    private readonly string _contentRoot;
    private readonly X509Certificate2 _certificate;
    private readonly Received _received;

    private FloorHost(WebApplication app, ProcessEnvironmentScope environment, string contentRoot, X509Certificate2 certificate, Received received)
    {
        _app = app;
        _environment = environment;
        _contentRoot = contentRoot;
        _certificate = certificate;
        _received = received;
    }

    public TestJwtIssuer Issuer { get; private init; } = new();

    public int NotesHandled => _received.Notes;

    public IReadOnlyList<string> ReadinessWarnings => [.. _received.Log.Warnings.Where(warning => warning.Contains("readiness check", StringComparison.Ordinal))];

    public IReadOnlyList<string> ProxyWarnings => [.. _received.Log.Warnings.Where(warning => warning.Contains(Floor.TrustedProxies, StringComparison.Ordinal))];

    public static Task<FloorHost> StartAsync(params string[] environment) =>
        StartAsync(Environments.Production, Tokens.None, environment);

    public static Task<FloorHost> StartAsync(string environmentName, Tokens tokens, params string[] environment) =>
        StartAsync(environmentName, tokens, service: null, environment);

    public static Task<FloorHost> StartAsync(Service service, params string[] environment) =>
        StartAsync(Environments.Production, Tokens.None, service, environment);

    public static async Task<FloorHost> StartAsync(string environmentName, Tokens tokens, Service? service, params string[] environment)
    {
        var contentRoot = Directory.CreateTempSubdirectory("bdedev-api-").FullName;
        var scope = new ProcessEnvironmentScope(environment);
        var certificate = SelfSigned.For(PublicName);
        var received = new Received();
        var issuer = new TestJwtIssuer();
        var started = false;
        try
        {
            var app = Build(environmentName, contentRoot, certificate, tokens, issuer, received, service);
            await app.StartAsync(TestContext.Current.CancellationToken);
            started = true;
            return new FloorHost(app, scope, contentRoot, certificate, received) { Issuer = issuer };
        }
        finally
        {
            if (!started)
            {
                Release(scope, certificate, contentRoot);
            }
        }
    }

    public HttpClient Client(string from = "127.0.0.1", bool https = false, string? hostName = null, bool http2 = false)
    {
        var scheme = https ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;
        int[] ports = [.. _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses
            .Select(address => new Uri(address))
            .Where(address => string.Equals(address.Scheme, scheme, StringComparison.Ordinal))
            .Select(address => address.Port)];
        var port = http2 ? ports[^1] : ports[0];
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false, ConnectCallback = (_, cancellation) => ConnectAsync(from, port, cancellation) };
        handler.SslOptions.RemoteCertificateValidationCallback = (_, presented, _, _) =>
            string.Equals(presented?.GetCertHashString(), _certificate.GetCertHashString(), StringComparison.Ordinal);
        var client = new HttpClient(handler) { BaseAddress = new Uri($"{scheme}://{hostName ?? PublicName}:{port}") };
        client.DefaultRequestHeaders.ExpectContinue = !http2;
        client.DefaultRequestVersion = http2 ? HttpVersion.Version20 : HttpVersion.Version11;
        client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;
        return client;
    }

    public HttpClient ClientOf(string subject, string from = "127.0.0.1") => Client(from).UseBearer(Issuer.CreateToken(subject));

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _app.DisposeAsync();
        }
        finally
        {
            Release(_environment, _certificate, _contentRoot);
        }
    }

    private static WebApplication Build(string environmentName, string contentRoot, X509Certificate2 certificate, Tokens tokens, TestJwtIssuer issuer, Received received, Service? service)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = contentRoot, EnvironmentName = environmentName });
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(received.Log);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(IPAddress.Loopback, 0);
            kestrel.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate));
            kestrel.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2);
        });
        builder.AddApi<FloorHost>();
        if (tokens is not Tokens.None)
        {
            builder.AddAuth();
            builder.WebHost.UseTestJwt(issuer);
        }

        if (tokens is Tokens.FromTestIssuerWithACheckThatThrows)
        {
            builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                options.Events = new JwtBearerEvents { OnTokenValidated = _ => throw new InvalidOperationException("the check failed") });
        }

        service?.Services?.Invoke(builder);
        var app = builder.Build();
        service?.BeforeFloor?.Invoke(app);
        app.UseHttpFloor();
        service?.AfterFloor?.Invoke(app);
        app.MapHealth();
        app.MapGet("/ok", () => TypedResults.Ok("ok"));
        app.MapGet("/cached", (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "public, max-age=600";
            return TypedResults.Ok("ok");
        });
        app.MapGet("/boom", string () => throw new InvalidOperationException("boom"));
        app.MapGet("/seen", (HttpContext http) => new Seen(http.Request.Scheme, http.Connection.RemoteIpAddress?.ToString(), http.User.FindFirstValue("sub")));
        app.MapPost("/notes", (Note note) => received.Count(note));
        app.MapPost("/notes/large", (Note note) => received.Count(note)).WithMetadata(new RequestSizeLimitAttribute(RaisedBodyLimit));
        app.MapPost("/ignores-its-body", () => received.Count(new Note("")));
        return app;
    }

    private static async ValueTask<Stream> ConnectAsync(string from, int port, CancellationToken cancellationToken)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            socket.Bind(new IPEndPoint(IPAddress.Parse(from), 0));
            await socket.ConnectAsync(IPAddress.Loopback, port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static void Release(ProcessEnvironmentScope environment, X509Certificate2 certificate, string contentRoot)
    {
        environment.Dispose();
        certificate.Dispose();
        Directory.Delete(contentRoot, recursive: true);
    }

    public sealed record Service(
        Action<WebApplicationBuilder>? Services = null,
        Action<WebApplication>? BeforeFloor = null,
        Action<WebApplication>? AfterFloor = null);

    public sealed record Note(string Text);

    public sealed record Seen(string Scheme, string? Address, string? Subject);

    private sealed class Received
    {
        private int _notes;

        public CapturedLog Log { get; } = new();

        public int Notes => _notes;

        public Ok<int> Count(Note note)
        {
            ArgumentNullException.ThrowIfNull(note);
            Interlocked.Increment(ref _notes);
            return TypedResults.Ok(note.Text.Length);
        }
    }
}
