using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Forms;

/// <summary>
/// Sign-in screen (web pages/auth/Login.js). Closes with DialogResult.OK only after an active account and its permissions load.
/// Enter in either field submits, as on the web form.
/// </summary>
public partial class LoginForm : Form
{
    private const string SigningInText = "Signing in...";
    private const string LogInText = "Log in →";

    private readonly AuthService _auth;
    private readonly PermissionService _permissions;
    private bool _passwordShown;

    public LoginForm(AuthService auth, PermissionService permissions)
    {
        _auth = auth;
        _permissions = permissions;

        InitializeComponent();
        LoadLogo();
    }

    /// <summary>Permissions loaded for the signed-in user. Set only when sign-in succeeds.</summary>
    public Dictionary<string, bool>? LoadedPermissions { get; private set; }

    /// <summary>True while the password text is visible (drives the eye icon).</summary>
    private bool PasswordShown => _passwordShown;

    private async void LogInButton_Click(object? sender, EventArgs e)
    {
        SetMessage(string.Empty);
        SetBusy(true);

        try
        {
            AuthResult result = await _auth.SignInAsync(_emailBox.Text, _passwordBox.Text);

            if (!result.Succeeded)
            {
                SetMessage(result.Message, isError: true);
                return;
            }

            try
            {
                LoadedPermissions = await _permissions.LoadAsync();
            }
            catch (ServiceException)
            {
                await _auth.SignOutAsync();
                SetMessage("Could not load your permissions. Try again.", isError: true);
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>Loads the brand logo. The web uses login-logo.png; the older tropascape-logo.png name is also accepted.</summary>
    private void LoadLogo()
    {
        foreach (string name in new[] { "login-logo.png", "tropascape-logo.png" })
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Assets", name);

            if (File.Exists(path))
            {
                _logoPicture.Image = Image.FromFile(path);
                _logoMissingLabel.Visible = false;
                return;
            }
        }

        _logoPicture.Visible = false;
        _logoMissingLabel.Visible = true;
    }

    private void LoginForm_Resize(object? sender, EventArgs e)
    {
        // Keep the sign-in column centered in the cream right panel (web: items-center justify-center).
        _loginColumn.Location = new Point(
            Math.Max(0, (_rightPanel.ClientSize.Width - _loginColumn.Width) / 2),
            Math.Max(0, (_rightPanel.ClientSize.Height - _loginColumn.Height) / 2));
    }

    private void EmailBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter)
        {
            return;
        }

        e.SuppressKeyPress = true;
        _logInButton.PerformClick();
    }

    private void PasswordBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter)
        {
            return;
        }

        e.SuppressKeyPress = true;
        _logInButton.PerformClick();
    }

    /// <summary>Shows or hides the password text and redraws the eye icon.</summary>
    private void TogglePassword()
    {
        _passwordShown = !_passwordShown;
        _passwordBox.PasswordChar = _passwordShown ? '\0' : '*';
        _passwordToggle.Invalidate();
    }

    /// <summary>
    /// Busy state (web: disabled submit at 50% opacity, and "Signing in..." on the message line).
    /// The button keeps its web text; only the message line changes.
    /// </summary>
    private void SetBusy(bool busy)
    {
        _logInButton.Enabled = !busy;
        _logInButton.BackColor = busy ? Theme.Tint(Theme.Clay, 0.5f) : Theme.Clay;
        _logInButton.Text = LogInText;
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;

        if (busy)
        {
            SetMessage(SigningInText, isError: false);
        }
        else if (_messageLabel.Text == SigningInText)
        {
            SetMessage(string.Empty, isError: false);
        }
    }

    private void SetMessage(string message, bool isError = true)
    {
        _messageLabel.Text = message;
        _messageLabel.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }
}
