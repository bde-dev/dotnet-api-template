using BdeDev.Api;
#if jwt
using BdeDev.Auth;
#endif
#if valkey
using BdeDev.Caching.Valkey;
#elif caching
using BdeDev.Caching;
#endif
#if postgres
using BdeDev.Data.Postgres;
#endif
#if wolverine
using BdeDev.Messaging;
#endif
using BdeDev.Observability;

var builder = WebApplication.CreateBuilder(args);

builder.AddApi<Program>();
#if jwt
builder.AddAuth();
#endif
#if valkey
builder.AddValkeyCache();
#elif caching
builder.AddCache();
#endif
#if postgres
builder.AddDatabase<AppDbContext>();
#if wolverine
builder.AddMessaging(routes => routes
    .Handler<TodoCreatedHandler>()
    .PublishTo<TodoCreated>(TodoCreatedHandler.Queue)
    .ListenTo(TodoCreatedHandler.Queue));
#endif
#else
builder.Services.AddSingleton<TodoStore>();
#endif
builder.ConfigureObservability();

var app = builder.Build();

#if postgres
var exitAfterMigrating = app.MigrateDatabase(args);
if (exitAfterMigrating)
{
#if wolverine
    await app.BuildMessageStorageAsync();
#endif
    return;
}

#endif
app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapApiReference();

app.UseHttpsRedirection();
#if jwt
app.UseAuthentication();
app.UseAuthorization();
#endif
app.UseRequestLogging();

app.MapHealth();
app.MapEndpoints();

app.Run();

public partial class Program;
