using System.Drawing;
using System.Windows.Forms;

namespace Tropascape.WinForms.Components;

/// <summary>
/// Horizontal KPI card (web stat card): optional icon on the left, muted title, and a large bold count on the right.
/// </summary>
public sealed class KpiCard : Card
{
    private const int IconSize = 16;
    private const int IconAreaWidth = 24; // 16 px icon + 8 px gap, as the web's gap-2

    private readonly Label _value;

    public KpiCard(string title, string value, Action<Graphics, Rectangle, Color>? icon = null)
    {
        Radius = 10;
        Padding = new Padding(16, 12, 16, 12); // web !p-4, trimmed vertically to fit the 76 px strip

        Label titleLabel = new()
        {
            Dock = DockStyle.Fill,
            Text = title,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = Theme.Body(10.5f),
            ForeColor = Theme.Muted,
            BackColor = Theme.White,
        };

        _value = new Label
        {
            Dock = DockStyle.Right,
            AutoSize = false,
            Width = 110,
            Text = value,
            TextAlign = ContentAlignment.MiddleRight,
            Font = Theme.Body(Theme.Text3xl, FontStyle.Bold), // web text-3xl
            ForeColor = Theme.Ink,
            BackColor = Theme.White,
        };

        // Fill first, then the edges. The last-added control docks first, so the icon goes on the far left.
        Controls.Add(titleLabel);
        Controls.Add(_value);

        if (icon is not null)
        {
            Panel iconPanel = new()
            {
                Dock = DockStyle.Left,
                Width = IconAreaWidth,
                BackColor = Theme.White,
            };

            iconPanel.Paint += (_, e) =>
            {
                Rectangle rect = new(0, (iconPanel.Height - IconSize) / 2, IconSize, IconSize);
                icon(e.Graphics, rect, Theme.Ink); // web text-ink
            };

            Controls.Add(iconPanel);
        }
    }

    /// <summary>Sets the count shown on the right. Use a danger color for alert counts.</summary>
    public void SetValue(string value, bool alert = false)
    {
        _value.Text = value;
        _value.ForeColor = alert ? Theme.Danger : Theme.Ink;
    }
}
