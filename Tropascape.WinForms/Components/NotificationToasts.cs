using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows.Forms;
using Tropascape.Domain.Models;

namespace Tropascape.WinForms.Components;

/// <summary>
/// Pop-up cards in the top-right corner of the window, like the web app: up to four at once, each with a severity strip,
/// the notification text and time, and a close button. A card stays for 10 seconds and pauses while the mouse is over it.
/// Clicking a card opens its item (the caller marks it read and navigates); the close button only closes it.
/// </summary>
public sealed class NotificationToasts
{
    private const int MaxShown = 4;
    private const int ShowMilliseconds = 10_000;
    private const int CardWidth = 340;
    private const int CardHeight = 84;
    private const int Gap = 10;
    private const int Margin = 16;

    private readonly Control _host;
    private readonly Action<NotificationRow> _open;
    private readonly List<Panel> _cards = new();

    public NotificationToasts(Control host, Action<NotificationRow> open)
    {
        _host = host;
        _open = open;
    }

    /// <summary>Shows a card for each new notification (up to four). The rest are not shown, as on the web.</summary>
    public void Show(IReadOnlyList<NotificationRow> fresh)
    {
        foreach (NotificationRow notification in fresh.Take(MaxShown))
        {
            AddCard(notification);
        }
    }

    private void AddCard(NotificationRow notification)
    {
        Panel card = new()
        {
            Width = CardWidth,
            Height = CardHeight,
            BackColor = Theme.White,
            Cursor = Cursors.Hand,
        };

        Panel strip = new()
        {
            Dock = DockStyle.Left,
            Width = 6,
            BackColor = NotificationRouter.ToneColor(notification.Type),
        };

        Button close = new()
        {
            Text = "\u00D7",
            Dock = DockStyle.Right,
            Width = 32,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.White,
            ForeColor = Theme.Muted,
            Font = Theme.Body(12f),
            Cursor = Cursors.Default,
            TabStop = false,
        };
        close.FlatAppearance.BorderSize = 0;

        Label title = new()
        {
            Dock = DockStyle.Top,
            Height = 46,
            Text = notification.Text,
            Font = Theme.Body(10f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            Padding = new Padding(0, 10, 0, 0),
        };

        Label when = new()
        {
            Dock = DockStyle.Fill,
            Text = Stamp(notification.CreatedAt),
            Font = Theme.Body(9f),
            ForeColor = Theme.Muted,
            Padding = new Padding(0, 0, 0, 6),
            TextAlign = ContentAlignment.TopLeft,
        };

        card.Controls.Add(when);
        card.Controls.Add(title);
        card.Controls.Add(close);
        card.Controls.Add(strip);

        System.Windows.Forms.Timer timer = new() { Interval = ShowMilliseconds };
        timer.Tick += (_, _) => Remove(card, timer);
        close.Click += (_, _) => Remove(card, timer);

        // Clicking the card (not its close button) opens the item. Opening the item removes the card.
        void Open(object? sender, EventArgs e)
        {
            Remove(card, timer);
            _open(notification);
        }

        // The timer pauses while the mouse is over any part of the card. Moving onto a child control also raises
        // MouseLeave on the card, so the timer resumes only when the cursor is really outside the card's bounds.
        void Pause(object? sender, EventArgs e) => timer.Stop();

        void Resume(object? sender, EventArgs e)
        {
            if (!card.ClientRectangle.Contains(card.PointToClient(Cursor.Position)))
            {
                timer.Start();
            }
        }

        foreach (Control part in new Control[] { card, strip, title, when, close })
        {
            part.MouseEnter += Pause;
            part.MouseLeave += Resume;
        }

        foreach (Control part in new Control[] { card, strip, title, when })
        {
            part.Click += Open;
        }

        card.Tag = timer;
        _host.Controls.Add(card);
        _cards.Insert(0, card);
        Reposition();
        card.BringToFront();
        timer.Start();
    }

    private void Remove(Panel card, System.Windows.Forms.Timer timer)
    {
        if (!_cards.Remove(card))
        {
            return;
        }

        timer.Stop();
        timer.Dispose();
        _host.Controls.Remove(card);
        card.Dispose();
        Reposition();
    }

    /// <summary>Stacks the cards from the top-right corner, newest first.</summary>
    private void Reposition()
    {
        int x = _host.ClientSize.Width - CardWidth - Margin;
        for (int i = 0; i < _cards.Count; i++)
        {
            _cards[i].Location = new Point(x, Margin + i * (CardHeight + Gap));
            _cards[i].BringToFront();
        }
    }

    private static string Stamp(DateTimeOffset at)
    {
        return at.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// Notifications already shown or recorded, so none alerts twice. Saved to the user's local app data, so it
/// survives a restart (the web app keeps the same list in browser storage).
/// </summary>
public sealed class SeenNotifications
{
    private const int KeepLast = 300;

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Tropascape",
        "seen-notifications.json");

    private readonly List<Guid> _order;
    private readonly HashSet<Guid> _set;

    public SeenNotifications()
    {
        _order = Load();
        _set = new HashSet<Guid>(_order);
    }

    public bool Contains(Guid id) => _set.Contains(id);

    public void Add(Guid id)
    {
        if (_set.Add(id))
        {
            _order.Add(id);
        }
    }

    /// <summary>Writes the list, keeping the newest entries. A failed write is ignored: the worst case is a repeat after restart.</summary>
    public void Save()
    {
        try
        {
            List<Guid> keep = _order.Skip(Math.Max(0, _order.Count - KeepLast)).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(keep));
        }
        catch (Exception)
        {
            // Storage blocked or read-only: alerts still work for this session.
        }
    }

    private static List<Guid> Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<List<Guid>>(File.ReadAllText(FilePath)) ?? new List<Guid>();
            }
        }
        catch (Exception)
        {
            // A damaged file starts fresh.
        }

        return new List<Guid>();
    }
}
