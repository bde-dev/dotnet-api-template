namespace BdeDev.Ownership.Tests;

public sealed class CallerScopeTests
{
    [Fact]
    public void AScopeStartsWithNoCaller() => Assert.Null(new CallerScope().Id);

    [Fact]
    public void EnteringTheSameCallerAgainIsAllowed()
    {
        var scope = new CallerScope();
        var caller = Guid.CreateVersion7();

        scope.Enter(caller);
        scope.Enter(caller);

        Assert.Equal(caller, scope.Id);
    }

    [Fact]
    public void AScopeNeverSwitchesCaller()
    {
        var scope = new CallerScope();
        var first = Guid.CreateVersion7();
        scope.Enter(first);

        Assert.Throws<InvalidOperationException>(() => scope.Enter(Guid.CreateVersion7()));
        Assert.Equal(first, scope.Id);
    }
}
