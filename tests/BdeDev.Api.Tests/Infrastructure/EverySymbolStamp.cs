using BdeDev.Testing.Postgres;
using BdeDev.Testing.Valkey;
using Microsoft.AspNetCore.Hosting;

namespace BdeDev.Api.Tests.Infrastructure;

public sealed class EverySymbolStamp : PostgresApiFixture<Program>
{
    public const string ServiceName = "every-symbol-stamp";

    private readonly ValkeyContainer _valkey = new();
    private OtlpSignals? _signals;
    private ProcessEnvironmentScope? _environment;

    public EverySymbolStamp()
    {
        UseKestrel(0);
    }

    public TestJwtIssuer Issuer { get; } = new();

    public OtlpSignals Signals => _signals ?? throw new InvalidOperationException("The OTLP receiver starts in InitializeAsync.");

    public HttpClient ClientOf(string subject) => CreateClient().UseBearer(Issuer.CreateToken(subject));

    public HttpClient ClientWithNoSpanOfItsOwn(string subject)
    {
        using var addressed = CreateClient();
        return new HttpClient(new SocketsHttpHandler { ActivityHeadersPropagator = null }) { BaseAddress = addressed.BaseAddress }.UseBearer(Issuer.CreateToken(subject));
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        _environment?.Dispose();
        await _valkey.DisposeAsync();
        if (_signals is not null)
        {
            await _signals.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }

    protected override async ValueTask StartDependenciesAsync()
    {
        await base.StartDependenciesAsync();
        await _valkey.StartAsync();
        _signals = await OtlpSignals.StartAsync();
        _environment = new ProcessEnvironmentScope(
        [
            $"OTEL_EXPORTER_OTLP_ENDPOINT={_signals.Endpoint}",
            "OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf",
            $"OTEL_SERVICE_NAME={ServiceName}",
            "OTEL_BSP_SCHEDULE_DELAY=100",
            "OTEL_METRIC_EXPORT_INTERVAL=200",
        ]);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("HttpFloor:RequestsPerMinutePerSubject", "100");
        builder.UseSetting("HttpFloor:RequestsPerMinutePerAddress", "50");
        builder.UseTestJwt(Issuer);
        builder.UseValkey(_valkey);
    }
}
