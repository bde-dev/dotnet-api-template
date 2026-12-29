using System.Globalization;
using System.Text;
using Xunit.Sdk;

namespace BdeDev.Templates.Tests.Infrastructure;

internal sealed class MessageSinkTestOutputHelper(IMessageSink messageSink) : ITestOutputHelper
{
    private readonly StringBuilder _output = new();

    public string Output => _output.ToString();

    public void Write(string message)
    {
        _output.Append(message);
        messageSink.OnMessage(new Xunit.v3.DiagnosticMessage(message));
    }

    public void Write(string format, params object[] args) =>
        Write(string.Format(CultureInfo.InvariantCulture, format, args));

    public void WriteLine(string message)
    {
        _output.AppendLine(message);
        messageSink.OnMessage(new Xunit.v3.DiagnosticMessage(message));
    }

    public void WriteLine(string format, params object[] args) =>
        WriteLine(string.Format(CultureInfo.InvariantCulture, format, args));
}
