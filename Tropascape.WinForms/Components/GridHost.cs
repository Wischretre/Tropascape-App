using System.Data;
using System.Drawing;
using System.Windows.Forms;

namespace Tropascape.WinForms.Components;

/// <summary>
/// Shows a PagedGrid when there are rows, or a centered message for empty, loading, or failed states.
/// </summary>
public sealed class GridHost : Panel
{
    private readonly PagedGrid _grid;
    private readonly Label _message;

    public GridHost()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.White;

        _grid = new PagedGrid { Dock = DockStyle.Fill, Visible = false };
        _message = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = Theme.Body(10.5f),
            ForeColor = Theme.Muted,
            BackColor = Theme.White,
        };

        Controls.Add(_grid);
        Controls.Add(_message);
        ShowMessage("Loading...");
    }

    public PagedGrid Grid => _grid;

    public void ShowRows(DataTable table, string emptyMessage)
    {
        if (table.Rows.Count == 0)
        {
            ShowMessage(emptyMessage);
            return;
        }

        _message.Visible = false;
        _grid.Visible = true;
        _grid.SetData(table);
    }

    public void ShowMessage(string text, bool isError = false)
    {
        _grid.Visible = false;
        _message.Text = text;
        _message.ForeColor = isError ? Theme.Danger : Theme.Muted;
        _message.Visible = true;
    }
}
