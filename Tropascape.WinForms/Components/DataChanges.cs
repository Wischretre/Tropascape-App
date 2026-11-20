namespace Tropascape.WinForms.Components;

/// <summary>
/// Announces that a write has committed, so MainForm can refresh the cached screens that show related figures.
/// Views call Raise() after a successful write. Handlers run on the UI thread.
/// </summary>
public static class DataChanges
{
    /// <summary>Raised after any successful write on any screen.</summary>
    public static event Action? Changed;

    public static void Raise() => Changed?.Invoke();
}
