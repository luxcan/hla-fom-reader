using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace HLAFomReader.App.Views;

/// <summary>Interaction logic for FomDetailView.xaml. Only focus and scrolling; the rest is bound.</summary>
public partial class FomDetailView : UserControl {
    public FomDetailView() => InitializeComponent();

    /// <summary>Brings the open item into view, which a list does not do when the choice came from the code.</summary>
    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) {
        if (sender is ListBox { SelectedItem: { } selected } list) list.ScrollIntoView(selected);
    }

    /// <summary>New content starts at its top, not where the last one was scrolled to.</summary>
    private void Detail_TargetUpdated(object? sender, DataTransferEventArgs e) => DetailPanel.ScrollToTop();

    /// <summary>
    /// Opening a type, or going back, often hides the button that was pressed. The keyboard then
    /// goes to Back, or to the list when there is nothing to go back to, instead of leaving the screen.
    /// </summary>
    private void Page_Click(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(() => {
            if (Keyboard.FocusedElement is UIElement { IsVisible: true } focused && IsAncestorOf(focused)) return;

            if (BackButton.IsVisible) BackButton.Focus();
            else ItemList.Focus();
        }, DispatcherPriority.Loaded);
}
