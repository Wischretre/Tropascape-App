#nullable enable
using System.Drawing;
using System.Windows.Forms;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Forms;

partial class LoginForm
{
    private System.ComponentModel.IContainer? components = null;

    // Left panel: sand, brand, logo, headline, footer (web Login.js left section)
    private TableLayoutPanel _split = null!;
    private Panel _leftPanel = null!;
    private Label _brandLabel = null!;
    private Label _taglineLabel = null!;
    private Panel _logoFrame = null!;
    private PictureBox _logoPicture = null!;
    private Label _logoMissingLabel = null!;
    private Label _headlineLabel = null!;
    private Label _footerLabel = null!;

    // Right panel: cream, centered sign-in column (web Login.js right section, max-w-md)
    private Panel _rightPanel = null!;
    private Panel _loginColumn = null!;
    private Label _eyebrowLabel = null!;
    private Label _titleLabel = null!;
    private Label _emailLabel = null!;
    private InputFrame _emailFrame = null!;
    private TextBox _emailBox = null!;
    private Panel _emailIcon = null!;
    private Label _passwordLabel = null!;
    private InputFrame _passwordFrame = null!;
    private TextBox _passwordBox = null!;
    private Panel _passwordToggle = null!;
    private CheckBox _rememberCheck = null!;
    private Button _logInButton = null!;
    private Label _messageLabel = null!;
    private Panel _noteBox = null!;
    private Label _noteLabel = null!;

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
        _split = new TableLayoutPanel();
        _leftPanel = new Panel();
        _brandLabel = new Label();
        _taglineLabel = new Label();
        _logoFrame = new Panel();
        _logoPicture = new PictureBox();
        _logoMissingLabel = new Label();
        _headlineLabel = new Label();
        _footerLabel = new Label();

        _rightPanel = new Panel();
        _loginColumn = new Panel();
        _eyebrowLabel = new Label();
        _titleLabel = new Label();
        _emailLabel = new Label();
        _emailBox = new TextBox { Name = "EmailBox" };
        _emailFrame = new InputFrame(_emailBox);
        _emailIcon = new Panel();
        _passwordLabel = new Label();
        _passwordBox = new TextBox { Name = "PasswordBox" };
        _passwordFrame = new InputFrame(_passwordBox);
        _passwordToggle = new Panel();
        _rememberCheck = new CheckBox();
        _logInButton = new Button { Name = "LogInButton" };
        _messageLabel = new Label();
        _noteBox = new Panel();
        _noteLabel = new Label();

        SuspendLayout();
        _split.SuspendLayout();
        _leftPanel.SuspendLayout();
        _rightPanel.SuspendLayout();

        // Form: maximized, two equal columns (web: grid lg:grid-cols-2, sand left, cream right).
        // DPI mode: sizes scale with the monitor's DPI, so text and boxes keep their proportions.
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(1280, 800);
        MinimumSize = new Size(1100, 720);
        WindowState = FormWindowState.Maximized;
        StartPosition = FormStartPosition.CenterScreen;
        Text = "Tropascape Log In";
        BackColor = Theme.Cream;
        ForeColor = Theme.Ink;
        Font = Theme.Body();
        Resize += LoginForm_Resize;

        _split.Dock = DockStyle.Fill;
        _split.ColumnCount = 2;
        _split.RowCount = 1;
        _split.Margin = new Padding(0);
        _split.Padding = new Padding(0);
        _split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        _split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        _split.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        _split.Controls.Add(_leftPanel, 0, 0);
        _split.Controls.Add(_rightPanel, 1, 0);

        // LEFT: web padding is px-12 py-8 on large screens (48 px and 32 px).
        _leftPanel.Dock = DockStyle.Fill;
        _leftPanel.BackColor = Theme.Sand;
        _leftPanel.Padding = new Padding(48, 32, 48, 32);

        // Web h2: text-3xl, extrabold, ink.
        _brandLabel.Dock = DockStyle.Top;
        _brandLabel.Height = 48;
        _brandLabel.Text = "TROPASCAPE";
        _brandLabel.Font = Theme.Body(Theme.Text3xl, FontStyle.Bold);
        _brandLabel.ForeColor = Theme.Ink;
        _brandLabel.TextAlign = ContentAlignment.MiddleLeft;

        // Web tagline: text-xs, semibold, clay-link, wide tracking, large-screen text.
        _taglineLabel.Dock = DockStyle.Top;
        _taglineLabel.Height = 22;
        _taglineLabel.Text = "CAFÉ & HANGOUT / LAPU-LAPU CITY, CEBU";
        _taglineLabel.Font = Theme.Body(Theme.TextXs, FontStyle.Bold);
        _taglineLabel.ForeColor = Theme.ClayLink;
        _taglineLabel.TextAlign = ContentAlignment.MiddleLeft;

