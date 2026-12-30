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
    public static string Run([SlashCommandParameter(Description = "<what to type>")] string text) => $"Noted, {text.Length} characters.";
}
```

- What the method returns is the answer: a `string`, an `InteractionMessageProperties` for a message with buttons, or an `InteractionCallbackProperties` for anything else.
- Discord has limits, and one command outside them has the bot's whole command list refused, so every new command is missing. A command's or an option's name is 1 to 32 characters: lower-case letters, digits, hyphens and underscores, no spaces. A description is 1 to 100 characters. The tests hold you to these: `FakeDiscord` refuses the same list.
- Everyone in the channel sees the answer. One that repeats what a person typed can ping people and shows it to all, so answer that person alone: `InteractionCallback.Message(new InteractionMessageProperties { Content = answer, Flags = MessageFlags.Ephemeral })`.
- A parameter is an option of the command, named after the parameter in snake case: `dueDate` becomes `due_date` in Discord and in a test's options. A type other than `string`, such as `int`, `bool` or `User`, makes Discord offer the matching picker.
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
- A button that carries nothing has the bare id, `new ButtonProperties(<Name>Button.Id, ...)`, and its method takes no parameter.
- What a command and its button both show goes in one static class beside them, `<Name>Message.cs`, with a method for the text and one for the buttons.
- `InteractionCallback.ModifyMessage` changes the message the button sits on. What it does not set stays as it was: set `Components` to change the buttons, or to `[]` to remove them. A test sees only what the edit set, so an edit whose test reads the button from it sets `Components` again, as `src/DiscordBotTemplate/Features/Ping/PingButton.cs` does. Returning a `string` answers with a new message instead.

## The other kinds

Each follows the button's shape with its own base class and its own line in `AddDiscordBot`:

| What people do | Base class | Declared with |
|---|---|---|
| pick from a text menu | `ComponentInteractionModule<StringMenuInteractionContext>`, the picks in `Context.SelectedValues` | `.SelectMenus<T>()` |
| pick a user, a role, either, or a channel | the same with `UserMenuInteractionContext`, `RoleMenuInteractionContext`, `MentionableMenuInteractionContext` or `ChannelMenuInteractionContext` | `.UserMenus<T>()`, `.RoleMenus<T>()`, `.MentionableMenus<T>()`, `.ChannelMenus<T>()` |
| submit a modal | `ComponentInteractionModule<ModalInteractionContext>`, the inputs in `Context.Components` | `.Modals<T>()` |

### Open a modal

A command or a button opens a modal by returning it as its first answer, so never after a deferral:

```csharp
    [SlashCommand("<name>-form", "<one line>")]
    public static InteractionCallbackProperties Open() => InteractionCallback.Modal(
        new ModalProperties(<Name>Modal.Id, "<title, at most 45 characters>")
        {
            new LabelProperties("<label>", new TextInputProperties("text", TextInputStyle.Short)),
        });
```

Create `src/DiscordBotTemplate/Features/<Area>/<Name>Modal.cs` to read what was submitted:

```csharp
using NetCord;
using NetCord.Services.ComponentInteractions;

namespace DiscordBotTemplate.Features.<Area>;

public sealed class <Name>Modal : ComponentInteractionModule<ModalInteractionContext>
{
    public const string Id = "<name>-form";

    [ComponentInteraction(Id)]
    public string Submit()
    {
        var text = Context.Components.OfType<Label>().Select(label => label.Component).OfType<TextInput>().Single().Value;
        return $"Noted, {text.Length} characters.";
    }
}
```

### Send a select menu

A message carries a menu the way it carries buttons. The command goes in a command class like the first one on this page, with `using NetCord.Rest;` as well:

```csharp
    [SlashCommand("<name>-pick", "<one line>")]
    public static InteractionMessageProperties Ask() => new()
    {
        Content = "<question>",
        Components =
        [
            new StringMenuProperties(<Name>Menu.Id)
            {
                new StringMenuSelectOptionProperties("Today", "today"),
                new StringMenuSelectOptionProperties("Tomorrow", "tomorrow"),
            },
        ],
    };
