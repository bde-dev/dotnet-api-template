namespace BdeDev.Discord;

internal sealed record FinalSetting<TOptions>(Action<TOptions, IServiceProvider> Apply)
    where TOptions : class;
