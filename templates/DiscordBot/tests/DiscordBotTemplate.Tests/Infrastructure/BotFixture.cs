using BdeDev.Testing;
using BdeDev.Testing.Discord;
using Microsoft.AspNetCore.Hosting;

namespace DiscordBotTemplate.Tests.Infrastructure;

public sealed class BotFixture : ApiFixture<Program>
{
    public FakeDiscord Discord { get; } = new();

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Discord.Dispose();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseDiscord(Discord);
    }
}