```

Create `src/DiscordBotTemplate/Features/<Area>/<Name>Menu.cs` to answer the pick, which arrives as the option's second value:

```csharp
using NetCord.Rest;
using NetCord.Services.ComponentInteractions;

namespace DiscordBotTemplate.Features.<Area>;

public sealed class <Name>Menu : ComponentInteractionModule<StringMenuInteractionContext>
{
    public const string Id = "<name>-pick";

    [ComponentInteraction(Id)]
    public InteractionCallbackProperties Pick()
    {
        var picked = Context.SelectedValues[0];
        return InteractionCallback.ModifyMessage(message =>
        {
            message.Content = $"Picked {picked}.";
            message.Components = [];
        });
    }
}
```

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

        Assert.Equal("Noted, 5 characters.", answer.Text);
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
- `answer.Text` holds every word a person reads, button labels included, one line for each part. For a message with buttons, compare its start: `Assert.StartsWith("Pong.", answer.Text, StringComparison.Ordinal)`.
- `answer.Text` does not say whether the bot edited the message or sent a new one. Where that matters, keep what was sent, `var press = await bot.Discord.ButtonAsync(...)`, and after its answer check the callback's type, 7 for an edit and 4 for a new message: `Assert.Equal(7, (int?)JsonNode.Parse((await bot.Discord.AnswerToAsync(press)).Body)?["type"])`, with `using System.Text.Json.Nodes;`.
- For an answer that varies, such as a dice roll, check its shape with `Assert.Matches`; `Random.Shared` needs no wiring.
- A module missing from `AddDiscordBot` fails its test with the sentence people get when something goes wrong.
- A test that throws "Discord refuses the bot's commands" names the command and the limit it breaks.
- The other kinds are driven from `bot.Discord` in the same way, each with the custom id first. `SelectMenuAsync(id, "today")` takes the values picked and `ModalAsync(id, inputs)` what was typed; `UserMenuAsync(id)`, `RoleMenuAsync(id)`, `MentionableMenuAsync(id)` and `ChannelMenuAsync(id)` take the id alone.

A menu is read from the message that shows it, as a button is, and `answer.Text` holds its option labels too. A modal is read from the answer that opens it, and what was typed goes under the id of each input, `"text"` above:

```csharp
    [Fact]
    public async Task TheMenuAnswersWithThePick()
    {
        var ask = await bot.Discord.AnswerToAsync(await bot.Discord.SlashCommandAsync("<name>-pick"));

        var answer = await bot.Discord.AnswerToAsync(await bot.Discord.SelectMenuAsync(Assert.Single(ask.Components).CustomId, "today"));

        Assert.Equal("Picked today.", answer.Text);
    }

    [Fact]
    public async Task TheModalAnswersWithWhatWasTyped()
    {
        var inputs = new Dictionary<string, string>(StringComparer.Ordinal) { ["text"] = "hello" };

        var answer = await bot.Discord.AnswerToAsync(await bot.Discord.ModalAsync(<Name>Modal.Id, inputs));

        Assert.Equal("Noted, 5 characters.", answer.Text);
    }
```

## Prove it

From the repository root, in this order, and fix what each reports before moving on:

```bash
dotnet build                          # warnings are errors
dotnet format --verify-no-changes
dotnet test --solution DiscordBotTemplate.slnx
```

Judge `dotnet format` by its exit code: it may print `Warnings were encountered while loading the workspace` and still exit 0, and then there is nothing to fix. The build and `dotnet format` are the authority on style: when they reject the new code, change the code to what they ask for.

Then start it once for real, because the tests fake Discord. This needs the token and the server id, which only the person who runs the bot has, so without them say that this step is still to do. Follow "Running it" in `AGENTS.md`, and check three things: the log says how many application commands were registered and has no Error line, the new command is in Discord's list in that server, and using it gives the answer you expect.
