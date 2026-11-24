using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;

namespace Tropascape.WinForms.Components;

/// <summary>
/// Dropdown list of the user's notifications, opened from the bell. Opening an item marks it read.
/// Hides itself when it loses focus, and is reused for the rest of the session.
/// </summary>
public sealed class NotificationPopover : Form
{
    private const string LoadError = "Could not load notifications. Try again.";

    private readonly NotificationService _service;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Label _title = new();
    private readonly Button _markAll = new();
    private readonly Label _message = new();
    private readonly FlowLayoutPanel _list = new();

    public NotificationPopover(NotificationService service)
    {
        _service = service;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Theme.White;
        Size = new Size(380, 460);

        _title.AutoSize = true;
        _title.Location = new Point(16, 14);
        _title.Font = Theme.Body(11f, FontStyle.Bold);
        _title.ForeColor = Theme.Ink;
        _title.Text = "Notifications";

        _markAll.Text = "Mark all read";
        _markAll.FlatStyle = FlatStyle.Flat;
        _markAll.FlatAppearance.BorderSize = 0;
        _markAll.AutoSize = true;
        _markAll.Location = new Point(250, 12);
        _markAll.ForeColor = Theme.Ink;
        _markAll.Font = Theme.Body(9f, FontStyle.Bold);
        _markAll.Enabled = false;
        _markAll.Click += async (_, _) => await MarkAllAsync();

        _message.AutoSize = false;
        _message.Location = new Point(16, 50);
        _message.Size = new Size(348, 40);
        _message.Font = Theme.Body(9.5f);
        _message.ForeColor = Theme.Muted;
        _message.Visible = false;

        _list.Location = new Point(0, 50);
        _list.Size = new Size(380, 410);
        _list.FlowDirection = FlowDirection.TopDown;
        _list.WrapContents = false;
        _list.AutoScroll = true;
        _list.BackColor = Theme.White;

        Controls.Add(_title);
        Controls.Add(_markAll);
        Controls.Add(_message);
        Controls.Add(_list);

        Deactivate += (_, _) => Hide();
    }

    /// <summary>Raised after a notification is marked read, so the bell count can refresh.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised when a notification is clicked. The popover closes; the host opens the item.</summary>
    public event EventHandler<NotificationRow>? OpenRequested;

    /// <summary>Loads the newest notifications into the list.</summary>
    public async Task LoadAsync()
    {
        try
        {
            NotificationFeed feed = await _service.GetFeedAsync(50, _cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            _title.Text = feed.UnreadCount > 0 ? $"Notifications · {feed.UnreadCount} unread" : "Notifications";
            _markAll.Enabled = feed.UnreadCount > 0;
            RenderItems(feed.Items);
        }
        catch (OperationCanceledException)
        {
            // Closed while loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            ShowMessage(ex.Message);
        }
        catch (Exception) when (!IsDisposed)
        {
            ShowMessage(LoadError);
        }
    }

    /// <summary>Shows the popover under the anchor (the bell), right-aligned to it.</summary>
    public void ShowBelow(Control anchor)
    {
        Point screen = anchor.PointToScreen(new Point(anchor.Width, anchor.Height + 6));
        Location = new Point(screen.X - Width, screen.Y);
        Show(anchor.FindForm());
        Activate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // Cancel only. Disposing the source here could throw inside a load that is still finishing.
            _cancellation.Cancel();
        }

        base.Dispose(disposing);
    }

    private void RenderItems(IReadOnlyList<NotificationRow> items)
    {
        ClearList();
        _message.Visible = false;

        if (items.Count == 0)
        {
            ShowMessage("You have no notifications yet.");
            return;
        }

        foreach (NotificationRow item in items)
        {
            _list.Controls.Add(BuildItem(item));
        }
    }

    private void ShowMessage(string text)
    {
        ClearList();
        _message.Text = text;
        _message.Visible = true;
    }

    private void ClearList()
    {
        foreach (Control old in _list.Controls)
        {
            old.Dispose();
        }

        _list.Controls.Clear();
    }

    private Panel BuildItem(NotificationRow item)
    {
        Color background = item.Unread ? Theme.Tint(Theme.Sand, 0.35f) : Theme.White;

        Panel card = new()
        {
            Width = 352,
            Height = 62,
            Margin = new Padding(12, 4, 12, 4),
            BackColor = background,
            Cursor = Cursors.Hand,
        };

        Label text = new()
        {
            AutoSize = false,
            Location = new Point(12, 8),
            Size = new Size(328, 22),
            Text = item.Text,
            Font = Theme.Body(9.5f, item.Unread ? FontStyle.Bold : FontStyle.Regular),
            ForeColor = Theme.Ink,
            BackColor = background,
            Cursor = Cursors.Hand,
        };

        Label meta = new()
        {
            AutoSize = false,
            Location = new Point(12, 32),
            Size = new Size(328, 20),
            Text = $"{DescribeSource(item.SourceType)} · {Stamp(item.CreatedAt)}",
            Font = Theme.Body(8.5f),
            ForeColor = Theme.Muted,
            BackColor = background,
            Cursor = Cursors.Hand,
        };

        EventHandler open = (_, _) => _ = OpenAsync(item);
        card.Click += open;
        text.Click += open;
        meta.Click += open;

        card.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 4, BackColor = NotificationRouter.ToneColor(item.Type) });
        card.Controls.Add(text);
        card.Controls.Add(meta);
        return card;
    }

    private async Task OpenAsync(NotificationRow item)
    {
        try
        {
            if (item.Unread)
            {
                await _service.MarkReadAsync(item.Id, _cancellation.Token);
                Changed?.Invoke(this, EventArgs.Empty);
            }

            Hide();
            OpenRequested?.Invoke(this, item);
            await LoadAsync();
        }
        catch (OperationCanceledException)
        {
            // Closed during the update.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            ShowMessage(ex.Message);
        }
        catch (Exception) when (!IsDisposed)
        {
            ShowMessage(LoadError);
        }
    }

    private async Task MarkAllAsync()
    {
        try
        {
            await _service.MarkAllReadAsync(_cancellation.Token);
            Changed?.Invoke(this, EventArgs.Empty);
            await LoadAsync();
        }
        catch (OperationCanceledException)
        {
            // Closed during the update.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            ShowMessage(ex.Message);
        }
        catch (Exception) when (!IsDisposed)
        {
            ShowMessage(LoadError);
        }
    }

    private static string DescribeSource(string? sourceType)
    {
        return sourceType switch
        {
            "requisition" => "Requisition",
            "inventory_item" => "Inventory",
            "purchase_order" => "Purchasing",
            "replenishment_form" => "Restock Form",
            "delivery" => "Delivery",
            _ => "Notice",
        };
    }

    private static string Stamp(DateTimeOffset at)
    {
        return at.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, h:mm tt", CultureInfo.InvariantCulture);
    }
}
