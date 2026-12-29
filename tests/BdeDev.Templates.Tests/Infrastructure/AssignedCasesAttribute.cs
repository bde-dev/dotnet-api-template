using System.Reflection;
using Xunit.v3;

namespace BdeDev.Templates.Tests.Infrastructure;

[AttributeUsage(AttributeTargets.Assembly)]
public sealed class AssignedCasesAttribute : BeforeAfterTestAttribute
{
    private const string AssignedCasesVariable = "BDEDEV_TEMPLATE_TESTS_CASES";

    private static readonly Lazy<HashSet<string>?> _assigned = new(ReadAssignedCases);

    public override void Before(MethodInfo methodUnderTest, IXunitTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        Assert.SkipWhen(
            _assigned.Value is { } assigned && !assigned.Contains(test.TestDisplayName),
            $"The file {AssignedCasesVariable} names gives this case to another worker.");
    }

    private static HashSet<string>? ReadAssignedCases()
    {
        var path = Environment.GetEnvironmentVariable(AssignedCasesVariable);
        return string.IsNullOrEmpty(path)
            ? null
            : new HashSet<string>(File.ReadAllLines(path).Where(line => line.Length > 0), StringComparer.Ordinal);
    }
}