        // Web footer: text-xs, muted, regular weight, with a star between the two parts.
        _footerLabel.Dock = DockStyle.Bottom;
        _footerLabel.Height = 24;
        _footerLabel.Text = "A LITTLE ORDER. A LOT OF GOOD DAYS.   ✦   EST. CEBU";
        _footerLabel.Font = Theme.Body(Theme.TextXs);
        _footerLabel.ForeColor = Theme.Muted;
        _footerLabel.TextAlign = ContentAlignment.MiddleLeft;

        // Web headline: text-3xl, bold, leading-tight, two lines.
        _headlineLabel.Dock = DockStyle.Bottom;
        _headlineLabel.Height = 84;
        _headlineLabel.Text = "Good vibes outside. Great" + Environment.NewLine + "operations inside.";
        _headlineLabel.Font = Theme.Body(Theme.Text3xl, FontStyle.Bold);
        _headlineLabel.ForeColor = Theme.Ink;
        _headlineLabel.TextAlign = ContentAlignment.MiddleLeft;

        // Web logo: object-contain, rounded-md, centered, mt-6 below the tagline on large screens.
        _logoFrame.Dock = DockStyle.Fill;
        _logoFrame.BackColor = Theme.Sand;
        _logoFrame.Padding = new Padding(0);
        _logoFrame.Margin = new Padding(0, 24, 0, 16);

        _logoPicture.Dock = DockStyle.Fill;
        _logoPicture.SizeMode = PictureBoxSizeMode.Zoom;
        _logoPicture.BackColor = Theme.Sand;

        _logoMissingLabel.Dock = DockStyle.Fill;
        _logoMissingLabel.Visible = false;
        _logoMissingLabel.TextAlign = ContentAlignment.MiddleCenter;
        _logoMissingLabel.ForeColor = Theme.Cream;
        _logoMissingLabel.BackColor = Theme.ClaySoft;
        _logoMissingLabel.Font = Theme.Body(Theme.TextXs);
        _logoMissingLabel.Text = "Logo file missing: copy login-logo.png to the Assets folder";

        _logoFrame.Controls.Add(_logoPicture);
        _logoFrame.Controls.Add(_logoMissingLabel);

        // Add order: the fill control first, then the edges. The last-added edge control docks first (top and bottom).
        _leftPanel.Controls.Add(_logoFrame);
        _leftPanel.Controls.Add(_headlineLabel);
        _leftPanel.Controls.Add(_footerLabel);
        _leftPanel.Controls.Add(_taglineLabel);
        _leftPanel.Controls.Add(_brandLabel);

        // RIGHT: cream panel with the sign-in column centered (web: flex items-center justify-center).
        _rightPanel.Dock = DockStyle.Fill;
        _rightPanel.BackColor = Theme.Cream;
        _rightPanel.Controls.Add(_loginColumn);

        // Column: 448 px wide (web max-w-md); height covers the eyebrow through the note box.
        _loginColumn.Size = new Size(Theme.LoginColumnWidth, 476);
        _loginColumn.BackColor = Theme.Cream;

        // Web eyebrow: text-xs, semibold, clay-link.
        _eyebrowLabel.AutoSize = true;
        _eyebrowLabel.Location = new Point(0, 0);
        _eyebrowLabel.Font = Theme.Body(Theme.TextXs, FontStyle.Bold);
        _eyebrowLabel.ForeColor = Theme.ClayLink;
        _eyebrowLabel.Text = "YOUR DAILY OPERATIONS, IN ONE PLACE";

        // Web h1: mt-2, text-4xl, bold.
        _titleLabel.AutoSize = true;
        _titleLabel.Location = new Point(0, 24);
        _titleLabel.Font = Theme.Body(Theme.Text4xl, FontStyle.Bold);
        _titleLabel.ForeColor = Theme.Ink;
        _titleLabel.Text = "Welcome back.";

        // Web label: text-sm, semibold, ink, mb-2 (8 px) above the field.
        _emailLabel.AutoSize = true;
        _emailLabel.Location = new Point(0, 92);
        _emailLabel.Font = Theme.Body(Theme.TextSm, FontStyle.Bold);
        _emailLabel.ForeColor = Theme.Ink;
        _emailLabel.Text = "Username or email";

        // Web input: rounded-md, gray border, py-3, pr-12 (room for the icon), focus ring clay.
        _emailBox.Font = Theme.Body(Theme.TextBase);
        _emailFrame.Location = new Point(0, 116);
        _emailFrame.Size = new Size(Theme.LoginColumnWidth, Theme.InputHeight);

        // Web icon: MAIL, absolute right-4, muted, not clickable.
        _emailIcon.Dock = DockStyle.Right;
        _emailIcon.Width = 44;
        _emailIcon.BackColor = Theme.White;
        _emailIcon.Paint += (_, e) =>
            Icons.Mail(e.Graphics, new Rectangle(12, (_emailIcon.Height - 20) / 2, 20, 20), Theme.Muted);
        _emailFrame.Controls.Add(_emailIcon);

