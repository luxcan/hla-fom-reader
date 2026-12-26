using System.Windows;
using System.Windows.Controls;

namespace HLAFomReader.App.Views;

/// <summary>
/// The bar across the top of every dialog: the app's name and a way out. What the dialog is about is
/// the heading under it.
/// </summary>
public partial class DialogTitleBar : UserControl {
    public DialogTitleBar() => InitializeComponent();

    /// <summary>Closes the dialog without an answer, as Escape does.</summary>
    private void Close_Click(object sender, RoutedEventArgs e) => Window.GetWindow(this)?.Close();
}
