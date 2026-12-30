using BdeDev.Api;
using BdeDev.Discord;
using BdeDev.Observability;

var builder = WebApplication.CreateBuilder(args);

builder.ConfigureObservability();
builder.AddDiscordBot(bot => bot
    .Commands<PingCommand>()
    .Buttons<PingButton>());

var app = builder.Build();

app.MapHealth();

app.Run();

public partial class Program;
