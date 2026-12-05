using MobaDesk.Services;

namespace MobaDesk.Dialogs;

public sealed partial class PasswordDialog : DialogWindow
{
    public string Password => PasswordInput.Text ?? string.Empty;

    public bool RememberPassword => RememberCheck.IsChecked == true;

    public PasswordDialog(string title, string message, string? primaryButtonText = null,
        string? passwordPlaceholder = null, bool allowRemember = true)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        PrimaryButtonText = primaryButtonText ?? Localization.T("Password.Connect");
        CloseButtonText = Localization.T("Common.Cancel");
        DefaultButton = ContentDialogButton.Primary;
        PasswordInput.PlaceholderText = passwordPlaceholder ?? Localization.T("Common.Password");
        RememberCheck.IsVisible = allowRemember;

        Opened += (_, _) => PasswordInput.Focus();
        PrimaryButtonClick += (_, args) =>
        {
            if (string.IsNullOrEmpty(PasswordInput.Text))
            {
                args.Cancel = true;
            }
        };
    }
}
