namespace BdeDev.Ownership;

/// <summary>
/// A save touched a row the caller does not own, or one under a parent the caller cannot see.
/// <see cref="OwnedRowNotFoundHandler"/> answers it as 404, exactly like a missing row, so a
/// response never reveals that another caller's row exists.
/// </summary>
public sealed class OwnedRowNotFoundException : Exception
{
    /// <summary>Creates the exception with the default message.</summary>
    public OwnedRowNotFoundException()
    {
    }

    /// <summary>Creates the exception with a message for logs; it never reaches the response.</summary>
    /// <param name="message">What was refused.</param>
    public OwnedRowNotFoundException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message for logs and the exception that caused it.</summary>
    /// <param name="message">What was refused.</param>
    /// <param name="innerException">The cause.</param>
    public OwnedRowNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
