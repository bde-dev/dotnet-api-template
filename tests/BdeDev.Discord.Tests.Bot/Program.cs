var builder = WebApplication.CreateBuilder(args);

builder.ConfigureObservability();
builder.AddDiscordBot(bot => bot.Commands<FailingCommand>());

var app = builder.Build();

app.MapHealth();

app.Run();

public partial class Program;
