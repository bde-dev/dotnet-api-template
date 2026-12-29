namespace BdeDev.Ownership;

/// <summary>
/// An entity whose rows belong to a caller. Declare it through <see cref="IOwnedByCaller"/>
/// or <see cref="IOwnedThrough{TParent}"/>, never directly: the model build refuses an
/// <see cref="IOwned"/> entity that names no owner.
/// </summary>
public interface IOwned;
