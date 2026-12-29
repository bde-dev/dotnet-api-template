using System.Diagnostics.CodeAnalysis;

namespace BdeDev.Discord.Interactions;

internal sealed class OpenInteractions
{
    private readonly Lock _gate = new();
    private readonly Dictionary<ulong, OpenInteraction> _open = [];
    private TaskCompletionSource? _noneLeft;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _open.Count;
            }
        }
    }

    public void Add(ulong interactionId, OpenInteraction open)
    {
        lock (_gate)
        {
            _open[interactionId] = open;
        }
    }

    public bool TryGet(ulong interactionId, [NotNullWhen(true)] out OpenInteraction? open)
    {
        lock (_gate)
        {
            return _open.TryGetValue(interactionId, out open);
        }
    }

    public void Close(ulong interactionId, OpenInteraction open)
    {
        open.Close();
        lock (_gate)
        {
            _open.Remove(interactionId);
            if (_open.Count == 0)
            {
                _noneLeft?.TrySetResult();
                _noneLeft = null;
            }
        }
    }

    public Task NoneLeftAsync()
    {
        lock (_gate)
        {
            if (_open.Count == 0)
            {
                return Task.CompletedTask;
            }

            _noneLeft ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _noneLeft.Task;
        }
    }
}
