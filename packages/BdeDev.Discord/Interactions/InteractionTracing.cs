using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NetCord;
using NetCord.Rest;
using NetCord.Services;
using NetCord.Services.ApplicationCommands;
using NetCord.Services.ComponentInteractions;

namespace BdeDev.Discord.Interactions;

internal sealed partial class InteractionTracing(
    Redactor redactor,
    OpenInteractions openInteractions,
    TimeProvider clock,
    ILogger<InteractionTracing> logger)
{
    public const string SourceName = "BdeDev.Discord";

    public static readonly ActivitySource Source = new(SourceName);

    public void Open(Interaction interaction, char? customIdSeparator)
    {
        var name = InteractionIdentity.NameOf(interaction, customIdSeparator);
        Activity.Current = null;
        var span = Source.StartActivity(ActivityKind.Server, tags: InteractionIdentity.TagsOf(interaction), name: name)
            ?? new Activity(name).Start();
        openInteractions.Add(interaction.Id, new OpenInteraction(span, redactor.For(interaction), clock));
    }

    public async ValueTask CloseAsync(Interaction interaction, IExecutionResult result)
    {
        if (!openInteractions.TryGet(interaction.Id, out var open))
        {
            throw new InvalidOperationException($"Interaction {interaction.Id} finished without a span: its pre-execution handler never ran.");
        }

        try
        {
            Activity.Current = open.Span;
            if (result is PreconditionFailResult refusal and not IExceptionResult)
            {
                open.Span.SetTag("discord.interaction.refused", refusal.GetType().Name);
                await AnswerAsync(interaction, open, refusal.Message);
            }
            else if (result is IFailResult failure)
            {
                var unrecorded = Report(interaction, open, failure);
                await AnswerAsync(interaction, open, $"Something went wrong while handling that. Reference: {open.Span.TraceId}");
                unrecorded?.WriteTo(
                    logger,
                    LogLevel.Error,
                    "The failure of interaction {InteractionId} could not be recorded",
                    $"The failure of interaction {interaction.Id} could not be recorded",
                    new KeyValuePair<string, object?>("InteractionId", interaction.Id));
            }
        }
        finally
        {
            openInteractions.Close(interaction.Id, open);
        }
    }

    private FailureAccount? Report(Interaction interaction, OpenInteraction open, IFailResult failure)
    {
        try
        {
            Record(interaction, open, failure);
            return null;
        }
        catch (Exception exception)
        {
            return new FailureAccount(exception, open.Redactor);
        }
    }

    private void Record(Interaction interaction, OpenInteraction open, IFailResult failure)
    {
        var kind = InteractionIdentity.KindOf(interaction);
        if (ExceptionBehind(failure) is not { } exception)
        {
            var refusal = failure.GetType().Name;
            open.Span.SetStatus(ActivityStatusCode.Error, refusal);
            LogRefused(logger, kind, interaction.Id, refusal);
            return;
        }

        var account = new FailureAccount(exception, open.Redactor);
        open.Span.SetStatus(ActivityStatusCode.Error, account.ExceptionType);
        open.Span.AddEvent(account.AsEvent());
        account.WriteTo(
            logger,
            LogLevel.Error,
            "The {Kind} interaction {InteractionId} failed",
            $"The {kind} interaction {interaction.Id} failed",
            new("Kind", kind),
            new("InteractionId", interaction.Id));
    }

    private static Exception? ExceptionBehind(IFailResult failure) => failure switch
    {
        IExceptionResult thrown => thrown.Exception,
        SlashCommandTypeReaderExceptionResult unreadable => unreadable.Exception,
        ComponentInteractionTypeReaderExceptionResult unreadable => unreadable.Exception,
        _ => null,
    };

    private async Task AnswerAsync(Interaction interaction, OpenInteraction open, string sentence)
    {
        if (interaction is AutocompleteInteraction)
        {
            return;
        }

        var reply = new InteractionMessageProperties
        {
            Content = sentence,
            Flags = MessageFlags.Ephemeral,
        };

        try
        {
            if (open.IsAcknowledged)
            {
                await interaction.SendFollowupMessageAsync(reply);
            }
            else
            {
                await interaction.SendResponseAsync(InteractionCallback.Message(reply));
            }
        }
        catch (Exception refused)
        {
            new FailureAccount(refused, open.Redactor).WriteTo(
                logger,
                LogLevel.Warning,
                "The reply to interaction {InteractionId} did not reach Discord",
                $"The reply to interaction {interaction.Id} did not reach Discord",
                new KeyValuePair<string, object?>("InteractionId", interaction.Id));
        }
    }

    [LoggerMessage(LogLevel.Warning, "The {Kind} interaction {InteractionId} was refused before its handler ran: {Refusal}")]
    private static partial void LogRefused(ILogger logger, string kind, ulong interactionId, string refusal);
}
