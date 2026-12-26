using System.Windows;
using System.Windows.Controls;
using HLAFomReader.App.Infrastructure;

namespace HLAFomReader.App.Views;

/// <summary>The two names a registered FOM goes by.</summary>
/// <param name="ShortName">What the Compare screen calls it, or null for its full name.</param>
public sealed record FomNames(string Name, string? ShortName);

/// <summary>Changes the names of a registered FOM.</summary>
public sealed partial class NamesWindow : Window {
    private NamesWindow(FomNames names) {
        InitializeComponent();

        NameBox.Text = names.Name;
        ShortNameBox.Text = names.ShortName ?? "";
        NameBox.SelectAll();
    }

    private void Name_Changed(object sender, TextChangedEventArgs e) =>
        SaveButton.IsEnabled = !string.IsNullOrWhiteSpace(NameBox.Text);

    private void Save_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    /// <summary>Shows the window and waits.</summary>
    /// <returns>The new names, or null when the user backed out.</returns>
    public static FomNames? Prompt(Window? owner, FomNames names) {
        var window = new NamesWindow(names) { Owner = owner };
        if (ModalScrim.ShowModal(window) != true) return null;

        var shortName = window.ShortNameBox.Text.Trim();
        return new FomNames(window.NameBox.Text.Trim(), shortName.Length == 0 ? null : shortName);
    }
}
