using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Tropascape.WinForms.Components;

/// <summary>
/// Colors and styles taken from the web app's Tailwind tokens in index.html and the page components.
/// Derived shades are blends of those tokens, so the desktop app keeps the same palette.
/// </summary>
public static class Theme
{
    public const string FontName = "Segoe UI";

    // Web type scale (Tailwind sizes converted to points for WinForms, 1pt = 4/3 px)
    public const float TextXs = 9f;       // text-xs (12px)
    public const float TextSm = 10.5f;    // text-sm (14px)
    public const float TextBase = 12f;    // text-base (16px)
    public const float Text3xl = 22.5f;   // text-3xl (30px)
    public const float Text4xl = 27f;     // text-4xl (36px)

    // Web radii and control heights (ui.js CLASSES)
    public const int RadiusCard = 12;     // rounded-xl
    public const int RadiusControl = 6;   // rounded-md: inputs and secondary buttons
    public const int InputHeight = 44;    // px-4 py-3
    public const int ButtonHeight = 52;   // login primary button, py-3.5
    public const int LoginColumnWidth = 448; // web max-w-md

    // Tokens from index.html
    public static readonly Color Sand = ColorTranslator.FromHtml("#F5E9D4");
    public static readonly Color Parchment = ColorTranslator.FromHtml("#F6F0E4");
    public static readonly Color Cream = ColorTranslator.FromHtml("#FAF6EF");
    public static readonly Color Ink = ColorTranslator.FromHtml("#4A2C20");
    public static readonly Color Clay = ColorTranslator.FromHtml("#B94A2F");
    public static readonly Color ClaySoft = ColorTranslator.FromHtml("#C0704F");
    public static readonly Color ClayLink = ColorTranslator.FromHtml("#C04A2E");
    public static readonly Color Muted = ColorTranslator.FromHtml("#7A6F68");
    public static readonly Color Sun = ColorTranslator.FromHtml("#D9A441");
    public static readonly Color Sage = ColorTranslator.FromHtml("#6B8A7A");
    public static readonly Color Teal = ColorTranslator.FromHtml("#2F5E56");
    public static readonly Color Danger = ColorTranslator.FromHtml("#B91C1C");
    public static readonly Color PdfRed = ColorTranslator.FromHtml("#F40F02");     // pdf-red: PDF export button
    public static readonly Color ExcelGreen = ColorTranslator.FromHtml("#1D6F42"); // excel-green: Excel export button

    // Derived from the web classes (bg-white, border-gray-200, border-gray-300, hover states)
    public static readonly Color White = Color.White;
    public static readonly Color Border = ColorTranslator.FromHtml("#E5E7EB");
    public static readonly Color BorderStrong = ColorTranslator.FromHtml("#D1D5DB");
    public static readonly Color ClayHover = ColorTranslator.FromHtml("#A3422A");
    public static readonly Color ClayPressed = ColorTranslator.FromHtml("#8F3A24");
    public static readonly Color SidebarHover = ColorTranslator.FromHtml("#533724");
    public static readonly Color SidebarMuted = ColorTranslator.FromHtml("#B19D8C");

    public static Font Body(float size = 10f, FontStyle style = FontStyle.Regular)
    {
        return new Font(FontName, size, style);
    }

    /// <summary>Blends a color over white. amount 1 is the full color, 0 is white.</summary>
    public static Color Tint(Color color, float amount)
    {
        int Mix(int channel) => (int)Math.Round(channel * amount + 255 * (1 - amount));
        return Color.FromArgb(255, Mix(color.R), Mix(color.G), Mix(color.B));
    }

