using Nelian.Forms;

namespace LoginDemo;

public partial class LoginForm
{
    private int _attempts;

    private void OnFormShown(UiEventArgs e)
    {
        txtUser.Focus();
    }

    private void OnCredentialsChanged(UiEventArgs e)
    {
        btnLogin.Enabled = txtUser.Text.Trim().Length >= 3 && txtPass.Text.Length > 0;
        lblStatus.Text = "";
    }

    private void OnUserSubmit(UiEventArgs e)
    {
        txtPass.Focus();
    }

    private void OnShowPasswordChanged(UiEventArgs e)
    {
        txtPass.Password = !chkShow.Checked;
    }

    private async Task OnLoginClick(UiEventArgs e)
    {
        if (!btnLogin.Enabled)
            return;

        lblStatus.Variant = "caption";
        lblStatus.Text = "Checking...";
        await Task.Delay(900, e.Cancellation);   // stands in for a real service call

        if (txtPass.Text != "nelian")
        {
            _attempts++;
            lblStatus.Variant = "error";
            lblStatus.Text = $"Wrong password ({_attempts}). Hint: nelian";
            txtPass.Animate("shake");
            txtPass.Focus();
            return;
        }

        lblStatus.Text = $"Welcome, {txtUser.Text}!";
        lblStatus.Variant = "body";
        btnLogin.Text = "Signed in";
        btnLogin.Enabled = false;
        txtUser.ReadOnly = txtPass.ReadOnly = true;
    }

    private void OnForgotClick(UiEventArgs e)
    {
        lblStatus.Variant = "caption";
        lblStatus.Text = "A password reset link was sent to your e-mail address.";
    }
}
