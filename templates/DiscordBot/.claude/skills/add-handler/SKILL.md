---
name: add-handler
description: Add a slash command, button, select menu or modal to this Discord bot, end to end, from the module class through its declaration to its tests. Use when asked to add or change something people can type, press, pick or submit in Discord.
---

# Add a handler

A handler is one method on a module class in `src/DiscordBotTemplate/Features/<Area>/`, one line in `src/DiscordBotTemplate/Program.cs`, and a test. The existing area is the reference: `src/DiscordBotTemplate/Features/Ping/PingCommand.cs` for a command, `src/DiscordBotTemplate/Features/Ping/PingButton.cs` for a button that edits its message, `src/DiscordBotTemplate/Features/Ping/PingMessage.cs` for what they share. Read `AGENTS.md` first for the conventions; this page is the recipe.

Names below in angle brackets are yours to choose: `<Area>` is the folder (`Reminders`), `<Name>` is what the handler does (`Remind`), `<name>` is the same in lower-case kebab-case (`remind`).

## Create the command

Create `src/DiscordBotTemplate/Features/<Area>/<Name>Command.cs`:

```csharp
using NetCord.Services.ApplicationCommands;

namespace DiscordBotTemplate.Features.<Area>;

public sealed class <Name>Command : ApplicationCommandModule<ApplicationCommandContext>
{
    [SlashCommand("<name>", "<one line people read in Discord's command list>")]
    public static string Run([SlashCommandParameter(Description = "<what to type>")] string text) => $"You said {text}.";
}
```

- What the method returns is the answer: a `string`, an `InteractionMessageProperties` for a message with buttons, or an `InteractionCallbackProperties` for anything else.
- A parameter is an option of the command, named after the parameter. A type other than `string`, such as `int`, `bool` or `User`, makes Discord offer the matching picker.
- A handler that needs the person or the channel is an instance method and reads `Context.User` or `Context.Channel`.
- A service arrives through the module's constructor: `public sealed class <Name>Command(<Service> service) : ApplicationCommandModule<ApplicationCommandContext>`, registered in `src/DiscordBotTemplate/Program.cs` with `builder.Services.AddSingleton<<Service>>();`.
- A new `<Area>` folder is a new namespace: add `global using DiscordBotTemplate.Features.<Area>;` to `src/DiscordBotTemplate/GlobalUsings.cs`, in sorted position. Add it to `tests/DiscordBotTemplate.Tests/GlobalUsings.cs` only together with the first test that names one of its types, because an unused using fails the build.

## Create the button

A button needs two things: a message that shows it, and a handler for its custom id. Create `src/DiscordBotTemplate/Features/<Area>/<Name>Button.cs`:

```csharp
using NetCord.Rest;
using NetCord.Services.ComponentInteractions;

namespace DiscordBotTemplate.Features.<Area>;

public sealed class <Name>Button : ComponentInteractionModule<ButtonInteractionContext>
{
    public const string Id = "<name>";

    [ComponentInteraction(Id)]
    public static InteractionCallbackProperties Press(int number) =>
        InteractionCallback.ModifyMessage(message => message.Content = $"Number {number} it is.");
}
```

The message shows it with `new ButtonProperties($"{<Name>Button.Id}:{number}", "<label>", ButtonStyle.Primary)` inside an `ActionRowProperties`, as `src/DiscordBotTemplate/Features/Ping/PingMessage.cs` does.

- What follows each colon in the custom id becomes the next parameter of the method, so its type has to be able to read it.
- `InteractionCallback.ModifyMessage` changes the message the button sits on. Returning a `string` answers with a new message instead.

## The other kinds

Each follows the button's shape with its own base class and its own line in `AddDiscordBot`:

| What people do | Base class | Declared with |
|---|---|---|
| pick from a text menu | `ComponentInteractionModule<StringMenuInteractionContext>`, the picks in `Context.SelectedValues` | `.SelectMenus<T>()` |
| pick a user, a role, either, or a channel | the same with `UserMenuInteractionContext`, `RoleMenuInteractionContext`, `MentionableMenuInteractionContext` or `ChannelMenuInteractionContext` | `.UserMenus<T>()`, `.RoleMenus<T>()`, `.MentionableMenus<T>()`, `.ChannelMenus<T>()` |
| submit a modal | `ComponentInteractionModule<ModalInteractionContext>`, the inputs in `Context.Components` | `.Modals<T>()` |

## When it takes longer than three seconds

Answer with a deferral, do the work, then edit the answer in:

```csharp
    [SlashCommand("<name>", "<one line>")]
    public async Task RunAsync()
    {
        await RespondAsync(InteractionCallback.DeferredMessage());
        var answer = await service.WorkAsync();
        await ModifyResponseAsync(message => message.Content = answer);
    }
```

This one needs `using NetCord.Rest;`. The person sees that the bot is thinking until the edit arrives.

## Declare it

Add the module to the `AddDiscordBot` call in `src/DiscordBotTemplate/Program.cs`, one line for each class:

```csharp
builder.AddDiscordBot(bot => bot
    .Commands<PingCommand>()
    .Commands<<Name>Command>()
    .Buttons<PingButton>()
    .Buttons<<Name>Button>());
```

Add no tracing, no `catch` that answers the person and no command registration: the package does all three. Let an exception escape.

## Test it

Create `tests/DiscordBotTemplate.Tests/Features/<Area>/<Name>Tests.cs`. A test does what a person would and reads what they would see:

```csharp
namespace DiscordBotTemplate.Tests.Features.<Area>;

[Collection(BotHost.Name)]
public sealed class <Name>Tests(BotFixture bot)
{
    [Fact]
    public async Task TheCommandAnswersWithWhatWasTyped()
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal) { ["text"] = "hello" };

        var answer = await bot.Discord.AnswerToAsync(await bot.Discord.SlashCommandAsync("<name>", options));

        Assert.Equal("You said hello.", answer.Text);
    }

    [Fact]
    public async Task TheButtonChangesTheMessage()
    {
        var answer = await bot.Discord.AnswerToAsync(await bot.Discord.ButtonAsync("<name>:7"));

        Assert.Equal("Number 7 it is.", answer.Text);
    }
}
```

- Press a button the way a person does where you can: read its custom id from the message that shows it, `Assert.Single(answer.Components).CustomId`, as `tests/DiscordBotTemplate.Tests/Features/Ping/PingTests.cs` does. That proves the message and the handler agree.
- A module missing from `AddDiscordBot` fails its test with the sentence people get when something goes wrong.
- `SelectMenuAsync`, `UserMenuAsync`, `RoleMenuAsync`, `MentionableMenuAsync`, `ChannelMenuAsync` and `ModalAsync` on `bot.Discord` drive the other kinds.

## Prove it

From the repository root, in this order, and fix what each reports before moving on:

```bash
dotnet build                          # warnings are errors
dotnet format --verify-no-changes
dotnet test --solution DiscordBotTemplate.slnx
```

The build and `dotnet format` are the authority on style: when they reject the new code, change the code to what they ask for.
