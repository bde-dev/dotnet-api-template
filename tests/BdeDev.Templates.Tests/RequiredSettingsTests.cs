namespace BdeDev.Templates.Tests;

public sealed class RequiredSettingsTests
{
    [Fact]
    public void EveryPackageThatReadsASettingIsStartedWithoutIt()
    {
        var readers = PackedAssemblies.PackagesThatReadSettings();
        string[] unknown = [.. readers.Except(RequiredSettings.KnownPackages, StringComparer.Ordinal)];
        string[] stale = [.. RequiredSettings.KnownPackages.Except(readers, StringComparer.Ordinal)];

        Assert.True(
            unknown.Length == 0,
            $"These packages read settings and no test starts a stamp without them: {string.Join(", ", unknown)}. "
            + $"Add each required setting to {nameof(RequiredSettings)}, or the package to {nameof(RequiredSettings.PackagesWhoseEverySettingHasADefault)} when it needs none.");
        Assert.True(stale.Length == 0, $"{nameof(RequiredSettings)} names packages that read no setting: {string.Join(", ", stale)}.");
    }
}