        _passwordLabel.AutoSize = true;
        _passwordLabel.Location = new Point(0, 176);
        _passwordLabel.Font = Theme.Body(Theme.TextSm, FontStyle.Bold);
        _passwordLabel.ForeColor = Theme.Ink;
        _passwordLabel.Text = "Password";

        _passwordBox.PasswordChar = '*';
        _passwordBox.UseSystemPasswordChar = false;
        _passwordBox.Font = Theme.Body(Theme.TextBase);
        _passwordBox.KeyDown += PasswordBox_KeyDown;
        _emailBox.KeyDown += EmailBox_KeyDown;
        _passwordFrame.Location = new Point(0, 200);
        _passwordFrame.Size = new Size(Theme.LoginColumnWidth, Theme.InputHeight);

        // Web toggle: an eye icon button at the right of the password field (EYE / EYE_OFF).
        _passwordToggle.Dock = DockStyle.Right;
        _passwordToggle.Width = 44;
        _passwordToggle.BackColor = Theme.White;
        _passwordToggle.Cursor = Cursors.Hand;
        _passwordToggle.Paint += (_, e) =>
        {
            Action<Graphics, Rectangle, Color> icon = PasswordShown ? Icons.Eye : Icons.EyeOff;
            icon(e.Graphics, new Rectangle(12, (_passwordToggle.Height - 20) / 2, 20, 20), Theme.Muted);
        };
        _passwordToggle.Click += (_, _) => TogglePassword();
        _passwordFrame.Controls.Add(_passwordToggle);

        // Web: "Remember me" is shown checked, text-sm, not wired (the web does not wire it either).
        _rememberCheck.AutoSize = true;
        _rememberCheck.Location = new Point(0, 260);
        _rememberCheck.Checked = true;
        _rememberCheck.Text = "Remember me";
        _rememberCheck.Font = Theme.Body(Theme.TextSm);
        _rememberCheck.ForeColor = Theme.Ink;

        // Web button: w-full, rounded-md, bg-clay, py-3.5, semibold white text, hover 90% opacity.
        _logInButton.Location = new Point(0, 296);
        _logInButton.Size = new Size(Theme.LoginColumnWidth, Theme.ButtonHeight);
        _logInButton.Text = "Log in →";
        Theme.StylePrimary(_logInButton);
        _logInButton.FlatAppearance.MouseOverBackColor = Theme.Tint(Theme.Clay, 0.9f);
        _logInButton.FlatAppearance.MouseDownBackColor = Theme.Tint(Theme.Clay, 0.8f);
        _logInButton.Font = Theme.Body(Theme.TextBase, FontStyle.Bold);
        Theme.Round(_logInButton, Theme.RadiusControl);
        _logInButton.Click += LogInButton_Click;

        // Web message line: mt-3, text-sm. Muted while signing in, danger for errors.
        _messageLabel.Location = new Point(0, 360);
        _messageLabel.Size = new Size(Theme.LoginColumnWidth, 20);
        _messageLabel.Font = Theme.Body(Theme.TextSm);
        _messageLabel.ForeColor = Theme.Danger;
        _messageLabel.Text = string.Empty;

        // Web note: mt-6 flex gap-3, rounded-md, bg-sand/40, p-4, text-sm muted, with a shield icon.
        _noteBox.Location = new Point(0, 404);
        _noteBox.Size = new Size(Theme.LoginColumnWidth, 72);
        _noteBox.BackColor = Theme.Tint(Theme.Sand, 0.40f);
        _noteBox.Paint += (_, e) =>
            Icons.Shield(e.Graphics, new Rectangle(16, 24, 20, 20), Theme.Muted);

        _noteLabel.Location = new Point(48, 14);
        _noteLabel.Size = new Size(384, 44);
        _noteLabel.Font = Theme.Body(Theme.TextSm);
        _noteLabel.ForeColor = Theme.Muted;
        _noteLabel.BackColor = _noteBox.BackColor;
        _noteLabel.Text = "Use your individual employee account. Need access? Contact the CEO for account creation.";
        _noteBox.Controls.Add(_noteLabel);

        _loginColumn.Controls.Add(_eyebrowLabel);
        _loginColumn.Controls.Add(_titleLabel);
        _loginColumn.Controls.Add(_emailLabel);
        _loginColumn.Controls.Add(_emailFrame);
        _loginColumn.Controls.Add(_passwordLabel);
        _loginColumn.Controls.Add(_passwordFrame);
        _loginColumn.Controls.Add(_rememberCheck);
        _loginColumn.Controls.Add(_logInButton);
        _loginColumn.Controls.Add(_messageLabel);
        _loginColumn.Controls.Add(_noteBox);

        Controls.Add(_split);

        _rightPanel.ResumeLayout(false);
        _leftPanel.ResumeLayout(false);
        _split.ResumeLayout(false);
        ResumeLayout(false);
        PerformLayout();
    }
}
