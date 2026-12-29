namespace BdeDev.Ownership;

/// <summary>
/// An entity owned through its parent: a row is the caller's when its parent row is.
/// The join is the one foreign key from this entity to <typeparamref name="TParent"/> in
/// the EF model, and the parent may itself be owned through its own parent, to any depth.
/// </summary>
/// <typeparam name="TParent">The owned entity whose row owns this one.</typeparam>
public interface IOwnedThrough<TParent> : IOwned
    where TParent : class, IOwned;
