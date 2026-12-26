using System;
using System.Windows;
using HLAFomReader.App.Infrastructure;

namespace HLAFomReader.App.Views;

/// <summary>What a message says and which answers it offers.</summary>
/// <param name="Title">What happened, or the question, as a heading.</param>
/// <param name="Body">What it means and what to do. A blank line starts a new paragraph.</param>
/// <param name="Action">The button that goes ahead, named after what it does.</param>
/// <param name="Cancel">The button that does not, or null when there is nothing to decide.</param>
/// <param name="Details">For somebody asked to help: folded away until opened. Null for none.</param>
/// <param name="IsDestructive">True when the action removes something, so that Enter must not do it.</param>
public sealed record Message(
    string Title, string Body, string Action = "OK", string? Cancel = null, string? Details = null, bool IsDestructive = false);

/// <summary>Every message and yes-or-no question the app shows, in its own look.</summary>
public sealed partial class MessageWindow : Window {
    private MessageWindow(Message message) {
        InitializeComponent();

        HeadingText.Text = message.Title;
        BodyText.Text = message.Body;
        BodyText.Visibility = message.Body.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        DetailsText.Text = message.Details ?? "";
        DetailsPart.Visibility = message.Details is null ? Visibility.Collapsed : Visibility.Visible;

        PrimaryButton.Content = message.Action;

        if (message.Cancel is null) {
            // One button: Escape agrees with it, because there is no other answer to give.
            SecondaryButton.Visibility = Visibility.Collapsed;
            PrimaryButton.IsCancel = true;
            return;
        }

        SecondaryButton.Content = message.Cancel;
        SecondaryButton.IsCancel = true;

        if (!message.IsDestructive) return;

        // Enter must not remove anything, so the safe answer takes the default.
        PrimaryButton.SetResourceReference(StyleProperty, "DangerButton");
        PrimaryButton.IsDefault = false;
        SecondaryButton.IsDefault = true;
    }

    /// <summary>True once the action was chosen. Closing the window any other way is the other answer.</summary>
    public bool IsAccepted { get; private set; }

    private void Primary_Click(object sender, RoutedEventArgs e) {
        IsAccepted = true;
        DialogResult = true;
    }

    private void Secondary_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>Shows the message and waits for the answer.</summary>
    /// <param name="owner">The window it belongs to, or null while there is none, as at start-up.</param>
    /// <returns>True when the action was chosen.</returns>
    public static bool Show(Window? owner, Message message) {
        ArgumentNullException.ThrowIfNull(message);

        try {
            var window = new MessageWindow(message);

            if (owner is not null && owner.IsLoaded) window.Owner = owner;
            else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            ModalScrim.ShowModal(window);
            return window.IsAccepted;
        } catch (Exception ex) when (ex is InvalidOperationException or NullReferenceException) {
            // No dispatcher, or the application is already closing. The message still has to be delivered.
            var text = string.Join("\n\n", message.Body, message.Details).Trim();
            return MessageBox.Show(text, message.Title,
                message.Cancel is null ? MessageBoxButton.OK : MessageBoxButton.OKCancel) == MessageBoxResult.OK;
        }
    }
}
