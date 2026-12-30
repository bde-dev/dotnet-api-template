using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NetCord;
using NetCord.Hosting.Gateway;
using NetCord.Logging;
using NetCord.Rest;
using NetCord.Rest.RateLimits;

namespace BdeDev.Discord.Tests;

public sealed class AppsOwnOptionsTests
{
    private const string AppsRule = "the app allows no gateway today";

    private static readonly PropertyInfo[] _everyRestSetting = typeof(RestClientConfiguration).GetProperties();
    private static readonly string[] _replacedToRedact = [nameof(RestClientConfiguration.RequestHandler), nameof(RestClientConfiguration.Logger)];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EveryRestSettingTheAppMakesIsKept(bool setBeforeTheBot)
    {
        using var transport = new RestRequestHandler();
        var apps = new RestClientConfiguration
        {
            Hostname = "discord.example",
            Version = ApiVersion.V9,
            RequestHandler = transport,
            DefaultRequestProperties = new RestRequestProperties { AuditLogReason = "the app's reason" },
            RateLimitManager = new RateLimitManager(),
            Logger = NullLogger.Instance,
        };
        await using var app = Build(services => services.ConfigureDiscordGateway(options => options.RestClientConfiguration = apps), setBeforeTheBot);

        var settled = Options(app).RestClientConfiguration;

        Assert.All(_everyRestSetting, setting => Assert.True(setting.GetValue(apps) is not null, $"NetCord's REST setting {setting.Name} is not set by this test, so nothing shows that the package keeps it."));
        Assert.All(_everyRestSetting, setting =>
        {
            if (_replacedToRedact.Contains(setting.Name, StringComparer.Ordinal))
            {
                Assert.NotSame(setting.GetValue(apps), setting.GetValue(settled));
            }
            else
            {
                Assert.Equal(setting.GetValue(apps), setting.GetValue(settled));
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheAppsOwnValidationStillRuns(bool setBeforeTheBot)
    {
        await using var app = Build(services => services.AddOptions<GatewayClientOptions>().Validate(_ => false, AppsRule), setBeforeTheBot);

        var refusal = Assert.Throws<OptionsValidationException>(() => Options(app));

        Assert.Equal([AppsRule], refusal.Failures, StringComparer.Ordinal);
    }

    private static GatewayClientOptions Options(WebApplication app) => app.Services.GetRequiredService<IOptions<GatewayClientOptions>>().Value;

    private static WebApplication Build(Action<IServiceCollection> settings, bool setBeforeTheBot)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection([new(DiscordBotOptions.TokenKey, FakeDiscord.BotToken)]);
        if (setBeforeTheBot)
        {
            settings(builder.Services);
        }

        builder.AddDiscordBot(_ => { });
        if (!setBeforeTheBot)
        {
            settings(builder.Services);
        }

        return builder.Build();
    }
}
