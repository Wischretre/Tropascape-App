using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Tropascape.WinForms.Components;

/// <summary>
/// A table with 10 rows per page, a "Showing X–Y of Z" label, and page buttons.
/// Matches the web tables: parchment header, 48px rows, two-line first column,
/// pill status badges, and a page bar with previous and next arrows.
/// </summary>
public sealed class PagedGrid : UserControl
{
    public const int RowsPerPage = 10;

    private readonly DataGridView _grid;
    private readonly Label _summary;
    private readonly FlowLayoutPanel _pageButtons;
    private readonly HashSet<string> _twoLineColumns = new(StringComparer.Ordinal);
    private readonly HashSet<string> _statusColumns = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<string, (Color Fore, Color Back)>> _statusRules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<string, Color>> _toneRules = new(StringComparer.Ordinal);
    private DataTable _source = new();
    private int _page = 1;
    private readonly HashSet<string> _hiddenColumns = new(StringComparer.Ordinal);
    private int _hoverRow = -1;

    public PagedGrid()
    {
        _grid = new DataGridView();
        _summary = new Label();
        _pageButtons = new FlowLayoutPanel();

        SuspendLayout();

        _grid.Dock = DockStyle.Fill;
        Theme.StyleGrid(_grid);

        // Column headers never take the Windows default blue highlight, on any screen
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = _grid.ColumnHeadersDefaultCellStyle.BackColor;
        _grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = _grid.ColumnHeadersDefaultCellStyle.ForeColor;
        _grid.RowTemplate.Height = 48;

        // Selected row: tinted clay band, ink text, and a thick clay bar on the left (the row header).
        _grid.DefaultCellStyle.SelectionBackColor = Theme.Tint(Theme.Clay, 0.82f);
        _grid.DefaultCellStyle.SelectionForeColor = Theme.Ink;

        // Alternating rows must use the same selected-row color. Theme.StyleGrid sets a different one,
        // which made every other selected row look like a different highlight.
        _grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = _grid.DefaultCellStyle.SelectionBackColor;
        _grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = Theme.Ink;
        _grid.RowHeadersVisible = true;
        _grid.RowHeadersWidth = 6;
        _grid.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        _grid.RowHeadersDefaultCellStyle.BackColor = Theme.White;
        _grid.RowHeadersDefaultCellStyle.SelectionBackColor = Theme.Clay;
        _grid.RowHeadersDefaultCellStyle.SelectionForeColor = Theme.Clay;
        _grid.CellPainting += Grid_CellPainting;
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0)
            {
                RowActivated?.Invoke(this, EventArgs.Empty);
            }
        };
        _grid.CellMouseEnter += (_, e) => SetHover(e.RowIndex);
        _grid.SelectionChanged += (_, _) => SelectionChanged?.Invoke(this, EventArgs.Empty);
        _grid.CellMouseLeave += (_, _) => SetHover(-1);
        _grid.MouseLeave += (_, _) => SetHover(-1);

        Panel bottomBar = new()
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            BackColor = Theme.White,
            Padding = new Padding(20, 14, 20, 14),
        };

        _summary.AutoSize = true;
        _summary.Dock = DockStyle.Left;
        _summary.TextAlign = ContentAlignment.MiddleLeft;
        _summary.ForeColor = Theme.Muted;
        _summary.Font = Theme.Body(9.5f);

        _pageButtons.Dock = DockStyle.Right;
        _pageButtons.AutoSize = true;
        _pageButtons.FlowDirection = FlowDirection.LeftToRight;
        _pageButtons.WrapContents = false;
        _pageButtons.BackColor = Theme.White;

        bottomBar.Controls.Add(_pageButtons);
        bottomBar.Controls.Add(_summary);

        Controls.Add(_grid);
        Controls.Add(bottomBar);
        BackColor = Theme.White;

        ResumeLayout(performLayout: true);
    }

    /// <summary>Rows per page. 10 by default, as on the web tables; a popup can set its own (the View All Employees list uses 5).</summary>
    public int PageSize { get; set; } = RowsPerPage;

    /// <summary>Column whose cells show two lines: "Title\nSubtitle" (first line ink, second muted).</summary>
    public void MarkTwoLineColumn(string columnName) => _twoLineColumns.Add(columnName);

    /// <summary>Column whose cells show a pill badge. The tone is chosen from the text.</summary>
    public void MarkStatusColumn(string columnName) => _statusColumns.Add(columnName);

    /// <summary>Status column with its own pill colors, chosen from the cell text (for screens with their own vocabulary).</summary>
    public void MarkStatusColumn(string columnName, Func<string, (Color Fore, Color Back)> colorsFor)
    {
        _statusColumns.Add(columnName);
        _statusRules[columnName] = colorsFor;
    }

    /// <summary>Column whose text color is chosen from its value, for example teal for a match and red for a difference.</summary>
    public void MarkToneColumn(string columnName, Func<string, Color> colorFor) => _toneRules[columnName] = colorFor;

    /// <summary>Raised when a data row is double-clicked. Read the row with SelectedRow.</summary>
    public event EventHandler? RowActivated;

    /// <summary>Raised when the selected row changes (clicks, sorting, or page changes).</summary>
    public event EventHandler? SelectionChanged;
    /// <summary>The current row (its data stays available even when a column is hidden), or null when empty.</summary>
    public DataRow? SelectedRow => (_grid.CurrentRow?.DataBoundItem as DataRowView)?.Row;

    /// <summary>Hides an internal column such as an id. The value stays in the row.</summary>
    public void HideColumn(string columnName) => _hiddenColumns.Add(columnName);

    /// <summary>Replaces the rows shown. Starts again on page 1.</summary>
    public void SetData(DataTable data)
    {
        _source = data;
        _page = 1;
        Render();
    }

    private int PageCount => Math.Max(1, (int)Math.Ceiling(_source.Rows.Count / (double)PageSize));

    private void SetHover(int rowIndex)
    {
        if (rowIndex == _hoverRow)
        {
            return;
        }

        if (_hoverRow >= 0 && _hoverRow < _grid.Rows.Count)
        {
            _grid.Rows[_hoverRow].DefaultCellStyle.BackColor = Color.Empty;
        }

        _hoverRow = rowIndex;

        if (_hoverRow >= 0 && _hoverRow < _grid.Rows.Count)
        {
            _grid.Rows[_hoverRow].DefaultCellStyle.BackColor = Theme.Tint(Theme.Sand, 0.35f);
        }
    }

    private void Grid_CellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        string columnName = _grid.Columns[e.ColumnIndex].Name;
        bool twoLine = _twoLineColumns.Contains(columnName);
        bool status = _statusColumns.Contains(columnName);
        bool tone = _toneRules.TryGetValue(columnName, out Func<string, Color>? toneFor);
        if (!twoLine && !status && !tone)
        {
            return;
        }

        e.PaintBackground(e.ClipBounds, true);
        string text = e.Value?.ToString() ?? string.Empty;
        Rectangle bounds = e.CellBounds;
        e.Graphics!.SmoothingMode = SmoothingMode.AntiAlias;

        if (tone)
        {
            using Font toneFont = Theme.Body(10f, FontStyle.Bold);
            Rectangle toneRect = new(bounds.X + 12, bounds.Y, bounds.Width - 24, bounds.Height);
            TextRenderer.DrawText(e.Graphics, text, toneFont, toneRect, toneFor!(text),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
        else if (status)
        {
            (Color pillFore, Color pillBack) = _statusRules.TryGetValue(columnName, out Func<string, (Color Fore, Color Back)>? rule)
                ? rule(text)
                : StatusColors(text);
            PaintPill(e.Graphics, bounds, text, pillFore, pillBack);
        }
        else
        {
            string[] lines = text.Split('\n');
            using Font first = Theme.Body(10.5f, FontStyle.Bold);
            using Font second = Theme.Body(9.5f);
            int lineHeight = 20;
            int top = bounds.Y + (bounds.Height - lineHeight * 2) / 2;
            Rectangle firstRect = new(bounds.X + 12, top, bounds.Width - 24, lineHeight);
            Rectangle secondRect = new(bounds.X + 12, top + lineHeight, bounds.Width - 24, lineHeight);

            TextRenderer.DrawText(e.Graphics, lines[0], first, firstRect, Theme.Ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            if (lines.Length > 1)
            {
                TextRenderer.DrawText(e.Graphics, lines[1], second, secondRect, Theme.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }
        }

        // Bottom divider, like the web table rows
        using Pen divider = new(Theme.Border);
        e.Graphics.DrawLine(divider, bounds.Left, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1);
        e.Handled = true;
    }

    /// <summary>Picks the pill colors from the status text, in the web app's vocabulary.</summary>
    private static (Color Fore, Color Back) StatusColors(string text)
    {
        string t = text.Trim().ToLowerInvariant();
        return t switch
        {
            "available" or "active" or "usable" or "finalized" or "completed" or "done" or "approved" => (Theme.Teal, Theme.Tint(Theme.Sage, 0.35f)),
            "low stock" or "pending" or "submitted" or "closed" or "draft" or "receiving" or "inspection" or "awaiting supplier confirmation" => (Theme.Ink, Theme.Tint(Theme.Sun, 0.35f)),
            "out of stock" or "rejected" or "expired" or "danger" or "open" => (Theme.Danger, Theme.Tint(Theme.Danger, 0.12f)),
            _ => (Theme.Ink, Theme.Tint(Theme.Sand, 0.9f)),
        };
    }

    private static void PaintPill(Graphics g, Rectangle cell, string text, Color fore, Color back)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        using Font font = Theme.Body(9f, FontStyle.Bold);
        Size size = TextRenderer.MeasureText(text, font) + new Size(22, 8);
        Rectangle pill = new(cell.X + 12, cell.Y + (cell.Height - size.Height) / 2, size.Width, size.Height);

        using GraphicsPath path = Theme.RoundedPath(pill, pill.Height / 2);
        using SolidBrush fill = new(back);
        g.FillPath(fill, path);
        TextRenderer.DrawText(g, text, font, pill, fore,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }

    private void Render()
    {
        int total = _source.Rows.Count;
        _page = Math.Clamp(_page, 1, PageCount);
        _hoverRow = -1;

        DataTable view = _source.Clone();
        int startIndex = (_page - 1) * PageSize;
        int endIndex = Math.Min(startIndex + PageSize, total);

        for (int i = startIndex; i < endIndex; i++)
        {
            view.ImportRow(_source.Rows[i]);
        }

        _grid.DataSource = view;

        // Web tables start with no row selected. Buttons that need a row stay disabled until the user clicks one.
        _grid.ClearSelection();
        _grid.CurrentCell = null;

        foreach (DataGridViewColumn column in _grid.Columns)
        {
            column.Visible = !_hiddenColumns.Contains(column.Name);
        }

        int first = total == 0 ? 0 : startIndex + 1;
        string noun = total == 1 ? "item" : "items";
        _summary.Text = $"Showing {first}–{endIndex} of {total} {noun}";

        RenderPageButtons();
    }

    private void RenderPageButtons()
    {
        _pageButtons.SuspendLayout();
        _pageButtons.Controls.Clear();

        AddPageButton("<", _page - 1, enabled: _page > 1);

        for (int page = 1; page <= PageCount; page++)
        {
            AddPageButton(page.ToString(), page, enabled: page != _page, current: page == _page);
        }

        AddPageButton(">", _page + 1, enabled: _page < PageCount);

        _pageButtons.ResumeLayout(performLayout: true);
    }

    private void AddPageButton(string text, int target, bool enabled, bool current = false)
    {
        Button button = new()
        {
            Text = text,
            Width = 36,
            Height = 32,
            Margin = new Padding(3, 0, 3, 0),
        };

        if (current)
        {
            Theme.StylePrimary(button);
        }
        else
        {
            Theme.StyleSecondary(button);
        }

        // The theme's button style pads 12px on each side, which leaves a 36px page button no room for its text.
        // Reset the padding and text layout here so the arrows and page numbers are drawn.
        button.Padding = new Padding(0);
        button.TextAlign = ContentAlignment.MiddleCenter;
        button.Font = Theme.Body(10f, FontStyle.Bold);
        button.ForeColor = current ? Color.White : Theme.Ink;
        button.BackColor = current ? Theme.Clay : Theme.White;
        button.FlatAppearance.MouseOverBackColor = current ? Theme.ClayHover : Theme.Sand;
        button.FlatAppearance.MouseDownBackColor = current ? Theme.ClayPressed : Theme.Sand;

        Theme.Round(button, 6);

        // Arrows and page numbers stay visible; edge arrows are muted and ignore clicks
        bool active = enabled || current;
        if (!active)
        {
            button.ForeColor = Theme.BorderStrong;
            button.BackColor = Theme.White;
            button.FlatAppearance.MouseOverBackColor = Theme.White;
            button.Cursor = Cursors.Default;
        }

        button.Click += (_, _) =>
        {
            if (!active)
            {
                return;
            }

            _page = target;
            Render();
        };

        _pageButtons.Controls.Add(button);
    }
}
