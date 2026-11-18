namespace Tropascape.Services;

/// <summary>
/// A service failure with a message that is safe to show to the user. WinForms catches this type,
/// so it never needs to reference Tropascape.Data.
/// </summary>
public sealed class ServiceException : Exception
{
    public ServiceException(string message)
        : base(message)
    {
    }
}
