using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Tropascape.WinForms.Components;

/// <summary>
/// Underlined tab strip (web tabs: active tab in ink with a clay underline, others muted).
/// Each tab is exposed to accessibility tools (UI Automation) as a tab item with its name and selected state,
/// so automated tests can find and click tabs by their text.
/// </summary>
public sealed class TabStripBar : Panel
{
    private readonly List<string> _tabs = new();
    private readonly List<Rectangle> _hits = new();

    public int SelectedIndex { get; private set; }

    public event EventHandler? SelectionChanged;

    public TabStripBar()
    {
        Height = 50;
        BackColor = Theme.White;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public void SetTabs(params string[] tabs)
    {
        _tabs.Clear();
        _tabs.AddRange(tabs);
        SelectedIndex = 0;
        Invalidate();
    }

    /// <summary>Changes one tab's label (for example to add a count). Does not change the selection.</summary>
    public void SetTabText(int index, string text)
    {
        if (index < 0 || index >= _tabs.Count)
        {
            return;
        }

        _tabs[index] = text;
        Invalidate();
    }

    protected override AccessibleObject CreateAccessibilityInstance()
    {
        return new TabStripAccessibleObject(this);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        _hits.Clear();
        e.Graphics.Clear(BackColor);

        int x = 24;
        for (int i = 0; i < _tabs.Count; i++)
        {
            bool selected = i == SelectedIndex;
            using Font font = Theme.Body(10.5f, selected ? FontStyle.Bold : FontStyle.Regular);
            Size textSize = TextRenderer.MeasureText(_tabs[i], font, Size.Empty, TextFormatFlags.NoPrefix);
            Rectangle hit = new(x, 0, textSize.Width + 36, Height);
            _hits.Add(hit);

            TextRenderer.DrawText(
                e.Graphics,
                _tabs[i],
                font,
                hit,
                selected ? Theme.Ink : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

            if (selected)
            {
                using SolidBrush clay = new(Theme.Clay);
                e.Graphics.FillRectangle(clay, hit.X + 8, Height - 3, hit.Width - 16, 3);
            }

            x += hit.Width;
        }

        using Pen border = new(Theme.Border);
        e.Graphics.DrawLine(border, 0, Height - 1, Width, Height - 1);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        for (int i = 0; i < _hits.Count; i++)
        {
            if (_hits[i].Contains(e.Location))
            {
                SelectTab(i);
                break;
            }
        }

        base.OnMouseDown(e);
    }

    /// <summary>Selects a tab by its position, as if it were clicked. Raises SelectionChanged if the selection changes.</summary>
    public void SelectIndex(int index) => SelectTab(index);

    /// <summary>Selects a tab and raises <see cref="SelectionChanged"/> if it changed.</summary>
    private void SelectTab(int index)
    {
        if (index < 0 || index >= _tabs.Count || index == SelectedIndex)
        {
            return;
        }

        SelectedIndex = index;
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private string TabName(int index) => index >= 0 && index < _tabs.Count ? _tabs[index] : string.Empty;

    private Rectangle TabBounds(int index) => index >= 0 && index < _hits.Count ? _hits[index] : Rectangle.Empty;

    /// <summary>The strip itself: a tab list with one child per tab.</summary>
    private sealed class TabStripAccessibleObject : ControlAccessibleObject
    {
        private readonly TabStripBar _owner;

        public TabStripAccessibleObject(TabStripBar owner) : base(owner)
        {
            _owner = owner;
        }

        public override AccessibleRole Role => AccessibleRole.PageTabList;

        public override int GetChildCount() => _owner._tabs.Count;

        public override AccessibleObject? GetChild(int index)
        {
            return index >= 0 && index < _owner._tabs.Count
                ? new TabItemAccessibleObject(_owner, index)
                : null;
        }
    }

    /// <summary>One tab: name, selected state, screen bounds, and a default action that selects it.</summary>
    private sealed class TabItemAccessibleObject : AccessibleObject
    {
        private readonly TabStripBar _owner;
        private readonly int _index;

        public TabItemAccessibleObject(TabStripBar owner, int index)
        {
            _owner = owner;
            _index = index;
        }

        public override string? Name
        {
            get => _owner.TabName(_index);
            set { }
        }

        public override AccessibleRole Role => AccessibleRole.PageTab;

        public override AccessibleStates State =>
            AccessibleStates.Focusable
            | (_owner.SelectedIndex == _index ? AccessibleStates.Selected : AccessibleStates.None);

        public override Rectangle Bounds => _owner.RectangleToScreen(_owner.TabBounds(_index));

        public override AccessibleObject? Parent => _owner.AccessibilityObject;

        public override void DoDefaultAction() => _owner.SelectTab(_index);
    }
}
