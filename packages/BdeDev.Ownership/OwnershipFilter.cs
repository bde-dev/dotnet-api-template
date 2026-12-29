using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace BdeDev.Ownership;

/// <summary>
/// The read half of ownership: one named EF Core query filter per owned entity, and the one
/// way to read past it.
/// </summary>
public static class OwnershipFilter
{
    /// <summary>The name of the query filter every owned entity carries.</summary>
    public const string Filter = "Ownership";

    private static readonly MethodInfo _set = typeof(DbContext).GetMethod(nameof(DbContext.Set), 1, Type.EmptyTypes)!;
    private static readonly MethodInfo _property = typeof(EF).GetMethod(nameof(EF.Property))!;
    private static readonly PropertyInfo _callerId = typeof(IOwnershipContext).GetProperty(nameof(IOwnershipContext.CallerId))!;

    /// <summary>
    /// Reads every owner's rows: lifts the ownership filter, and only that filter, for the
    /// whole query. It is the single opt-out, so one search for its name finds every
    /// cross-owner read. The rows it returns are never tracked, so another owner's row never
    /// reaches the change tracker, where a later <c>Find</c> would return it past the filter.
    /// </summary>
    /// <typeparam name="TEntity">The queried entity.</typeparam>
    /// <param name="source">The query to lift the filter from.</param>
    /// <returns>The same query with the ownership filter ignored and tracking off.</returns>
    public static IQueryable<TEntity> AcrossOwners<TEntity>(this IQueryable<TEntity> source)
        where TEntity : class =>
        source.IgnoreQueryFilters([Filter]).AsNoTracking();

