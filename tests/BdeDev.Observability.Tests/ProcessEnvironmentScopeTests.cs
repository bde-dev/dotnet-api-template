namespace BdeDev.Observability.Tests;

public sealed class ProcessEnvironmentScopeTests
{
    private const string Inherited = "OTEL_EXPORTER_OTLP_ENDPOINT";

    [Fact]
    public void AScopeHidesTheTelemetrySettingsItsProcessInheritedAndPutsThemBack()
    {
        using var inherited = new ProcessEnvironmentScope([$"{Inherited}=http://127.0.0.1:1"]);

        using (new ProcessEnvironmentScope(["OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf"]))
        {
            Assert.Null(Environment.GetEnvironmentVariable(Inherited));
            Assert.Equal("http/protobuf", Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_PROTOCOL"));
        }

        Assert.Equal("http://127.0.0.1:1", Environment.GetEnvironmentVariable(Inherited));
    }
}
