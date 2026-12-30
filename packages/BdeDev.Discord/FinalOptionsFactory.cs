using Microsoft.Extensions.Options;

namespace BdeDev.Discord;

internal sealed class FinalOptionsFactory<TOptions>(
    IEnumerable<IConfigureOptions<TOptions>> setups,
    IEnumerable<IPostConfigureOptions<TOptions>> postConfigures,
    IEnumerable<IValidateOptions<TOptions>> validations,
    IEnumerable<FinalSetting<TOptions>> finals,
    IServiceProvider services) : IOptionsFactory<TOptions>
    where TOptions : class
{
    private readonly OptionsFactory<TOptions> _configured = new(setups, postConfigures, validations);

    public TOptions Create(string name)
    {
        var options = _configured.Create(name);
        foreach (var final in finals)
        {
            final.Apply(options, services);
        }

        return options;
    }
}
