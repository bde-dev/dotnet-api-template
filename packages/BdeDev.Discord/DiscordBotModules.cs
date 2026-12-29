using Microsoft.Extensions.DependencyInjection;
using NetCord.Services.ApplicationCommands;
using NetCord.Services.ComponentInteractions;

namespace BdeDev.Discord;

/// <summary>The app's own command and component modules, declared once in <see cref="DiscordBotExtensions.AddDiscordBot"/>.</summary>
public sealed class DiscordBotModules
{
    private readonly List<Action<IServiceProvider>> _declarations = [];

    /// <summary>Declares the slash, user and message commands of <typeparamref name="TModule"/>.</summary>
    /// <typeparam name="TModule">A command module; its services arrive through its constructor.</typeparam>
    public DiscordBotModules Commands<TModule>()
        where TModule : ApplicationCommandModule<ApplicationCommandContext>
    {
        _declarations.Add(services => services.GetRequiredService<ApplicationCommandService<ApplicationCommandContext, AutocompleteInteractionContext>>().AddModule<TModule>());
        return this;
    }

    /// <summary>Declares the button handlers of <typeparamref name="TModule"/>.</summary>
    /// <typeparam name="TModule">A button module; its services arrive through its constructor.</typeparam>
    public DiscordBotModules Buttons<TModule>()
        where TModule : ComponentInteractionModule<ButtonInteractionContext> => Components<ButtonInteractionContext, TModule>();

    /// <summary>Declares the text select menu handlers of <typeparamref name="TModule"/>.</summary>
    /// <typeparam name="TModule">A select menu module; its services arrive through its constructor.</typeparam>
    public DiscordBotModules SelectMenus<TModule>()
        where TModule : ComponentInteractionModule<StringMenuInteractionContext> => Components<StringMenuInteractionContext, TModule>();

    /// <summary>Declares the user select menu handlers of <typeparamref name="TModule"/>.</summary>
    /// <typeparam name="TModule">A user select menu module; its services arrive through its constructor.</typeparam>
    public DiscordBotModules UserMenus<TModule>()
        where TModule : ComponentInteractionModule<UserMenuInteractionContext> => Components<UserMenuInteractionContext, TModule>();

    /// <summary>Declares the role select menu handlers of <typeparamref name="TModule"/>.</summary>
    /// <typeparam name="TModule">A role select menu module; its services arrive through its constructor.</typeparam>
    public DiscordBotModules RoleMenus<TModule>()
        where TModule : ComponentInteractionModule<RoleMenuInteractionContext> => Components<RoleMenuInteractionContext, TModule>();

    /// <summary>Declares the user and role select menu handlers of <typeparamref name="TModule"/>.</summary>
    /// <typeparam name="TModule">A user and role select menu module; its services arrive through its constructor.</typeparam>
    public DiscordBotModules MentionableMenus<TModule>()
        where TModule : ComponentInteractionModule<MentionableMenuInteractionContext> => Components<MentionableMenuInteractionContext, TModule>();

    /// <summary>Declares the channel select menu handlers of <typeparamref name="TModule"/>.</summary>
    /// <typeparam name="TModule">A channel select menu module; its services arrive through its constructor.</typeparam>
    public DiscordBotModules ChannelMenus<TModule>()
        where TModule : ComponentInteractionModule<ChannelMenuInteractionContext> => Components<ChannelMenuInteractionContext, TModule>();

    /// <summary>Declares the modal handlers of <typeparamref name="TModule"/>.</summary>
    /// <typeparam name="TModule">A modal module; its services arrive through its constructor.</typeparam>
    public DiscordBotModules Modals<TModule>()
        where TModule : ComponentInteractionModule<ModalInteractionContext> => Components<ModalInteractionContext, TModule>();

    internal void DeclareIn(IServiceProvider services)
    {
        foreach (var declaration in _declarations)
        {
            declaration(services);
        }
    }

    private DiscordBotModules Components<TContext, TModule>()
        where TContext : IComponentInteractionContext
    {
        _declarations.Add(services => services.GetRequiredService<ComponentInteractionService<TContext>>().AddModule<TModule>());
        return this;
    }
}