    /// <summary>Rounded rectangle path, used for cards, pills, and input frames.</summary>
    public static GraphicsPath RoundedPath(Rectangle rect, int radius)
    {
        int d = Math.Max(1, radius * 2);
        GraphicsPath path = new();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Primary action button: clay fill, cream text (web btnPrimary).</summary>
    public static void StylePrimary(Button button)
    {
        ApplyButton(button, Clay, ClayHover, ClayPressed, Cream, Clay, 0);
    }

    /// <summary>Secondary button: white fill, gray border, ink text (web btnSecondary).</summary>
    public static void StyleSecondary(Button button)
    {
        ApplyButton(button, White, Sand, Tint(Sand, 0.8f), Ink, BorderStrong, 1);
    }

    /// <summary>Danger button: white fill with a red border and text.</summary>
    public static void StyleDanger(Button button)
    {
        ApplyButton(button, White, Tint(Danger, 0.08f), Tint(Danger, 0.15f), Danger, Danger, 1);
    }

    /// <summary>Solid export button (web bg-pdf-red / bg-excel-green): solid fill, white text, hover at 90% opacity.</summary>
    public static void StyleSolid(Button button, Color fill)
    {
        ApplyButton(button, fill, Tint(fill, 0.9f), Tint(fill, 0.8f), White, fill, 0);
    }

    /// <summary>Sidebar item. Active items use the clay fill, like the web sidebar.</summary>
    public static void StyleNav(Button button, bool active)
    {
        if (active)
        {
            ApplyButton(button, Clay, Clay, ClayPressed, White, Clay, 0);
        }
        else
        {
            ApplyButton(button, Ink, SidebarHover, SidebarHover, Sand, Ink, 0);
        }

        button.TextAlign = ContentAlignment.MiddleLeft;
        button.Padding = new Padding(16, 0, 0, 0);
        button.Font = Body(10.5f, active ? FontStyle.Bold : FontStyle.Regular);
    }

    /// <summary>Log out style on the dark sidebar.</summary>
    public static void StyleDarkSecondary(Button button)
    {
        ApplyButton(button, Ink, SidebarHover, SidebarHover, Sand, Tint(Sand, 0.35f), 1);
        button.TextAlign = ContentAlignment.MiddleLeft;
        button.Padding = new Padding(16, 0, 0, 0);
        button.Font = Body(10f);
    }

    /// <summary>Rounds a button's corners (web rounded-md and rounded-lg buttons).</summary>
    public static void Round(Button button, int radius = 8)
    {
        void Apply()
        {
            if (button.Width <= 0 || button.Height <= 0)
            {
                return;
            }

            using GraphicsPath path = RoundedPath(new Rectangle(0, 0, button.Width, button.Height), radius);
            button.Region = new Region(path);
        }

        button.SizeChanged += (_, _) => Apply();
        Apply();
    }

    /// <summary>Kept for existing callers. Same as StylePrimary.</summary>
    public static void StyleButton(Button button) => StylePrimary(button);

    private static void ApplyButton(Button button, Color back, Color hover, Color pressed, Color fore, Color border, int borderSize)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = borderSize;
        button.Font = Body(10f, FontStyle.Bold);
        button.Padding = new Padding(12, 0, 12, 0);
        button.UseVisualStyleBackColor = false;

        // Web look (btnPrimary and btnSecondary): a disabled button is faded to half strength, has no hover color,
        // and shows a not-allowed cursor. Applied to every button, so no screen needs its own rule.
        void Paint()
        {
            bool on = button.Enabled;
            button.BackColor = on ? back : Tint(back, 0.5f);
            button.ForeColor = on ? fore : Tint(fore, 0.5f);
            button.FlatAppearance.BorderColor = on ? border : Tint(border, 0.5f);
            button.FlatAppearance.MouseOverBackColor = on ? hover : back;
            button.FlatAppearance.MouseDownBackColor = on ? pressed : back;
            button.Cursor = on ? Cursors.Hand : Cursors.No;
        }

        button.EnabledChanged += (_, _) => Paint();
        Paint();
    }

    /// <summary>Text box style: no native border (the InputFrame draws it), white fill, ink text.</summary>
    public static void StyleInput(TextBox textBox)
    {
        textBox.BorderStyle = BorderStyle.None;
        textBox.BackColor = White;
        textBox.ForeColor = Ink;
        textBox.Font = Body(11f);
    }

    /// <summary>Status pill colors. Tones: teal, sage, sun, danger, muted.</summary>
    public static (Color Fore, Color Back) PillColors(string tone)
    {
        return tone.ToLowerInvariant() switch
        {
            "teal" => (Teal, Tint(Teal, 0.14f)),
            "sage" => (Teal, Tint(Sage, 0.35f)),
            "sun" => (Ink, Tint(Sun, 0.35f)),
            "danger" => (Danger, Tint(Danger, 0.12f)),
            _ => (Muted, Sand),
        };
    }

    /// <summary>The one table style used across the app (web table: sand header, white rows, gray dividers).</summary>
    public static void StyleGrid(DataGridView grid)
    {
        grid.BackgroundColor = White;
        grid.BorderStyle = BorderStyle.None;
        grid.GridColor = Border;
        grid.EnableHeadersVisualStyles = false;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.RowHeadersVisible = false;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.ReadOnly = true;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = false;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.RowTemplate.Height = 40;
        grid.ColumnHeadersHeight = 42;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;

        grid.ColumnHeadersDefaultCellStyle.BackColor = Sand; // web table header: bg-sand
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Muted;
        grid.ColumnHeadersDefaultCellStyle.Font = Body(9f, FontStyle.Bold);
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(12, 0, 12, 0);

        grid.DefaultCellStyle.BackColor = White;
        grid.DefaultCellStyle.ForeColor = Ink;
        grid.DefaultCellStyle.SelectionBackColor = Tint(Sand, 0.6f);
        grid.DefaultCellStyle.SelectionForeColor = Ink;
        grid.DefaultCellStyle.Font = Body(10f);
        grid.DefaultCellStyle.Padding = new Padding(12, 0, 12, 0);

        grid.AlternatingRowsDefaultCellStyle.BackColor = Cream;
        grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = Tint(Sand, 0.6f);
        grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = Ink;
    }
}
