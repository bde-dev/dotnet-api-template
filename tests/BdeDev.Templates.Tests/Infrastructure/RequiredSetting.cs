namespace BdeDev.Templates.Tests.Infrastructure;

internal sealed record RequiredSetting(string Package, string Key, string Value, string Error)
{
    public string Variable => Key.Replace(":", "__", StringComparison.Ordinal);
}
