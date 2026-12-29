using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace BdeDev.Ownership;

/// <summary>
/// The write half of ownership, added to the context's options with <c>AddInterceptors</c>.
/// Before a save it checks every added, changed or deleted <see cref="IOwned"/> row: a changed
/// or deleted row must be visible to the caller as it was read, and a new or changed row must
/// belong to the caller, directly or through a parent that is visible or added in the same save.
/// A row that fails throws <see cref="OwnedRowNotFoundException"/> and nothing is written. The
/// columns that carry ownership are concurrency tokens, so a row moved to another owner between
/// the check and the write is not written and the save throws <c>DbUpdateConcurrencyException</c>.
/// A parent moved to another owner in that window is not caught: a service that transfers rows
/// between owners makes that transfer safe against concurrent saves itself.
/// Set-based <c>ExecuteUpdate</c> and <c>ExecuteDelete</c> never reach it; the query filter
/// scopes those.
/// </summary>
public sealed class OwnershipGuard : SaveChangesInterceptor
{
    private static readonly MethodInfo _exists = typeof(OwnershipGuard).GetMethod(nameof(Exists), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo _existsAsync = typeof(OwnershipGuard).GetMethod(nameof(ExistsAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <inheritdoc />
    /// <exception cref="OwnedRowNotFoundException">A row in the save is not the caller's.</exception>
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context)
        {
            foreach (var row in RowsThatMustBeVisible(context))
            {
                var exists = _exists.MakeGenericMethod(row.Type).CreateDelegate<Func<DbContext, Row, bool>>();
                if (!exists(context, row))
                {
                    throw NotFound(row.Type);
                }
            }
        }

        return result;
    }

    /// <inheritdoc />
    /// <exception cref="OwnedRowNotFoundException">A row in the save is not the caller's.</exception>
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context)
        {
            foreach (var row in RowsThatMustBeVisible(context))
            {
                var exists = _existsAsync.MakeGenericMethod(row.Type).CreateDelegate<Func<DbContext, Row, CancellationToken, Task<bool>>>();
                if (!await exists(context, row, cancellationToken))
                {
                    throw NotFound(row.Type);
                }
            }
        }

        return result;
    }

    private static List<Row> RowsThatMustBeVisible(DbContext context)
    {
        var entries = context.ChangeTracker.Entries()
            .Where(e => e.Entity is IOwned && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();
        var rows = new List<Row>();
        if (entries.Count == 0)
        {
            return rows;
        }

        var caller = context is IOwnershipContext owned
            ? owned.CallerId
            : throw new InvalidOperationException($"{context.GetType().Name} saves owned rows but does not implement {nameof(IOwnershipContext)}.");
        foreach (var entry in entries)
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                IReadOnlyList<IReadOnlyProperty> asRead = [.. entry.Metadata.FindPrimaryKey()!.Properties.Concat(OwnershipFilter.OwnershipColumns(entry.Metadata)).Distinct()];
                rows.Add(new Row(entry.Metadata.ClrType, asRead, [.. asRead.Select(p => entry.Property(p.Name).OriginalValue)]));
            }

            if (entry.State is EntityState.Deleted)
            {
                continue;
            }

            if (entry.Entity is IOwnedByCaller byCaller)
            {
                if (caller is null || byCaller.OwnerId != caller)
                {
                    throw NotFound(entry.Metadata.ClrType);
                }
            }
            else if (OwnershipFilter.ParentOf(entry.Metadata.ClrType) is { } parent)
            {
                var foreignKey = OwnershipFilter.ForeignKeyTo(entry.Metadata, parent);
                var values = foreignKey.Properties.Select(p => entry.Property(p.Name).CurrentValue).ToList();
                if (values.Any(v => v is null))
                {
                    throw NotFound(entry.Metadata.ClrType);
                }

                if (!AddedInThisSave(context, parent, foreignKey.PrincipalKey.Properties, values))
                {
                    rows.Add(new Row(parent, foreignKey.PrincipalKey.Properties, values));
                }
            }
            else
            {
                throw new InvalidOperationException($"{entry.Metadata.ClrType.Name} is {nameof(IOwned)} but declares no owner.");
            }
        }

        return rows;
    }

    private static bool AddedInThisSave(DbContext context, Type type, IReadOnlyList<IReadOnlyProperty> key, IReadOnlyList<object?> values) =>
        context.ChangeTracker.Entries().Any(e =>
            e.State == EntityState.Added
            && e.Metadata.ClrType == type
            && key.Select(p => e.Property(p.Name).CurrentValue).SequenceEqual(values));

    private static bool Exists<TEntity>(DbContext context, Row row)
        where TEntity : class =>
        context.Set<TEntity>().AsNoTracking().Any(Matching<TEntity>(row));

    private static Task<bool> ExistsAsync<TEntity>(DbContext context, Row row, CancellationToken cancellationToken)
        where TEntity : class =>
        context.Set<TEntity>().AsNoTracking().AnyAsync(Matching<TEntity>(row), cancellationToken);

    private static Expression<Func<TEntity, bool>> Matching<TEntity>(Row row)
    {
        var entity = Expression.Parameter(typeof(TEntity), "row");
        var match = row.Key
            .Zip(row.Values, (property, value) => (Expression)OwnershipFilter.Equal(OwnershipFilter.Read(entity, property), Parameter(value, property.ClrType)))
            .Aggregate(Expression.AndAlso);
        return Expression.Lambda<Func<TEntity, bool>>(match, entity);
    }

    private static UnaryExpression Parameter(object? value, Type type) =>
        Expression.Convert(Expression.Field(Expression.Constant(new StrongBox<object?>(value)), nameof(StrongBox<>.Value)), type);

    private static OwnedRowNotFoundException NotFound(Type type) =>
        new($"The {type.Name} row, or the row that owns it, does not exist for this caller.");

    private sealed record Row(Type Type, IReadOnlyList<IReadOnlyProperty> Key, IReadOnlyList<object?> Values);
}
