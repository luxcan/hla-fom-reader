using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using HLAFomReader.App.ViewModels;
using HLAFomReader.Core.Registry;

namespace HLAFomReader.App.Views;

/// <summary>
/// The Settings screen. Opening another registry file and changing its password replace everything the
/// app shows, so they are asked for here and carried out by <see cref="App"/>.
/// </summary>
public partial class SettingsView : UserControl {
    public SettingsView() => InitializeComponent();

    private SettingsViewModel? Model => DataContext as SettingsViewModel;

    /// <summary>
    /// The app's window, or null while a FOM is being read into the registry file, which has to stay
    /// open until that is done. The user has then been told.
    /// </summary>
    private Window? FreeShell() {
        var shell = Window.GetWindow(this);
        if (shell?.DataContext is not MainViewModel { Registry.IsBusy: true }) return shell;

        MessageWindow.Show(shell, new Message("A FOM Is Still Being Read", "Wait until it is done, then try again."));
        return null;
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e) {
        if (Model is not { } model || FreeShell() is not { } shell) return;

        if (RegistryFileDialogs.ChooseExisting(shell, model.DatabasePath) is { } path) App.SwitchDatabase(shell, path);
    }

    private void CreateFile_Click(object sender, RoutedEventArgs e) {
        if (Model is not { } model || FreeShell() is not { } shell) return;

        var suggested = Path.Combine(model.DatabaseFolder, "new-registry.db");
        if (RegistryFileDialogs.ChooseNew(shell, suggested) is not { } path) return;

        // The save dialog has only asked whether to replace a file, not whether to replace this one.
        if (App.IsCurrent(path)) {
            MessageWindow.Show(shell, new Message("That Registry File Is Open", "Choose another name for the new one."));
            return;
        }

        if (RegistryFileDialogs.MakeRoomFor(shell, path) && App.SwitchDatabase(shell, path))
            Announce(shell, $"{Path.GetFileName(path)} was created");
    }

    private void SetPassword_Click(object sender, RoutedEventArgs e) {
        if (Model is not { } model || FreeShell() is not { } shell) return;
        if (PasswordWindow.Prompt(shell, PasswordWindow.ForNewPassword) is not { } entry) return;

        var path = model.DatabasePath;
        if (App.RekeyDatabase(shell, () => FomDatabase.EncryptPlaintext(path, entry.New, entry.Scheme),
                currentPassword: null, entry.New, "The Password Could Not Be Set"))
            Announce(shell, "The password was set");
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e) {
        if (Model is not { Scheme: { } scheme } model || FreeShell() is not { } shell) return;

        var entry = PasswordWindow.Prompt(shell, new PasswordRequest("Change the Password", "Change Password") {
            CurrentLabel = "Current Password",
            NewLabel = "New Password (leave blank to keep the current one)",
            CanKeepCurrent = true,
            Scheme = scheme,
            Accepts = OpensFile(model),
        });
        if (entry is null) return;

        var path = model.DatabasePath;

        // One at a time, the encryption first: if the second does not work, what is said about each is still true.
        if (entry.Scheme != scheme) {
            if (!App.RekeyDatabase(shell, () => FomDatabase.ChangeEncryption(path, entry.Current, entry.Scheme),
                    entry.Current, entry.Current, "The Encryption Type Could Not Be Changed"))
                return;

            Announce(shell, $"The encryption type was changed to {entry.Scheme.DisplayName()}");
        }

        if (entry.New.Length > 0 && entry.New != entry.Current
            && App.RekeyDatabase(shell, () => FomDatabase.ChangePassword(path, entry.Current, entry.New),
                entry.Current, entry.New, "The Password Could Not Be Changed")) {
            Announce(shell, entry.Scheme == scheme
                ? "The password was changed"
                : $"The password was changed, and the encryption type is now {entry.Scheme.DisplayName()}");
        }
    }

    private void RemovePassword_Click(object sender, RoutedEventArgs e) {
        if (Model is not { } model || FreeShell() is not { } shell) return;

        var entry = PasswordWindow.Prompt(shell, new PasswordRequest("Remove the Password?", "Remove Password") {
            Message = "Anyone who can open the registry file will be able to read every FOM in it.",
            CurrentLabel = "Current Password",
            Accepts = OpensFile(model),
            IsDestructive = true,
        });
        if (entry is null) return;

        var path = model.DatabasePath;
        if (App.RekeyDatabase(shell, () => FomDatabase.DecryptToPlaintext(path, entry.Current),
                entry.Current, newPassword: null, "The Password Could Not Be Removed"))
            Announce(shell, "The password was removed");
    }

    private static Func<string, bool> OpensFile(SettingsViewModel model) {
        var path = model.DatabasePath;
        return password => FomDatabase.CanOpen(path, password);
    }

    /// <summary>Says what was done. The app's contents were replaced by it, so the new ones are asked to.</summary>
    private static void Announce(Window shell, string text) => (shell.DataContext as MainViewModel)?.ShowNotice(new Notice(text));
}
