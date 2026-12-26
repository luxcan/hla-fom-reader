using System;
using System.IO;
using System.Windows;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.Core.Registry;

namespace HLAFomReader.App.Views;

/// <summary>The registry file the user settled on.</summary>
/// <param name="Path">Where it is, or will be.</param>
/// <param name="Password">The password for a new file, or null for none, and for a file that exists.</param>
/// <param name="Scheme">How a new file with a password is encrypted.</param>
public sealed record DatabaseChoice(string Path, string? Password = null, EncryptionScheme Scheme = FomDatabase.DefaultScheme);

/// <summary>The first window of a new installation: where the registry file goes.</summary>
public sealed partial class DatabasePickerWindow : Window {
    private readonly string _suggestedPath;

    private DatabasePickerWindow(string suggestedPath) {
        InitializeComponent();
        _suggestedPath = suggestedPath;

        var name = Path.GetFileName(suggestedPath);
        var folder = Path.GetDirectoryName(suggestedPath) ?? "";
        DestinationText.Text = SameFolder(folder, AppContext.BaseDirectory)
            ? $"It will be saved next to the app as {name}."
            : $"It will be saved as {name} in {folder}";
    }

    private DatabaseChoice? Choice { get; set; }

    private void Create_Click(object sender, RoutedEventArgs e) {
        // Somebody's FOMs may be in it, so a file that is already there is offered, never replaced.
        if (File.Exists(_suggestedPath)) {
            if (MessageWindow.Show(this, new Message("There Is Already a Registry File Here",
                    $"{_suggestedPath}\n\nTo start with an empty one instead, choose Save Elsewhere.", "Open It", "Cancel")))
                Accept(new DatabaseChoice(_suggestedPath));
            return;
        }

        CreateAt(_suggestedPath);
    }

    private void SaveElsewhere_Click(object sender, RoutedEventArgs e) {
        if (RegistryFileDialogs.ChooseNew(this, _suggestedPath) is { } path) CreateAt(path);
    }

    private void OpenExisting_Click(object sender, RoutedEventArgs e) {
        // Whether it needs a password depends on the file itself, and only opening it can tell.
        if (RegistryFileDialogs.ChooseExisting(this, _suggestedPath) is { } path) Accept(new DatabaseChoice(path));
    }

    private void CreateAt(string path) {
        PasswordEntry? password = null;

        if (ProtectWithPassword.IsChecked == true) {
            // Backing out of the password returns here, where the box can be unticked.
            password = PasswordWindow.Prompt(this, PasswordWindow.ForNewPassword);
            if (password is null) return;
        }

        if (!RegistryFileDialogs.MakeRoomFor(this, path)) return;

        Accept(password is null ? new DatabaseChoice(path) : new DatabaseChoice(path, password.New, password.Scheme));
    }

    private void Accept(DatabaseChoice choice) {
        Choice = choice;
        DialogResult = true;
    }

    private static bool SameFolder(string a, string b) => string.Equals(
        Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Shows the window and waits.</summary>
    /// <param name="suggestedPath">Where the file goes unless the user says otherwise.</param>
    /// <returns>The choice, or null when the user left.</returns>
    public static DatabaseChoice? Prompt(string suggestedPath) {
        var window = new DatabasePickerWindow(suggestedPath);
        return ModalScrim.ShowModal(window) == true ? window.Choice : null;
    }
}
