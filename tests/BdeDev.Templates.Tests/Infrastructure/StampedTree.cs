namespace BdeDev.Templates.Tests.Infrastructure;

internal static class StampedTree
{
    private static readonly string[] _buildOutputFolders = ["bin", "obj", "TestResults"];

    public static void AssertSame(string expectedRoot, string actualRoot)
    {
        var expected = Files(expectedRoot);
        var actual = Files(actualRoot);

        string[] differences =
        [
            .. expected.Except(actual, StringComparer.Ordinal).Select(path => $"missing after the case: {path}"),
            .. actual.Except(expected, StringComparer.Ordinal).Select(path => $"not stamped by dotnet new: {path}"),
            .. expected.Intersect(actual, StringComparer.Ordinal)
                .Where(path => !File.ReadAllBytes(Path.Combine(expectedRoot, path)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(actualRoot, path))))
                .Select(path => $"changed after the case: {path}"),
        ];

        Assert.True(
            differences.Length == 0,
            $"The stamp at {actualRoot} is no longer what dotnet new stamps at {expectedRoot}:\n{string.Join('\n', differences)}");
    }

    public static string[] Files(string root) =>
    [
        .. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path))
            .Where(path => !_buildOutputFolders.Any(folder => path.Split(Path.DirectorySeparatorChar).Contains(folder, StringComparer.Ordinal)))
            .Order(StringComparer.Ordinal),
    ];
}
