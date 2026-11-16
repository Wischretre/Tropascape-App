namespace Tropascape.Data;

/// <summary>
/// A database failure with a message that is safe to show to the user.
/// </summary>
public sealed class DataAccessException : Exception
{
    public DataAccessException(string message)
        : base(message)
    {
    }

    public DataAccessException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
