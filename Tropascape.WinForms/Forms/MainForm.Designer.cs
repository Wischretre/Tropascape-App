#nullable enable
using System.Drawing;
using System.Windows.Forms;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Forms;

partial class MainForm
{
    private System.ComponentModel.IContainer? components = null;

    private Panel _sidebar = null!;
    private TableLayoutPanel _sidebarLayout = null!;
    private FlowLayoutPanel _brandBlock = null!;
    private Label _brandTitle = null!;
    private Label _brandSubtitle = null!;
    private Label _workspaceLabel = null!;
    private FlowLayoutPanel _menuItems = null!;
    private Panel _quoteCard = null!;
    private Label _quoteText = null!;
    private Label _quoteCity = null!;
    private NavButton _settingsButton = null!;
    private Panel _userBlock = null!;
    private Label _initialsLabel = null!;
    private Label _nameLabel = null!;
    private Label _roleLabel = null!;
    private NavButton _logOutButton = null!;

    private Panel _header = null!;
    private Label _breadcrumbLabel = null!;
    private FlowLayoutPanel _headerRight = null!;
    private Label _dateLabel = null!;
    private BellButton _bell = null!;

    private Panel _contentPanel = null!;

    protected override void Dispose(bool disposing)
    {
        if (disposing && (components is not null))
        {
            components.Dispose();
        }

        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        _sidebar = new Panel();
        _sidebarLayout = new TableLayoutPanel();
        _brandBlock = new FlowLayoutPanel();
        _brandTitle = new Label();
        _brandSubtitle = new Label();
        _workspaceLabel = new Label();
        _menuItems = new FlowLayoutPanel();
        _quoteCard = new Panel();
        _quoteText = new Label();
        _quoteCity = new Label();
        _settingsButton = new NavButton();
        _userBlock = new Panel();
        _initialsLabel = new Label();
        _nameLabel = new Label();
        _roleLabel = new Label();
        _logOutButton = new NavButton();

        _header = new Panel();
        _breadcrumbLabel = new Label();
        _headerRight = new FlowLayoutPanel();
        _dateLabel = new Label();
        _bell = new BellButton();

        _contentPanel = new Panel();

        SuspendLayout();
        _sidebar.SuspendLayout();
        _sidebarLayout.SuspendLayout();
        _header.SuspendLayout();

        // Form: opens maximized, with the minimum size for the ERP pages
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(1280, 800);
        MinimumSize = new Size(1200, 750);
        WindowState = FormWindowState.Maximized;
        StartPosition = FormStartPosition.CenterScreen;
        Text = "Tropascape Café ERP";
        BackColor = Theme.Cream;
        ForeColor = Theme.Ink;
        Font = Theme.Body();

        // Content: fills the space left after the sidebar and header. Added first so edges dock first.
        _contentPanel.Dock = DockStyle.Fill;
        _contentPanel.BackColor = Theme.Cream;
        _contentPanel.Padding = new Padding(24, 18, 24, 18);

        // Header bar (60px, white, bottom border)
        _header.Dock = DockStyle.Top;
        _header.Height = 60;
        _header.BackColor = Theme.White;
        _header.Paint += Header_Paint;

        _breadcrumbLabel.Dock = DockStyle.Fill;
        _breadcrumbLabel.TextAlign = ContentAlignment.MiddleLeft;
        _breadcrumbLabel.Font = Theme.Body(10.5f);
        _breadcrumbLabel.ForeColor = Theme.Muted;
        _breadcrumbLabel.Padding = new Padding(36, 0, 0, 0);

        _headerRight.Dock = DockStyle.Right;
        _headerRight.AutoSize = true;
        _headerRight.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _headerRight.FlowDirection = FlowDirection.LeftToRight;
        _headerRight.WrapContents = false;
        _headerRight.BackColor = Theme.White;
        _headerRight.Padding = new Padding(0, 0, 28, 0);

        _dateLabel.AutoSize = true;
        _dateLabel.Font = Theme.Body(9.5f);
        _dateLabel.ForeColor = Theme.Muted;
        _dateLabel.Margin = new Padding(0, 19, 18, 0);

        _bell.Margin = new Padding(0, 10, 0, 0);

        _breadcrumbLabel.Text = "Tropascape / Dashboard";
        _headerRight.Controls.Add(_dateLabel);
        _headerRight.Controls.Add(_bell);
        _header.Controls.Add(_breadcrumbLabel);
        _header.Controls.Add(_headerRight);

        // Sidebar: espresso, 240px wide
        _sidebar.Dock = DockStyle.Left;
        _sidebar.Width = 240;
        _sidebar.BackColor = Theme.Ink;
        _sidebar.Padding = new Padding(18, 22, 18, 18);

        _sidebarLayout.Dock = DockStyle.Fill;
        _sidebarLayout.BackColor = Theme.Ink;
        _sidebarLayout.ColumnCount = 1;
        _sidebarLayout.RowCount = 7;
        _sidebarLayout.Margin = new Padding(0);
        _sidebarLayout.Padding = new Padding(0);
        _sidebarLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        _sidebarLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _sidebarLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _sidebarLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        _sidebarLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 132F));
        _sidebarLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
        _sidebarLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72F));
        _sidebarLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));

        // Row 0: brand block
        _brandBlock.AutoSize = true;
        _brandBlock.FlowDirection = FlowDirection.TopDown;
        _brandBlock.WrapContents = false;
        _brandBlock.BackColor = Theme.Ink;
        _brandBlock.Margin = new Padding(4, 0, 0, 0);

        _brandTitle.AutoSize = true;
        _brandTitle.Text = "TROPASCAPE";
        _brandTitle.Font = Theme.Body(18f, FontStyle.Bold);
        _brandTitle.ForeColor = Color.White;

        _brandSubtitle.AutoSize = true;
        _brandSubtitle.Text = "CAFÉ / OPERATIONS";
        _brandSubtitle.Font = Theme.Body(8.5f, FontStyle.Bold);
        _brandSubtitle.ForeColor = Theme.Sun;
        _brandSubtitle.Margin = new Padding(0, 2, 0, 0);

        _brandBlock.Controls.Add(_brandTitle);
        _brandBlock.Controls.Add(_brandSubtitle);

        // Row 1: workspace label
        _workspaceLabel.AutoSize = true;
        _workspaceLabel.Text = "WORKSPACE";
        _workspaceLabel.Font = Theme.Body(8.5f, FontStyle.Bold);
        _workspaceLabel.ForeColor = Theme.SidebarMuted;
        _workspaceLabel.Margin = new Padding(4, 26, 0, 10);

        // Row 2: navigation buttons are added at run time (BuildMenu)
        _menuItems.Dock = DockStyle.Fill;
        _menuItems.FlowDirection = FlowDirection.TopDown;
        _menuItems.WrapContents = false;
        _menuItems.BackColor = Theme.Ink;
        _menuItems.Margin = new Padding(0);

        // Row 3: quote card ("A little order..."), bordered in sand
        _quoteCard.Dock = DockStyle.Fill;
        _quoteCard.BackColor = Theme.Ink;
        _quoteCard.Margin = new Padding(0, 6, 0, 6);
        _quoteCard.Paint += QuoteCard_Paint;

        _quoteText.Location = new Point(16, 36);
        _quoteText.Size = new Size(190, 44);
        _quoteText.Text = "A little order. A lot of good days.";
        _quoteText.Font = Theme.Body(10.5f, FontStyle.Bold);
        _quoteText.ForeColor = Color.White;
        _quoteText.BackColor = Theme.Ink;

        _quoteCity.AutoSize = true;
        _quoteCity.Location = new Point(16, 92);
        _quoteCity.Text = "Lapu-Lapu City, Cebu";
        _quoteCity.Font = Theme.Body(9f);
        _quoteCity.ForeColor = Theme.SidebarMuted;
        _quoteCity.BackColor = Theme.Ink;

        _quoteCard.Controls.Add(_quoteText);
        _quoteCard.Controls.Add(_quoteCity);

        // Row 4: Settings (above the user block, as in the design)
        _settingsButton.Dock = DockStyle.Fill;
        _settingsButton.Text = "Settings";
        _settingsButton.Margin = new Padding(0, 0, 0, 10);
        Theme.StyleNav(_settingsButton, active: false);
        _settingsButton.Icon = Icons.Settings;
        Theme.Round(_settingsButton, 10);

        // Row 5: user block (gold avatar, name, role)
        _userBlock.Dock = DockStyle.Fill;
        _userBlock.BackColor = Theme.Ink;
        _userBlock.Margin = new Padding(0, 0, 0, 6);

        _initialsLabel.Location = new Point(4, 14);
        _initialsLabel.Size = new Size(40, 40);
        _initialsLabel.BackColor = Theme.Sun;
        _initialsLabel.ForeColor = Theme.Ink;
        _initialsLabel.TextAlign = ContentAlignment.MiddleCenter;
        _initialsLabel.Font = Theme.Body(10.5f, FontStyle.Bold);
        _initialsLabel.Text = "--";

        _nameLabel.AutoSize = true;
        _nameLabel.Location = new Point(56, 14);
        _nameLabel.Font = Theme.Body(10f, FontStyle.Bold);
        _nameLabel.ForeColor = Color.White;
        _nameLabel.BackColor = Theme.Ink;
        _nameLabel.Text = "Signed in";

        _roleLabel.AutoSize = true;
        _roleLabel.Location = new Point(56, 35);
        _roleLabel.Font = Theme.Body(9f);
        _roleLabel.ForeColor = Theme.SidebarMuted;
        _roleLabel.BackColor = Theme.Ink;

        _userBlock.Controls.Add(_initialsLabel);
        _userBlock.Controls.Add(_nameLabel);
        _userBlock.Controls.Add(_roleLabel);

        // Row 6: log out (bottom)
        _logOutButton.Dock = DockStyle.Fill;
        _logOutButton.Text = "Log out";
        Theme.StyleDarkSecondary(_logOutButton);
        _logOutButton.Icon = Icons.LogOut;
        _logOutButton.FlatStyle = FlatStyle.Flat;
        _logOutButton.FlatAppearance.BorderSize = 0;
        _logOutButton.BackColor = Theme.Ink;
        Theme.Round(_logOutButton, 10);
        _logOutButton.Click += LogOutButton_Click;

        _sidebarLayout.Controls.Add(_brandBlock, 0, 0);
        _sidebarLayout.Controls.Add(_workspaceLabel, 0, 1);
        _sidebarLayout.Controls.Add(_menuItems, 0, 2);
        _sidebarLayout.Controls.Add(_quoteCard, 0, 3);
        _sidebarLayout.Controls.Add(_settingsButton, 0, 4);
        _sidebarLayout.Controls.Add(_userBlock, 0, 5);
        _sidebarLayout.Controls.Add(_logOutButton, 0, 6);

        _sidebar.Controls.Add(_sidebarLayout);

        // Add order: Fill first, then the edges
        Controls.Add(_contentPanel);
        Controls.Add(_header);
        Controls.Add(_sidebar);

        _sidebar.ResumeLayout(false);
        _sidebarLayout.ResumeLayout(false);
        _header.ResumeLayout(false);
        ResumeLayout(false);
        PerformLayout();
    }
}
