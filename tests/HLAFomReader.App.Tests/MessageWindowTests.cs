using System;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.App.Views;
using Xunit;

namespace HLAFomReader.App.Tests;

/// <summary>
/// The app's own message dialog, which replaced <see cref="MessageBox"/>.
/// </summary>
/// <remarks>
/// A Win32 message box is drawn by the shell rather than by the app, so it was the one surface that
/// could not follow the theme — a grey slab with a system icon in the middle of a window that had
/// just been carefully coloured. These tests pin the two things that make the replacement worth
/// having: it renders in both themes, and it splits a message the way every caller writes one.
/// </remarks>
[Collection(WpfCollection.Name)]
public sealed class MessageWindowTests {
    private readonly WpfAppFixture _wpf;

    public MessageWindowTests(WpfAppFixture wpf) {
        _wpf = wpf;
    }

    /// <summary>One button when there is nothing to decide, and every way out agrees with it.</summary>
    [Fact]
    public void AMessageHasOneButtonAndSaysWhatItWasGiven() => Shown(
        new Message("The File Could Not Be Saved", "Close it and try again."), window => {
            Assert.Equal("The File Could Not Be Saved", Named<TextBlock>(window, "HeadingText").Text);
            Assert.Equal("Close it and try again.", Named<TextBlock>(window, "BodyText").Text);
            Assert.False(Named<Button>(window, "SecondaryButton").IsVisible);

            var ok = Named<Button>(window, "PrimaryButton");
            Assert.Equal("OK", ok.Content);
            Assert.True(ok.IsDefault && ok.IsCancel);
            Assert.False(Named<Expander>(window, "DetailsPart").IsVisible);
        });

    /// <summary>The exception is there for somebody who needs it, and folded away for everybody else.</summary>
    [Fact]
    public void TechnicalDetailsAreFoldedAway() => Shown(
        new Message("The File Is in Use", "Close it there.", "Try Again", "Cancel", "IOException: held"), window => {
            var details = Named<Expander>(window, "DetailsPart");
            Assert.True(details.IsVisible);
            Assert.False(details.IsExpanded);
            Assert.Equal("IOException: held", Named<TextBox>(window, "DetailsText").Text);

            details.IsExpanded = true;
            Layout(window);
            Assert.True(Named<TextBox>(window, "DetailsText").IsVisible);
        });

    /// <summary>Closing a question without choosing is not a yes.</summary>
    [Fact]
    public void DismissingAQuestionIsNotAnAnswer() => Shown(
        new Message("Modules disagree", "Continue?", "Continue", "Cancel"), window => {
            Assert.Equal("Continue", Named<Button>(window, "PrimaryButton").Content);
            Assert.True(Named<Button>(window, "PrimaryButton").IsDefault);
            Assert.True(Named<Button>(window, "SecondaryButton").IsCancel);
            Assert.False(((MessageWindow)window).IsAccepted);
        });

    /// <summary>
    /// A question that removes something names the action on its button, and Enter answers Cancel, so
    /// a key pressed out of habit removes nothing.
    /// </summary>
    [Fact]
    public void ADestructiveQuestionDefaultsToCancel() => Shown(
        new Message("Unregister Harbour?", "The file is not deleted.", "Unregister", "Cancel", IsDestructive: true), window => {
            Assert.Equal("Unregister", Named<Button>(window, "PrimaryButton").Content);
            Assert.False(Named<Button>(window, "PrimaryButton").IsDefault);
            Assert.True(Named<Button>(window, "SecondaryButton").IsDefault);
        });

    /// <summary>The details name the real failure, not the layers a faulted task wraps it in.</summary>
    [Fact]
    public void DetailsNameTheCause() {
        var cause = new System.IO.IOException("The disk is full.");

        Assert.Equal("IOException: The disk is full.", ErrorDetails.Of(new AggregateException(cause)));
        Assert.Equal("InvalidOperationException: Could not write.\nIOException: The disk is full.",
            ErrorDetails.Of(new InvalidOperationException("Could not write.", cause)));
    }

    /// <summary>Shows a message off screen in both themes and runs <paramref name="check"/> on it.</summary>
    private void Shown(Message message, Action<Window> check) => _wpf.Invoke(() => {
        var starting = ThemeManager.Current;

        try {
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark }) {
                ThemeManager.Apply(theme, persist: false);

                var window = (Window)Activator.CreateInstance(typeof(MessageWindow),
                    BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { message }, null)!;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = -10000;
                window.Top = -10000;
                window.ShowActivated = false;

                try {
                    window.Show();
                    Layout(window);
                    check(window);
                } finally {
                    window.Close();
                    Drain();
                }
            }
        } finally {
            ThemeManager.Apply(starting, persist: false);
        }
    });

    private static T Named<T>(Window window, string name) where T : class => (T)window.FindName(name)!;

    private static void Layout(Window window) {
        window.UpdateLayout();
        Drain();
        window.UpdateLayout();
    }

    private static void Drain() {
        for (var i = 0; i < 4; i++) {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            Thread.Sleep(10);
        }
    }
}
