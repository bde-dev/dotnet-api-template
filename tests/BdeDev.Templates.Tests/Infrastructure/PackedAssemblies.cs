using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace BdeDev.Templates.Tests.Infrastructure;

internal static class PackedAssemblies
{
    private const string ConfigurationNamespace = "Microsoft.Extensions.Configuration";

    private static readonly string[] _membersThatBindSettings =
        ["AddOptionsWithValidateOnStart", "BindConfiguration", "GetEnvironmentVariable", "GetEnvironmentVariables", "ValidateOnStart"];

    public static string[] PackagesThatReadSettings() =>
    [
        .. Directory.EnumerateDirectories(Path.Combine(WellKnownPaths.RepositoryRoot, "packages"))
            .Select(folder => Path.GetFileName(folder))
            .Where(ReadsSettings)
            .Order(StringComparer.Ordinal),
    ];

    private static bool ReadsSettings(string package)
    {
        using var packed = ZipFile.OpenRead(Path.Combine(WellKnownPaths.LocalShippingPackagesPath, $"{package}.{WellKnownPaths.BdeDevVersion}.nupkg"));
        return packed.Entries
            .Where(entry => entry.FullName.StartsWith("lib/", StringComparison.Ordinal) && entry.FullName.EndsWith(".dll", StringComparison.Ordinal))
            .Any(ReadsSettings);
    }

    private static bool ReadsSettings(ZipArchiveEntry assembly)
    {
        using var image = new MemoryStream();
        using (var packed = assembly.Open())
        {
            packed.CopyTo(image);
        }

        image.Position = 0;
        using var file = new PEReader(image);
        var metadata = file.GetMetadataReader();
        return metadata.TypeReferences.Any(handle => IsConfiguration(metadata.GetString(metadata.GetTypeReference(handle).Namespace)))
            || metadata.MemberReferences.Any(handle => _membersThatBindSettings.Contains(metadata.GetString(metadata.GetMemberReference(handle).Name), StringComparer.Ordinal));
    }

    private static bool IsConfiguration(string typeNamespace) =>
        string.Equals(typeNamespace, ConfigurationNamespace, StringComparison.Ordinal)
        || typeNamespace.StartsWith($"{ConfigurationNamespace}.", StringComparison.Ordinal);
}
