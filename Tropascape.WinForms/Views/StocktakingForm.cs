using System.Data;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Stock Count PAGE (web Stocktaking.js, route #inventory-stocktaking), opened from the Inventory header.
/// It is a UserControl hosted in the main window. Its popups (Start Count, Record Count, Save Second Count, Close Count)
/// are still dialogs, as on the web. Back to Inventory raises <see cref="BackRequested"/>.
/// Session list: every session (open or closed), Start Stock Count, and Open Session.
/// Session view: Join or Close Count, Record Count, a progress line, "Counting now", search, "Differences only",
/// the first count and the per-line second count with the counter's name, and variance against usable stock.
/// Counts never change stock. The database enforces the join and open-session rules; the buttons only guide the user.
/// </summary>
public sealed class StocktakingForm : UserControl
{
    /// <summary>Raised when the user clicks Back to Inventory.</summary>
    public event EventHandler? BackRequested;

    private const string NameFallback = "Team Member";
    private const string Unavailable = "—";
    private const string SundayAdvice = "Weekly counts are normally done on Sundays. Today is {0} (Philippine time). You can still start this count.";

    private readonly InventoryService _service;

    private readonly Panel _header = new();
    private readonly FlowLayoutPanel _actions = new();
    private readonly Label _title = new();
    private readonly Label _subtitle = new();
    private readonly Label _progress = new();
    private readonly Label _countingNow = new();
    private readonly Label _notice = new();

    private readonly Panel _listPane = new();
    private readonly Panel _detailPane = new();
    private readonly PagedGrid _sessionGrid = new();
    private readonly PagedGrid _lineGrid = new();
    private readonly TextBox _search = new();
    private readonly InputFrame _searchFrame;
    private readonly CheckBox _differencesOnly = new();

    private readonly Button _startCount;
    private readonly Button _openSession;
    private readonly Button _allCounts;
    private readonly Button _joinCount;
    private readonly Button _closeCount;
    private readonly Button _recordCount;
    private readonly Button _saveSecond;

    private IReadOnlyList<StocktakingSessionListRow> _sessions = Array.Empty<StocktakingSessionListRow>();
    private IReadOnlyList<CountLineDetailRow> _lines = Array.Empty<CountLineDetailRow>();
    private IReadOnlyList<StockItemRow> _activeItems = Array.Empty<StockItemRow>();
    private IReadOnlyList<Guid> _participants = Array.Empty<Guid>();
    private IReadOnlyDictionary<Guid, string> _names = new Dictionary<Guid, string>();
    private StocktakingSessionListRow? _session;
    private Guid _me;
    private bool _joined;
    private bool _inDetail;

    public StocktakingForm(InventoryService service)
    {
        _service = service;

        Name = "StocktakingForm";
        Dock = DockStyle.Fill;
        MinimumSize = new Size(960, 720);
        BackColor = Theme.Cream;
        Font = Theme.Body();

        _searchFrame = new InputFrame(_search) { Width = 320 };

        _startCount = ActionButton("Start Stock Count", primary: true);
        _openSession = ActionButton("Open Session", primary: false);
        _allCounts = ActionButton("← All Stock Counts", primary: false);
        _joinCount = ActionButton("Join Count", primary: true);
        _closeCount = ActionButton("Close Count", primary: false);
        _recordCount = ActionButton("Record Count", primary: true);
        _saveSecond = ActionButton("Save Second Count", primary: true);
        // Footer button: same style as View Order (clay).
        Theme.StylePrimary(_saveSecond);

        _startCount.Click += async (_, _) => await StartCountAsync();
        _openSession.Click += async (_, _) => await OpenSelectedSessionAsync();
        _sessionGrid.RowActivated += async (_, _) => await OpenSelectedSessionAsync();
        _sessionGrid.SelectionChanged += (_, _) => UpdateButtons();
        _allCounts.Click += async (_, _) => await LoadSessionsAsync(notice: null);
        _joinCount.Click += async (_, _) => await JoinAsync();
        _closeCount.Click += async (_, _) => await CloseCountAsync();
        _recordCount.Click += async (_, _) => await RecordCountAsync();
        _saveSecond.Click += async (_, _) => await SaveSecondCountAsync();
        _lineGrid.SelectionChanged += (_, _) => UpdateButtons();
        _search.TextChanged += (_, _) => RenderLines();
        _differencesOnly.CheckedChanged += (_, _) => RenderLines();

        _actions.Dock = DockStyle.Right;
        _actions.AutoSize = true;
        _actions.FlowDirection = FlowDirection.LeftToRight;
        _actions.WrapContents = false;
        _actions.BackColor = Theme.Cream;
        _actions.Padding = new Padding(0, 8, 0, 0);
        _actions.Controls.Add(_openSession);
        _actions.Controls.Add(_startCount);
        _actions.Controls.Add(_allCounts);
        _actions.Controls.Add(_joinCount);
        _actions.Controls.Add(_closeCount);

        // Web header: title (text-3xl), then the subtitle, progress line, and "Counting now" in text-sm.
        _title.AutoSize = true;
        _title.Font = Theme.Body(Theme.Text3xl, FontStyle.Bold);
        _title.ForeColor = Theme.Ink;
        _subtitle.AutoSize = true;
        _subtitle.Font = Theme.Body(Theme.TextSm);
        _subtitle.ForeColor = Theme.Muted;
        _progress.AutoSize = true;
        _progress.Font = Theme.Body(Theme.TextSm, FontStyle.Bold);
        _progress.ForeColor = Theme.Ink;
        _countingNow.AutoSize = true;
        _countingNow.Font = Theme.Body(Theme.TextSm);
        _countingNow.ForeColor = Theme.Muted;

        FlowLayoutPanel titleBlock = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Theme.Cream,
        };
        titleBlock.Controls.Add(_title);
        titleBlock.Controls.Add(_subtitle);
        titleBlock.Controls.Add(_progress);
        titleBlock.Controls.Add(_countingNow);

        _header.Dock = DockStyle.Top;
        _header.Height = 132;
        _header.BackColor = Theme.Cream;
        _header.Padding = new Padding(24, 16, 24, 8);
        _header.Controls.Add(titleBlock);
        _header.Controls.Add(_actions);

        _notice.Dock = DockStyle.Bottom;
        _notice.Height = 36;
        _notice.Padding = new Padding(24, 0, 24, 0);
        _notice.TextAlign = ContentAlignment.MiddleLeft;
        _notice.Font = Theme.Body(Theme.TextSm);
        _notice.ForeColor = Theme.Muted;

        _sessionGrid.Dock = DockStyle.Fill;
        _sessionGrid.HideColumn("SessionId");
        _sessionGrid.MarkStatusColumn("STATUS", SessionStatusColors);
        _listPane.Dock = DockStyle.Fill;
        _listPane.BackColor = Theme.Cream;
        _listPane.Controls.Add(_sessionGrid);

        _lineGrid.Dock = DockStyle.Fill;
        _lineGrid.MarkTwoLineColumn("ITEM / CODE");
        _lineGrid.MarkTwoLineColumn("SECOND COUNT");
        _lineGrid.HideColumn("LineId");
        _lineGrid.HideColumn("ItemId");
        _lineGrid.MarkToneColumn("RECOUNT DIFFERENCE", RecountTone);
        _lineGrid.MarkToneColumn("DIFFERENCE FROM SYSTEM", VarianceTone);

        _search.Font = Theme.Body(Theme.TextSm);
        _search.PlaceholderText = "Search item name or code...";

        _differencesOnly.Text = "Differences only";
        _differencesOnly.AutoSize = true;
        _differencesOnly.Font = Theme.Body(Theme.TextSm);
        _differencesOnly.ForeColor = Theme.Ink;
        _differencesOnly.Margin = new Padding(12, 9, 0, 0);

        // Filter row: a 44 px search frame and the checkbox, 64 px tall so nothing clips.
        FlowLayoutPanel toolbar = new()
        {
            Dock = DockStyle.Top,
            Height = 64,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Cream,
            Padding = new Padding(0, 10, 0, 10),
        };
        toolbar.Controls.Add(_searchFrame);
        toolbar.Controls.Add(_differencesOnly);

        _detailPane.Dock = DockStyle.Fill;
        _detailPane.BackColor = Theme.Cream;
        _detailPane.Visible = false;
        // Bottom-left action bar: Record Count and Save Second Count (web layout, like View Item Details on Inventory).
        _recordCount.Margin = new Padding(0, 0, 10, 0);
        _saveSecond.Margin = new Padding(0, 0, 10, 0);
        FlowLayoutPanel footerActions = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Cream,
            Padding = new Padding(0, 12, 0, 12),
        };
        footerActions.Controls.Add(_recordCount);
        footerActions.Controls.Add(_saveSecond);

        // Docking order: the last control added docks first, so the footer is added after the grid and before the filter row.
        Panel footer = new() { Dock = DockStyle.Bottom, Height = 64, BackColor = Theme.Cream };
        footer.Controls.Add(footerActions);

        _detailPane.Controls.Add(_lineGrid);
        _detailPane.Controls.Add(footer);
        _detailPane.Controls.Add(toolbar);

        Panel body = new() { Dock = DockStyle.Fill, Padding = new Padding(24, 0, 24, 0), BackColor = Theme.Cream };
        body.Controls.Add(_listPane);
        body.Controls.Add(_detailPane);

        // Add order: body (fills) first, then the bottom notice, then the header (docks first).
        Controls.Add(body);
        Controls.Add(_notice);
        Controls.Add(_header);

        UpdateButtons();
        Load += async (_, _) => await LoadSessionsAsync(notice: null);
    }

    // ---------- loading ----------

    /// <summary>Shows the session list (web renderList).</summary>
    private async Task LoadSessionsAsync(string? notice)
    {
        try
        {
            _inDetail = false;
            _session = null;
            _me = _service.CurrentUserId();
            _sessions = await _service.GetStocktakingSessionsAsync();
            _names = await _service.GetProfileNamesAsync(
                _sessions.Where(s => s.CreatedBy is not null).Select(s => s.CreatedBy!.Value));

            _title.Text = "Stock Count";
            _subtitle.Text = string.Empty;
            _progress.Text = string.Empty;
            _countingNow.Text = string.Empty;

            DataTable table = ViewText.NewTable("SESSION", "STARTED BY", "STARTED", "CLOSED", "STATUS", "SessionId");
            foreach (StocktakingSessionListRow session in _sessions)
            {
                table.Rows.Add(
                    TypeLabel(session.SessionType),
                    NameOf(session.CreatedBy),
                    ViewText.DateTimeText(session.StartedAt),
                    session.ClosedAt is { } closed ? ViewText.DateTimeText(closed) : Unavailable,
                    IsOpen(session) ? "Open" : "Closed",
                    session.SessionId.ToString());
            }

            _sessionGrid.SetData(table);
            _listPane.Visible = true;
            _detailPane.Visible = false;
            ShowNotice(notice ?? string.Empty);
            UpdateButtons();
        }
        catch (ServiceException ex)
        {
            ShowNotice(ex.Message, isError: true);
        }
    }

    /// <summary>Loads one session and shows its view (web renderSession).</summary>
    private async Task OpenSessionAsync(Guid sessionId, string? notice)
    {
        try
        {
            _me = _service.CurrentUserId();
            _sessions = await _service.GetStocktakingSessionsAsync();
            StocktakingSessionListRow? session = _sessions.FirstOrDefault(s => s.SessionId == sessionId);
            if (session is null)
            {
                ShowNotice("This stock count was not found, or you are not allowed to see it.", isError: true);
                return;
            }

            _session = session;
            _lines = await _service.GetCountLineDetailsAsync(sessionId);
            _activeItems = await _service.GetItemsAsync(InventoryListFilter.Active);
            _participants = (await _service.GetParticipantsAsync(sessionId)).Select(p => p.UserId).ToList();
            _joined = _participants.Contains(_me);

            var ids = new List<Guid>(_participants);
            if (session.CreatedBy is { } creator)
            {
                ids.Add(creator);
            }

            foreach (CountLineDetailRow line in _lines)
            {
                if (line.CountedBy is { } counter)
                {
                    ids.Add(counter);
                }

                if (line.RecountedBy is { } recounter)
                {
                    ids.Add(recounter);
                }
            }

            _names = await _service.GetProfileNamesAsync(ids);

            _inDetail = true;
            _listPane.Visible = false;
            _detailPane.Visible = true;
            _differencesOnly.Checked = false;
            _search.Text = string.Empty;

            RenderHeader();
            RenderLines();
            ShowNotice(notice ?? string.Empty);
            UpdateButtons();
        }
        catch (ServiceException ex)
        {
            ShowNotice(ex.Message, isError: true);
        }
    }

    /// <summary>Title, subtitle, progress line, and "Counting now" for the open session (web renderSession header).</summary>
    private void RenderHeader()
    {
        if (_session is null)
        {
            return;
        }

        int countedItems = _lines.Select(l => l.ItemId).Distinct().Count();
        IEnumerable<string> counters = _participants.Select(id => NameOf(id));

        _title.Text = TypeLabel(_session.SessionType);
        _subtitle.Text = IsOpen(_session)
            ? $"Started {ViewText.DateTimeText(_session.StartedAt)} by {NameOf(_session.CreatedBy)} · Open"
            : $"Started {ViewText.DateTimeText(_session.StartedAt)} by {NameOf(_session.CreatedBy)} · Closed {ClosedText(_session)}";
        _progress.Text = $"{countedItems} of {_activeItems.Count} active items counted";
        string names = string.Join(", ", counters);
        _countingNow.Text = "Counting now: " + (_participants.Count > 0 ? names : "No one yet");
    }

    /// <summary>Fills the line table from the search box and the "Differences only" filter (web applyView).</summary>
    private void RenderLines()
    {
        string query = _search.Text.Trim();
        bool onlyDifferences = _differencesOnly.Checked;

        DataTable table = ViewText.NewTable(
            "ITEM / CODE", "COUNTED BY", "ITEMS COUNTED", "SECOND COUNT", "RECOUNT DIFFERENCE",
            "SYSTEM", "DIFFERENCE FROM SYSTEM", "LineId", "ItemId");

        foreach (CountLineDetailRow line in _lines)
        {
            if (query.Length > 0 && !$"{line.ItemName} {line.ItemCode}".Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            bool mismatch = line.RecountDifference is { } difference && difference != 0m;
            bool offSystem = line.Variance is { } variance && variance != 0m;
            if (onlyDifferences && !mismatch && !offSystem)
            {
                continue;
            }

            string unit = line.UnitName;
            table.Rows.Add(
                $"{line.ItemName}\n{line.ItemCode}",
                NameOf(line.CountedBy),
                Quantity(line.CountedQty, unit),
                SecondCountText(line, unit),
                RecountDifferenceText(line.RecountDifference, unit),
                Quantity(line.SystemQty, unit),
                SignedText(line.Variance, unit),
                line.LineId.ToString(),
                line.ItemId.ToString());
        }

        _lineGrid.SetData(table);
        UpdateButtons();
    }

    // ---------- actions ----------

    private async Task StartCountAsync()
    {
        using StartCountDialog dialog = new();
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            Guid sessionId = await _service.StartStocktakingAsync(dialog.SelectedType);
            await _service.JoinStocktakingAsync(sessionId);
            await OpenSessionAsync(sessionId, "Stock count started. You have joined it.");
        }
        catch (ServiceException ex)
        {
            ShowNotice(ex.Message, isError: true);
        }
    }

    private async Task OpenSelectedSessionAsync()
    {
        Guid? sessionId = SelectedSessionId();
        if (sessionId is { } id)
        {
            await OpenSessionAsync(id, notice: null);
        }
    }

    private async Task JoinAsync()
    {
        if (_session is null)
        {
            return;
        }

        try
        {
            await _service.JoinStocktakingAsync(_session.SessionId);
            await OpenSessionAsync(_session.SessionId, "You have joined this count.");
        }
        catch (ServiceException ex)
        {
            ShowNotice(ex.Message, isError: true);
        }
    }

    private async Task CloseCountAsync()
    {
        if (_session is null)
        {
            return;
        }

        using CloseCountDialog dialog = new(UncountedItems().Count);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            await _service.CloseStocktakingAsync(_session.SessionId);
            await OpenSessionAsync(_session.SessionId, "Stock count closed.");
        }
        catch (ServiceException ex)
        {
            ShowNotice(ex.Message, isError: true);
        }
    }

    private async Task RecordCountAsync()
    {
        if (_session is null)
        {
            return;
        }

        using RecordCountDialog dialog = new(UncountedItems());
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.SelectedItem is null)
        {
            return;
        }

        try
        {
            await _service.AddCountAsync(_session.SessionId, dialog.SelectedItem.ItemId, dialog.Quantity);
            await OpenSessionAsync(_session.SessionId, "Count saved.");
        }
        catch (ServiceException ex)
        {
            ShowNotice(ex.Message, isError: true);
        }
    }

    private async Task SaveSecondCountAsync()
    {
        CountLineDetailRow? line = SelectedLine();
        if (_session is null || line is null)
        {
            return;
        }

        using SecondCountDialog dialog = new(line);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            await _service.RecordRecountAsync(line.LineId, dialog.Quantity);
            await OpenSessionAsync(_session.SessionId, "Second count saved.");
        }
        catch (ServiceException ex)
        {
            ShowNotice(ex.Message, isError: true);
        }
    }

    // ---------- buttons and selection ----------

    /// <summary>Shows only the buttons that apply to the current view and session state (web renderSession and renderList).</summary>
    private void UpdateButtons()
    {
        bool open = _session is not null && IsOpen(_session);

        _startCount.Visible = !_inDetail;
        _openSession.Visible = !_inDetail;
        _openSession.Enabled = SelectedSessionId() is not null;

        _allCounts.Visible = _inDetail;
        _joinCount.Visible = _inDetail && open && !_joined;
        _closeCount.Visible = _inDetail && open && _joined;
        _recordCount.Visible = _inDetail && open && _joined;
        _saveSecond.Visible = _inDetail && open && _joined;
        _saveSecond.Enabled = SelectedLine() is { HasSecondCount: false };
    }

    private Guid? SelectedSessionId()
    {
        DataRow? row = _sessionGrid.SelectedRow;
        return row is not null && Guid.TryParse(row["SessionId"].ToString(), out Guid id) ? id : null;
    }

    private CountLineDetailRow? SelectedLine()
    {
        DataRow? row = _lineGrid.SelectedRow;
        if (row is null || !Guid.TryParse(row["LineId"].ToString(), out Guid lineId))
        {
            return null;
        }

        return _lines.FirstOrDefault(l => l.LineId == lineId);
    }

    /// <summary>Active items with no line yet in this session (web uncounted).</summary>
    private List<StockItemRow> UncountedItems()
    {
        var counted = new HashSet<Guid>(_lines.Select(l => l.ItemId));
        return _activeItems.Where(item => !counted.Contains(item.ItemId)).ToList();
    }

    private void ShowNotice(string text, bool isError = false)
    {
        _notice.Text = text;
        _notice.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }

    // ---------- status and tone colors (web Stocktaking.js STATUS and difference tones) ----------

    /// <summary>Open: sun at 20% with ink text. Closed: sage at 20% with teal text (web bg-sun/20 and bg-sage/20).</summary>
    private static (Color Fore, Color Back) SessionStatusColors(string text) =>
        text == "Open"
            ? (Theme.Ink, Theme.Tint(Theme.Sun, 0.20f))
            : (Theme.Teal, Theme.Tint(Theme.Sage, 0.20f));

    /// <summary>Matches is teal, a mismatch is red, and no second count is muted.</summary>
    private static Color RecountTone(string text) =>
        text == "Matches" ? Theme.Teal : text == Unavailable ? Theme.Muted : Theme.Danger;

    /// <summary>Positive is teal, negative is red, zero and no count are muted.</summary>
    private static Color VarianceTone(string text) =>
        text.StartsWith('+') ? Theme.Teal : text.StartsWith('-') ? Theme.Danger : Theme.Muted;

    // ---------- text helpers (web labels and fallbacks) ----------

    private static bool IsOpen(StocktakingSessionListRow session) => session.Status == "open";

    private static string ClosedText(StocktakingSessionListRow session) =>
        session.ClosedAt is { } closed ? ViewText.DateTimeText(closed) : Unavailable;

    private string NameOf(Guid? userId) =>
        userId is { } id && _names.TryGetValue(id, out string? name) ? name : NameFallback;

    private static string TypeLabel(StocktakingSessionType type) => type switch
    {
        StocktakingSessionType.Weekly => "Weekly Count",
        StocktakingSessionType.SpotCheck => "Random Check",
        StocktakingSessionType.Recount => "Recount",
        _ => ViewText.Title(type.ToString()),
    };

    /// <summary>Quantity with unit, grouped like the web app (up to 4 decimals). Null means no value.</summary>
    private static string Quantity(decimal? value, string unit) =>
        value is { } v ? $"{Number(v)} {unit}" : Unavailable;

    private string SecondCountText(CountLineDetailRow line, string unit)
    {
        if (line.RecountQty is not { } second)
        {
            return Unavailable;
        }

        string text = $"{Number(second)} {unit}";
        return line.RecountedBy is { } by
            ? $"{text}\nby {NameOf(by)}"
            : text;
    }

    private static string RecountDifferenceText(decimal? difference, string unit)
    {
        if (difference is not { } d)
        {
            return Unavailable;
        }

        return Math.Abs(d) < 0.0000001m ? "Matches" : SignedText(d, unit);
    }

    private static string SignedText(decimal? value, string unit)
    {
        if (value is not { } v)
        {
            return Unavailable;
        }

        string sign = v > 0 ? "+" : string.Empty;
        return $"{sign}{Number(v)} {unit}";
    }

    private static string Number(decimal value) => value.ToString("#,##0.####", CultureInfo.InvariantCulture);

    // ---------- shared control builders (web buttons and labels) ----------

    /// <summary>Header action button: 36 px, rounded, primary (clay) or secondary (white with gray border).</summary>
    private static Button ActionButton(string text, bool primary)
    {
        Button button = new()
        {
            Text = text,
            AutoSize = true,
            Height = 36,
            Padding = new Padding(14, 0, 14, 0),
            Margin = new Padding(8, 0, 0, 0),
        };

        if (primary)
        {
            Theme.StylePrimary(button);
        }
        else
        {
            Theme.StyleSecondary(button);
        }

        Theme.Round(button, 8);
        return button;
    }

    /// <summary>Footer button for a dialog. Docked right; add order decides the position (first added is rightmost).</summary>
    private static Button FooterButton(string text, DialogResult result, bool primary, int width)
    {
        Button button = new()
        {
            Text = text,
            DialogResult = result,
            Dock = DockStyle.Right,
            Width = width,
            Margin = new Padding(0, 0, 12, 0),
        };

        if (primary)
        {
            Theme.StylePrimary(button);
        }
        else
        {
            Theme.StyleSecondary(button);
        }

        Theme.Round(button, 8);
        return button;
    }

    /// <summary>Dialog footer: 68 px tall, 24 px padding, white. Pass buttons in the order they are added (first is rightmost).</summary>
    private static Panel DialogFooter(params Button[] buttonsRightToLeft)
    {
        Panel footer = new()
        {
            Dock = DockStyle.Bottom,
            Height = 68,
            Padding = new Padding(24, 14, 24, 14),
            BackColor = Theme.White,
        };

        foreach (Button button in buttonsRightToLeft)
        {
            footer.Controls.Add(button);
        }

        return footer;
    }

    /// <summary>Dialog heading in the body (web h3, 18 pt bold), the same style as the other Inventory popups.</summary>
    private static Label DialogHeading(string text) => new()
    {
        Dock = DockStyle.Top,
        Height = 60,
        Text = text,
        Font = Theme.Body(18f, FontStyle.Bold),
        ForeColor = Theme.Ink,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(24, 20, 24, 0),
    };

    /// <summary>Scrollless field column under the heading, with 24 px side padding.</summary>
    private static FlowLayoutPanel FieldColumn() => new()
    {
        Dock = DockStyle.Fill,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        Padding = new Padding(24, 4, 24, 0),
        BackColor = Theme.White,
    };

    /// <summary>Web label (text-sm, semibold, ink) above a field.</summary>
    private static Label FieldCaption(string text) => new()
    {
        AutoSize = true,
        Text = text,
        ForeColor = Theme.Ink,
        Font = Theme.Body(Theme.TextSm, FontStyle.Bold),
        Margin = new Padding(0, 10, 0, 6),
    };

    /// <summary>Error or status line above the footer (web text-sm danger).</summary>
    private static Label MessageLine() => new()
    {
        Dock = DockStyle.Bottom,
        Height = 32,
        ForeColor = Theme.Danger,
        Font = Theme.Body(Theme.TextSm),
        Padding = new Padding(24, 0, 24, 0),
        TextAlign = ContentAlignment.MiddleLeft,
    };

    /// <summary>Count box: a text box with 0 as its placeholder. Zero shows as 0 and decimals are still typed.</summary>
    private static TextBox QuantityBox() => new()
    {
        PlaceholderText = "0",
        Width = 380,
        Font = Theme.Body(Theme.TextSm),
    };

    /// <summary>Reads a count typed in a QuantityBox. Decimals allowed; false when blank or not a number.</summary>
    private static bool TryReadQuantity(TextBox box, out decimal value) =>
        decimal.TryParse(box.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out value);

    private sealed record ItemChoice(StockItemRow Item)
    {
        public override string ToString() => $"{Item.Name} · {Item.ItemCode}";
    }

    // ---------- dialogs (web popups) ----------

    /// <summary>Start Stock Count: type of count, with the Sunday warning for a Weekly Count on another day (web openStartPopup).</summary>
    private sealed class StartCountDialog : Form
    {
        private sealed record TypeChoice(StocktakingSessionType Type, string Text)
        {
            public override string ToString() => Text;
        }

        private readonly ComboBox _type = new();
        private readonly Label _warning = new();

        public StartCountDialog()
        {
            Name = "StartCountDialog";
            Text = "Start Stock Count";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(464, 300);
            BackColor = Theme.White;
            Font = Theme.Body();

            _type.DropDownStyle = ComboBoxStyle.DropDownList;
            _type.Width = 380;
            _type.Font = Theme.Body(Theme.TextSm);
            _type.Items.Add(new TypeChoice(StocktakingSessionType.SpotCheck, "Random Check"));
            _type.Items.Add(new TypeChoice(StocktakingSessionType.Weekly, "Weekly Count"));
            _type.Items.Add(new TypeChoice(StocktakingSessionType.Recount, "Recount"));
            _type.SelectedIndex = 0;
            _type.SelectedIndexChanged += (_, _) => UpdateWarning();

            _warning.AutoSize = false;
            _warning.Width = 380;
            _warning.Height = 64;
            _warning.Padding = new Padding(12, 8, 12, 8);
            _warning.BackColor = Theme.Tint(Theme.Sun, 0.15f);
            _warning.ForeColor = Theme.Ink;
            _warning.Font = Theme.Body(Theme.TextSm, FontStyle.Bold);
            _warning.Margin = new Padding(0, 14, 0, 0);
            _warning.Visible = false;

            FlowLayoutPanel fields = FieldColumn();
            fields.Controls.Add(FieldCaption("Type of Count *"));
            fields.Controls.Add(_type);
            fields.Controls.Add(_warning);

            Button start = FooterButton("Start Count", DialogResult.OK, primary: true, 130);
            Button cancel = FooterButton("Cancel", DialogResult.Cancel, primary: false, 110);

            Controls.Add(fields);
            Controls.Add(DialogFooter(start, cancel));
            Controls.Add(DialogHeading("Start Stock Count"));
            AcceptButton = start;
            CancelButton = cancel;

            UpdateWarning();
        }

        public StocktakingSessionType SelectedType => ((TypeChoice)_type.SelectedItem!).Type;

        private void UpdateWarning()
        {
            DayOfWeek day = PhilippineClock.Today().DayOfWeek;
            bool show = SelectedType == StocktakingSessionType.Weekly && day != DayOfWeek.Sunday;
            _warning.Visible = show;
            _warning.Text = show ? string.Format(CultureInfo.InvariantCulture, SundayAdvice, day) : string.Empty;
        }
    }

    /// <summary>Record Count: pick an uncounted active item and enter the count (web openCountPopup).</summary>
    private sealed class RecordCountDialog : Form
    {
        private readonly ComboBox _items = new();
        private readonly Label _qtyLabel = FieldCaption("Items Counted *");
        private readonly TextBox _qty = QuantityBox();
        private readonly Label _message = MessageLine();
        private readonly Button _save;

        public RecordCountDialog(IReadOnlyList<StockItemRow> uncounted)
        {
            Name = "RecordCountDialog";
            Text = "Record Count";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(464, 340);
            BackColor = Theme.White;
            Font = Theme.Body();

            _items.DropDownStyle = ComboBoxStyle.DropDownList;
            _items.Width = 380;
            _items.Font = Theme.Body(Theme.TextSm);
            _items.Items.Add(uncounted.Count > 0 ? "Choose an item" : "Every active item is counted");
            foreach (StockItemRow item in uncounted)
            {
                _items.Items.Add(new ItemChoice(item));
            }

            _items.SelectedIndex = 0;
            _items.SelectedIndexChanged += (_, _) => UpdateUnit();

            _qtyLabel.Font = Theme.Body(Theme.TextSm, FontStyle.Bold);

            FlowLayoutPanel fields = FieldColumn();
            fields.Controls.Add(FieldCaption("Item *"));
            fields.Controls.Add(_items);
            fields.Controls.Add(_qtyLabel);
            _qty.Width = 380;
            fields.Controls.Add(new InputFrame(_qty) { Width = 380 });

            Button save = FooterButton("Save Count", DialogResult.None, primary: true, 130);
            save.Enabled = uncounted.Count > 0;
            save.Click += (_, _) => Save();
            _save = save;

            Button cancel = FooterButton("Cancel", DialogResult.Cancel, primary: false, 110);

            Controls.Add(fields);
            Controls.Add(_message);
            Controls.Add(DialogFooter(save, cancel));
            Controls.Add(DialogHeading("Record Count"));
            AcceptButton = _save;
            CancelButton = cancel;

            UpdateUnit();
        }

        public StockItemRow? SelectedItem => (_items.SelectedItem as ItemChoice)?.Item;

        public decimal Quantity => TryReadQuantity(_qty, out decimal value) ? value : 0m;

        private void UpdateUnit()
        {
            string? unit = SelectedItem?.UnitName;
            _qtyLabel.Text = string.IsNullOrEmpty(unit) ? "Items Counted *" : $"Items Counted ({unit}) *";
        }

        private void Save()
        {
            if (SelectedItem is null)
            {
                _message.Text = "Choose an item.";
                return;
            }

            if (!TryReadQuantity(_qty, out _))
            {
                _message.Text = "Enter the count as a number.";
                return;
            }

            DialogResult = DialogResult.OK;
        }
    }

    /// <summary>Save Second Count for one counted line (web openSecondCountPopup).</summary>
    private sealed class SecondCountDialog : Form
    {
        private readonly TextBox _qty = QuantityBox();

        public SecondCountDialog(CountLineDetailRow line)
        {
            Name = "SecondCountDialog";
            Text = "Save Second Count";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(464, 300);
            BackColor = Theme.White;
            Font = Theme.Body();

            string firstCount = $"{Number(line.CountedQty ?? 0)} {line.UnitName}";
            Label info = new()
            {
                AutoSize = false,
                Width = 380,
                Height = 40,
                Text = $"{line.ItemName} · first count {firstCount}",
                ForeColor = Theme.Muted,
                Font = Theme.Body(Theme.TextSm),
                Margin = new Padding(0, 0, 0, 4),
            };

            FlowLayoutPanel fields = FieldColumn();
            fields.Controls.Add(info);
            fields.Controls.Add(FieldCaption($"Second Count ({line.UnitName}) *"));
            fields.Controls.Add(new InputFrame(_qty) { Width = 380 });

            Label message = MessageLine();
            Button save = FooterButton("Save Second Count", DialogResult.None, primary: true, 170);
            save.Click += (_, _) =>
            {
                if (TryReadQuantity(_qty, out _))
                {
                    DialogResult = DialogResult.OK;
                }
                else
                {
                    message.Text = "Enter the second count as a number.";
                }
            };
            Button cancel = FooterButton("Cancel", DialogResult.Cancel, primary: false, 110);

            Controls.Add(fields);
            Controls.Add(message);
            Controls.Add(DialogFooter(save, cancel));
            Controls.Add(DialogHeading("Save Second Count"));
            AcceptButton = save;
            CancelButton = cancel;
        }

        public decimal Quantity => TryReadQuantity(_qty, out decimal value) ? value : 0m;
    }

    /// <summary>Close Count: warns about uncounted items; closing is final (web Close Stock Count popup).</summary>
    private sealed class CloseCountDialog : Form
    {
        public CloseCountDialog(int uncounted)
        {
            Name = "CloseCountDialog";
            Text = "Close Stock Count";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(464, 260);
            BackColor = Theme.White;
            Font = Theme.Body();

            string subject = uncounted == 1 ? " is" : "s are";
            string pronoun = uncounted == 1 ? "it" : "them";
            string warning = uncounted > 0
                ? $"{uncounted} active item{subject} not counted yet. Closing now leaves {pronoun} out of this count."
                : "All active items are counted.";

            Label message = new()
            {
                AutoSize = false,
                Width = 380,
                Height = 84,
                Text = warning + " You cannot add counts after closing.",
                ForeColor = Theme.Muted,
                Font = Theme.Body(Theme.TextSm),
                Margin = new Padding(0, 0, 0, 0),
            };

            FlowLayoutPanel fields = FieldColumn();
            fields.Controls.Add(message);

            Button close = FooterButton("Close Count", DialogResult.OK, primary: true, 130);
            Button keep = FooterButton("Keep Counting", DialogResult.Cancel, primary: false, 150);

            Controls.Add(fields);
            Controls.Add(DialogFooter(close, keep));
            Controls.Add(DialogHeading("Close Stock Count"));
            AcceptButton = close;
            CancelButton = keep;
        }
    }
}