    /// <summary>
    /// Adds the ownership filter to every <see cref="IOwned"/> entity in the model. Call it from
    /// <c>OnModelCreating</c> with <see langword="this"/>, after the entity configurations, so the
    /// foreign keys a parent is reached through are already mapped. An <see cref="IOwnedByCaller"/>
    /// row is visible when its owner is the caller; an <see cref="IOwnedThrough{TParent}"/> row
    /// when its parent row is visible, which nests the parent's filter to any depth.
    /// </summary>
    /// <typeparam name="TContext">The context, which supplies the caller per query.</typeparam>
    /// <param name="modelBuilder">The model being built.</param>
    /// <param name="context">The context instance building the model.</param>
    /// <exception cref="InvalidOperationException">
    /// An owned entity names no owner, names two, is owned through more than one parent, has
    /// other than exactly one foreign key to its parent, or sits on a chain that loops.
    /// </exception>
    public static void ApplyOwnership<TContext>(this ModelBuilder modelBuilder, TContext context)
        where TContext : DbContext, IOwnershipContext
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ArgumentNullException.ThrowIfNull(context);
        var self = Expression.Constant(context, typeof(TContext));
        foreach (var entityType in modelBuilder.Model.GetEntityTypes().ToList())
        {
            if (FilterFor(entityType, self) is { } filter)
            {
                var entity = modelBuilder.Entity(entityType.ClrType);
                entity.HasQueryFilter(Filter, filter);
                foreach (var column in OwnershipColumns(entityType))
                {
                    entity.Property(column.Name).IsConcurrencyToken();
                }
            }
        }
    }

    internal static IReadOnlyList<IReadOnlyProperty> OwnershipColumns(IReadOnlyEntityType entityType) =>
        ParentOf(entityType.ClrType) is { } parent
            ? ForeignKeyTo(entityType, parent).Properties
            : [entityType.FindProperty(nameof(IOwnedByCaller.OwnerId))!];

    internal static Type? ParentOf(Type entity)
    {
        var parents = entity.GetInterfaces()
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IOwnedThrough<>))
            .Select(i => i.GetGenericArguments()[0])
            .ToList();
        return parents.Count switch
        {
            0 => null,
            1 => parents[0],
            _ => throw new InvalidOperationException($"{entity.Name} is owned through {parents.Count} parents; an owned row has exactly one."),
        };
    }

    internal static IReadOnlyForeignKey ForeignKeyTo(IReadOnlyEntityType entityType, Type parent)
    {
        var keys = entityType.GetForeignKeys().Where(k => k.PrincipalEntityType.ClrType == parent).ToList();
        return keys.Count == 1
            ? keys[0]
            : throw new InvalidOperationException($"{entityType.ClrType.Name} is owned through {parent.Name}, so it needs exactly one foreign key to it; it has {keys.Count}.");
    }

    internal static Expression Read(Expression source, IReadOnlyPropertyBase property) =>
        Expression.Call(_property.MakeGenericMethod(property.ClrType), source, Expression.Constant(property.Name));

    internal static BinaryExpression Equal(Expression left, Expression right) =>
        left.Type == right.Type ? Expression.Equal(left, right) : Expression.Equal(Lift(left), Lift(right));

    private static LambdaExpression? FilterFor(IReadOnlyEntityType entityType, Expression context)
    {
        var type = entityType.ClrType;
        if (!typeof(IOwned).IsAssignableFrom(type))
        {
            return null;
        }

        EnsureChainEndsAtTheCaller(type);
        var parent = ParentOf(type);
        var entity = Expression.Parameter(type, "entity");
        return parent is null
            ? Expression.Lambda(OwnedByCaller(entity, context), entity)
            : Expression.Lambda(OwnedThrough(entityType, parent, entity, context), entity);
    }

    private static void EnsureChainEndsAtTheCaller(Type type)
    {
        var seen = new HashSet<Type>();
        for (var current = type; seen.Add(current);)
        {
            var parent = ParentOf(current);
            var byCaller = typeof(IOwnedByCaller).IsAssignableFrom(current);
            if (byCaller && parent is not null)
            {
                throw new InvalidOperationException($"{current.Name} is owned both by the caller and through {parent.Name}; an owned row has one owner.");
            }

            if (byCaller)
            {
                return;
            }

            current = parent ?? throw new InvalidOperationException(
                $"{current.Name} is {nameof(IOwned)} but declares no owner; declare {nameof(IOwnedByCaller)} or {nameof(IOwnedThrough<>)}.");
        }

        throw new InvalidOperationException($"The ownership chain from {type.Name} loops back on itself; it must end at an entity declared {nameof(IOwnedByCaller)}.");
    }

    private static BinaryExpression OwnedByCaller(ParameterExpression entity, Expression context)
    {
        var caller = Expression.Property(context, _callerId);
        var owner = Expression.Convert(Expression.Property(entity, nameof(IOwnedByCaller.OwnerId)), typeof(Guid?));
        return Expression.AndAlso(
            Expression.NotEqual(caller, Expression.Constant(null, typeof(Guid?))),
            Expression.Equal(owner, caller));
    }

    private static MethodCallExpression OwnedThrough(IReadOnlyEntityType entityType, Type parent, ParameterExpression entity, Expression context)
    {
        var foreignKey = ForeignKeyTo(entityType, parent);
        var candidate = Expression.Parameter(parent, "parent");
        var match = foreignKey.PrincipalKey.Properties
            .Zip(foreignKey.Properties, (principal, dependent) => (Expression)Equal(Read(candidate, principal), Read(entity, dependent)))
            .Aggregate(Expression.AndAlso);
        var parents = Expression.Call(context, _set.MakeGenericMethod(parent));
        return Expression.Call(typeof(Queryable), nameof(Queryable.Any), [parent], parents, Expression.Quote(Expression.Lambda(match, candidate)));
    }

    private static Expression Lift(Expression expression) =>
        expression.Type.IsValueType && Nullable.GetUnderlyingType(expression.Type) is null
            ? Expression.Convert(expression, typeof(Nullable<>).MakeGenericType(expression.Type))
            : expression;
}
