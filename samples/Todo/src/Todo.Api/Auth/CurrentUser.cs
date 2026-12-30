using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace Todo.Api.Auth;

public sealed record CurrentUser(Guid Id, string Subject, string DisplayName)
{
    private const string ItemKey = nameof(CurrentUser);

    public static async ValueTask<CurrentUser?> BindAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Items.TryGetValue(ItemKey, out var cached) && cached is CurrentUser bound)
        {
            return bound;
        }

        var subject = context.User.FindFirstValue("sub")
            ?? throw new InvalidOperationException("The bearer token carries no sub claim.");
        var displayName = CutToItsColumn(context.User.FindFirstValue("name") ?? subject);
        var database = context.RequestServices.GetRequiredService<AppDbContext>();

        await UpsertUserRowAsync(database, subject, displayName, context.RequestAborted);
        var id = await ReadUserIdInASecondStatementAsync(database, subject, context.RequestAborted);

        context.RequestServices.GetRequiredService<CallerScope>().Enter(id);
        var user = new CurrentUser(id, subject, displayName);
        context.Items[ItemKey] = user;
        return user;
    }

    private static string CutToItsColumn(string name) =>
        string.Concat(name.EnumerateRunes().Take(User.DisplayNameMaxLength));

    private static Task<int> UpsertUserRowAsync(AppDbContext database, string subject, string displayName, CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlAsync(
            $"INSERT INTO users (id, subject, display_name, created_at) VALUES ({Guid.CreateVersion7()}, {subject}, {displayName}, {DateTimeOffset.UtcNow}) ON CONFLICT (subject) DO UPDATE SET display_name = EXCLUDED.display_name",
            cancellationToken);

    private static Task<Guid> ReadUserIdInASecondStatementAsync(AppDbContext database, string subject, CancellationToken cancellationToken) =>
        database.Users.AsNoTracking()
            .Where(u => u.Subject == subject)
            .Select(u => u.Id)
            .SingleAsync(cancellationToken);
}
