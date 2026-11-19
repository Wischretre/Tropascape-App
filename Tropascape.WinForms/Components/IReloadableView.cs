namespace Tropascape.WinForms.Components;

/// <summary>
/// A primary screen that can refresh its data in place. MainForm keeps such screens alive between sidebar clicks
/// and calls ReloadAsync when they are shown again, so the data is fresh without rebuilding the screen.
/// ReloadAsync must handle its own errors and show them on the screen.
/// </summary>
public interface IReloadableView
{
    Task ReloadAsync();
}
