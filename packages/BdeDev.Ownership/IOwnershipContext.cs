namespace BdeDev.Ownership;

/// <summary>
/// A <c>DbContext</c> that exposes its scope's caller to the ownership filter. The filter reads
/// <see cref="CallerId"/> from the context running each query, so one cached model serves
/// every caller.
/// </summary>
public interface IOwnershipContext
{
    /// <summary>The caller's id, normally <see cref="CallerScope.Id"/> of the context's scope.</summary>
    Guid? CallerId { get; }
}
