namespace BdeDev.Discord.Interactions;

internal sealed class AllowedExceptionMessages
{
    private readonly HashSet<Type> _types = [];

    public void Allow(Type exceptionType)
    {
        if (exceptionType.IsAssignableTo(typeof(AggregateException)))
        {
            throw new ArgumentException($"The message of {exceptionType} repeats the messages of its causes; allow the types of its causes instead.", nameof(exceptionType));
        }

        _types.Add(exceptionType);
    }

    public bool Includes(Exception exception) => _types.Contains(exception.GetType());
}
