using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Wolverine.Attributes;

namespace WebApiTemplate.Api.Tests.Architecture;

public sealed partial class MessagesAreImmutableContracts
{
    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*\\.[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Identity();

    [Fact]
    public void EveryContractIsASealedImmutableRecordWithAnIdentity()
    {
        var failures = new List<string>();
        foreach (var type in typeof(TodoCreated).Assembly.GetExportedTypes())
        {
            var isRecord = type.GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance) is not null;
            if (!type.IsSealed || !isRecord)
            {
                failures.Add($"{type.Name}: not a sealed record");
            }

            var identity = type.GetCustomAttribute<MessageIdentityAttribute>();
            if (identity?.Alias is not { } alias || !Identity().IsMatch(alias))
            {
                failures.Add($"{type.Name}: needs [MessageIdentity(\"area.event\")] in kebab-case");
            }

            foreach (var property in type.GetProperties())
            {
                if (property.SetMethod is { IsPublic: true } setter
                    && !setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)))
                {
                    failures.Add($"{type.Name}.{property.Name}: has a public setter");
                }
            }
        }

        Assert.Empty(failures);
    }
}
