using System.Diagnostics;

namespace BdeDev.Discord.Interactions;

internal sealed class OpenInteraction(Activity span, Redactor redactor, TimeProvider clock)
{
    private const string AcknowledgementLateTag = "discord.interaction.acknowledgement.late";
    private static readonly TimeSpan _acknowledgementDeadline = TimeSpan.FromSeconds(3);

    private readonly long _receivedAt = clock.GetTimestamp();
    private int _acknowledged;

    public Activity Span => span;

    public Redactor Redactor => redactor;

    public bool IsAcknowledged => Volatile.Read(ref _acknowledged) == 1;

    public void Acknowledge()
    {
        if (Interlocked.Exchange(ref _acknowledged, 1) == 1)
        {
            return;
        }

        var elapsed = clock.GetElapsedTime(_receivedAt);
        span.SetTag("discord.interaction.acknowledgement.duration", elapsed.TotalSeconds);
        span.SetTag(AcknowledgementLateTag, elapsed > _acknowledgementDeadline);
    }

    public void Close()
    {
        if (!IsAcknowledged && clock.GetElapsedTime(_receivedAt) > _acknowledgementDeadline)
        {
            span.SetTag(AcknowledgementLateTag, value: true);
        }

        span.Stop();
    }
}
