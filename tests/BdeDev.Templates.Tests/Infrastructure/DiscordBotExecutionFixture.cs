using Xunit.Sdk;

namespace BdeDev.Templates.Tests.Infrastructure;

public sealed class DiscordBotExecutionFixture(IMessageSink messageSink) : TemplateExecutionFixture(messageSink, StampedTemplate.DiscordBot);
