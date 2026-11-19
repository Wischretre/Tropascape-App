using Tropascape.Domain.Models;

namespace Tropascape.Services;

/// <summary>
/// Holds the current user session in memory only. Nothing is written to disk.
/// </summary>
public sealed class SessionService
{
    private UserSession? _current;

    public UserSession? Current => _current;

    public bool IsSignedIn => _current is not null;

    public void Start(UserSession session)
    {
        _current = session;
    }

    public void Clear()
    {
        _current = null;
    }
}
