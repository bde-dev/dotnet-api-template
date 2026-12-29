using System.Security.Cryptography;
using System.Text.Json;

namespace BdeDev.Templates.Tests.Infrastructure;

internal static class RestoredPackages
{
    private const string OwnPackagePattern = "bdedev.*";

    public static void ClearOwnPackages(string packagesFolder)
    {
        if (!Directory.Exists(packagesFolder))
        {
            return;
        }

        foreach (var package in Directory.EnumerateDirectories(packagesFolder, OwnPackagePattern))
        {
            Directory.Delete(package, recursive: true);
        }
    }

    public static void AssertOwnPackagesCameFromThisPack(string packagesFolder)
    {
        var shipped = Directory.EnumerateFiles(WellKnownPaths.LocalShippingPackagesPath, "*.nupkg")
            .ToDictionary(path => Path.GetFileName(path).ToLowerInvariant(), StringComparer.Ordinal);
        var expectedSource = Path.TrimEndingDirectorySeparator(WellKnownPaths.LocalShippingPackagesPath);

        var restored = Directory.EnumerateDirectories(packagesFolder, OwnPackagePattern)
            .SelectMany(Directory.EnumerateDirectories)
            .ToArray();
        Assert.NotEmpty(restored);

        string[] problems =
        [
            .. restored.SelectMany(versionFolder =>
            {
                var version = Path.GetFileName(versionFolder);
                var id = Path.GetFileName(Path.GetDirectoryName(versionFolder));
                var nupkgName = $"{id}.{version}.nupkg";
                var metadataPath = Path.Combine(versionFolder, ".nupkg.metadata");
                var hashPath = Path.Combine(versionFolder, $"{nupkgName}.sha512");

                if (!File.Exists(metadataPath) || !File.Exists(hashPath))
                {
                    return [$"{id} {version} has no .nupkg.metadata or .sha512, so its restore did not finish"];
                }

                using var metadata = JsonDocument.Parse(File.ReadAllText(metadataPath));
                var source = Path.TrimEndingDirectorySeparator(metadata.RootElement.GetProperty("source").GetString() ?? string.Empty);
                if (!string.Equals(source, expectedSource, StringComparison.Ordinal))
                {
                    return [$"{id} {version} was restored from {source}, not {expectedSource}"];
                }

                if (!shipped.TryGetValue(nupkgName, out var shippedPath))
                {
                    return [$"{id} {version} is not in {expectedSource}"];
                }

                using var shippedStream = File.OpenRead(shippedPath);
                var shippedHash = Convert.ToBase64String(SHA512.HashData(shippedStream));
                return string.Equals(File.ReadAllText(hashPath).Trim(), shippedHash, StringComparison.Ordinal)
                    ? Array.Empty<string>()
                    : [$"{id} {version} in {packagesFolder} is not the package in {shippedPath}: an earlier run's copy was restored"];
            }),
        ];

        Assert.True(problems.Length == 0, string.Join('\n', problems));
    }
}
