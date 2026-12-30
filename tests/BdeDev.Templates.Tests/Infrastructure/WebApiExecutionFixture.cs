using Xunit.Sdk;

namespace BdeDev.Templates.Tests.Infrastructure;

public sealed class WebApiExecutionFixture(IMessageSink messageSink) : TemplateExecutionFixture(messageSink, StampedTemplate.WebApi);
