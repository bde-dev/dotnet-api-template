namespace BdeDev.Build.Analyzers;

internal sealed class BannedConstruct(BannedKind kind, string target, string label, BannedScope scope, string instead, string because)
{
    public BannedKind Kind { get; } = kind;

    public string Target { get; } = target;

    public string Label { get; } = label;

    public BannedScope Scope { get; } = scope;

    public string Instead { get; } = instead;

    public string Because { get; } = because;

    public bool AppliesTo(bool isTestProject, bool isBdeDevPackage) => Scope switch
    {
        BannedScope.All => true,
        BannedScope.NonTest => !isTestProject,
        BannedScope.OutsideBdeDevPackages => !isBdeDevPackage,
        _ => true,
    };
}
