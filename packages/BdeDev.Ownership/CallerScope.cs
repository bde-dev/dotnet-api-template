namespace BdeDev.Ownership;

/// <summary>
/// The caller that owned rows are scoped to, held once per DI scope (register it scoped).
/// A scope with no caller sees no owned rows and may save none, so code that runs outside
/// a request fails closed until it enters a caller or reads with
/// <see cref="OwnershipFilter.AcrossOwners{TEntity}"/>.
/// </summary>
public sealed class CallerScope
{
    /// <summary>The caller's id, or <see langword="null"/> before <see cref="Enter"/>.</summary>
    public Guid? Id { get; private set; }

    /// <summary>
    /// Makes <paramref name="id"/> the caller for the rest of the scope. Entering the same
    /// id again is allowed; entering a different one throws, so a scope never acts for two callers.
    /// </summary>
    /// <exception cref="InvalidOperationException">The scope already acts for another caller.</exception>
    public void Enter(Guid id)
    {
        if (Id is { } entered && entered != id)
        {
            throw new InvalidOperationException($"This scope already acts for caller {entered}; it cannot switch to {id}.");
        }

        Id = id;
    }
}
