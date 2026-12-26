using System;
using System.Windows;
using System.Windows.Controls;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.Core.Registry;

namespace HLAFomReader.App.Views;

/// <summary>
/// Asks for a password: the one that opens a registry file, a new one, or both.
/// </summary>
public sealed partial class PasswordWindow : Window {
    /// <summary>What the window says about a password that does not open the file.</summary>
    public const string WrongPassword = "That password is not correct. Try again.";

    private readonly PasswordRequest _request;

    private PasswordWindow(PasswordRequest request) {
        InitializeComponent();
        _request = request;

        HeadingText.Text = request.Title;
        MessageText.Text = request.Message;
        MessageText.Visibility = VisibleWhen(request.Message.Length > 0);

        CurrentLabel.Text = request.CurrentLabel ?? "";
        CurrentPart.Visibility = VisibleWhen(request.CurrentLabel is not null);
        NewLabel.Text = request.NewLabel ?? "";
        NewPart.Visibility = VisibleWhen(request.NewLabel is not null);

        SchemePart.Visibility = VisibleWhen(request.Scheme is not null);
        (request.Scheme == EncryptionScheme.SqlCipher ? SqlCipherChoice : AegisChoice).IsChecked = true;

        CancelButton.Content = request.Cancel;
        AnotherFileButton.Visibility = VisibleWhen(request.OffersAnotherFile);
        OkButton.Content = request.Action;
        if (request.IsDestructive) OkButton.SetResourceReference(StyleProperty, "DangerButton");

        Loaded += (_, _) => (request.CurrentLabel is not null ? CurrentBox : NewBox).Focus();
    }

    private PasswordEntry? Entry { get; set; }

    private EncryptionScheme ChosenScheme =>
        SqlCipherChoice.IsChecked == true ? EncryptionScheme.SqlCipher : EncryptionScheme.Aegis256;

    private void Ok_Click(object sender, RoutedEventArgs e) {
        var (current, replacement) = (CurrentBox.Password, NewBox.Password);

        if (_request.CurrentLabel is not null && current.Length == 0) {
            Refuse("Enter the password.", CurrentBox);
            return;
        }

        if (_request.NewLabel is not null && replacement != AgainBox.Password) {
            Refuse("The two new passwords are not the same. Type them again.", NewBox, AgainBox);
            return;
        }

        if (_request.NewLabel is not null && replacement.Length == 0
            && (!_request.CanKeepCurrent || ChosenScheme == _request.Scheme)) {
            Refuse(_request.CanKeepCurrent ? "Enter a new password, or choose another encryption type." : "Enter a password.", NewBox);
            return;
        }

        if (_request.CanKeepCurrent && replacement.Length > 0 && replacement == current && ChosenScheme == _request.Scheme) {
            Refuse("The new password is the same as the current one. Enter a different one.", NewBox, AgainBox);
            return;
        }

        // A wrong password is caught here, with the window still open, so the user can try again
        // without starting the whole action over.
        if (_request.Accepts is { } accepts && !accepts(current)) {
            Refuse(WrongPassword, CurrentBox);
            return;
        }

        Entry = new PasswordEntry(current, replacement, ChosenScheme);
        DialogResult = true;
    }

    private void AnotherFile_Click(object sender, RoutedEventArgs e) {
        Entry = new PasswordEntry("", "", ChosenScheme, WantsAnotherFile: true);
        DialogResult = true;
    }

    /// <summary>Says what is wrong and puts the keyboard where it can be put right.</summary>
    private void Refuse(string reason, params PasswordBox[] boxes) {
        ErrorText.Text = reason;
        ErrorText.Visibility = Visibility.Visible;

        foreach (var box in boxes) box.Clear();
        boxes[0].Focus();
    }

    private static Visibility VisibleWhen(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Shows the window and waits for the answers.</summary>
    /// <returns>The answers, or null when the user backed out.</returns>
    public static PasswordEntry? Prompt(Window? owner, PasswordRequest request) {
        ArgumentNullException.ThrowIfNull(request);

        var window = new PasswordWindow(request);

        if (owner is not null) window.Owner = owner;
        else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        return ModalScrim.ShowModal(window) == true ? window.Entry : null;
    }

    /// <summary>What to ask when a password is being set for the first time.</summary>
    public static PasswordRequest ForNewPassword => new("Set a Password", "Set Password") {
        Message = "If you forget it, nobody can open this registry file.",
        NewLabel = "New Password",
        Scheme = FomDatabase.DefaultScheme,
    };
}
