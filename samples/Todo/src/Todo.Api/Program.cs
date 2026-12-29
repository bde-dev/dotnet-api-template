using BdeDev.Api;
using BdeDev.Auth;
using BdeDev.Caching.Valkey;
using BdeDev.Data.Postgres;
using BdeDev.Messaging;
using BdeDev.Observability;

var builder = WebApplication.CreateBuilder(args);

builder.AddApi<Program>();
builder.Services.AddExceptionHandler<OwnedRowNotFoundHandler>();
builder.AddAuth();
builder.AddValkeyCache();
builder.AddDatabase<AppDbContext>(options => options.AddInterceptors(new OwnershipGuard()));
builder.Services.AddScoped<CallerScope>();
builder.AddMessaging(routes => routes
    .Handler<ItemCompletedHandler>()
    .PublishTo<ItemCompleted>(ItemCompletedHandler.Queue)
    .ListenTo(ItemCompletedHandler.Queue));
builder.ConfigureObservability();

var app = builder.Build();

if (app.MigrateDatabase(args))
{
    await app.BuildMessageStorageAsync();
    return;
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapApiReference();

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.UseRequestLogging();

app.MapHealth();
app.MapEndpoints();

app.Run();

public partial class Program;
