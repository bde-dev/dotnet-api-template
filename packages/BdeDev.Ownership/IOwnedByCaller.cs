namespace BdeDev.Ownership;

/// <summary>
/// An entity owned directly by the caller: every query over it returns only rows whose
/// <see cref="OwnerId"/> is the caller's id, and a save refuses a row owned by anyone else.
/// </summary>
public interface IOwnedByCaller : IOwned
{
    /// <summary>The id of the caller who owns the row, as entered in <see cref="CallerScope"/>.</summary>
    Guid OwnerId { get; }
}
