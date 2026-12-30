namespace BdeDev.Templates.Tests.Infrastructure;

internal static class FullLayer
{
    public const string Trait = "Layer";
    public const string Name = "Full";

    private const string Variable = "BDEDEV_TEMPLATE_TESTS_FULL";

    public static void SkipUnlessAskedFor()
    {
        var value = Environment.GetEnvironmentVariable(Variable);
        Assert.SkipUnless(
            string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(value, "1", StringComparison.Ordinal),
            $"Set the environment variable {Variable} to 'true' or '1' to replay each stamp's own CI and its seeded breaks, and to build the project names the template refuses and accepts.");
    }
}
