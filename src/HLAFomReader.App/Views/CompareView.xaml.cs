using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using HLAFomReader.App.ViewModels;

namespace HLAFomReader.App.Views;

/// <summary>Interaction logic for CompareView.xaml. Only focus and scrolling; the rest is bound.</summary>
public partial class CompareView : UserControl {
    public CompareView() => InitializeComponent();

    /// <summary>Brings the selected row into view, which a list does not do when the choice came from the code.</summary>
    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) {
        var list = (ListBox)sender;
        if (list.SelectedItem is { } selected) list.ScrollIntoView(selected);
    }

    /// <summary>New content starts at its top, not where the last one was scrolled to.</summary>
    private void Detail_TargetUpdated(object? sender, DataTransferEventArgs e) {
        if (sender is FrameworkElement { Parent: ScrollViewer panel }) panel.ScrollToTop();
    }

    /// <summary>
    /// Opening a type, or going back, replaces the button that was pressed. The keyboard goes to the
    /// first one of what replaced it instead of leaving the panel.
    /// </summary>
    private void DetailPanel_Click(object sender, RoutedEventArgs e) {
        var panel = (ScrollViewer)sender;
        Dispatcher.BeginInvoke(
            () => panel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)), DispatcherPriority.Loaded);
    }

    /// <summary>The popup closes with the choice, taking the pressed button with it.</summary>
    private void Counterpart_Click(object sender, RoutedEventArgs e) => CounterpartButton.Focus();

    private void CounterpartPopup_Opened(object sender, EventArgs e) => CounterpartSearchBox.Focus();

    private void CounterpartPopup_PreviewKeyDown(object sender, KeyEventArgs e) {
        if (e.Key != Key.Escape || DataContext is not CompareViewModel vm) return;

        vm.IsCounterpartOpen = false;
        CounterpartButton.Focus();
        e.Handled = true;
    }
}
