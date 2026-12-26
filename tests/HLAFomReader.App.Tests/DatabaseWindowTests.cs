using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.App.ViewModels;
using HLAFomReader.App.Views;
using HLAFomReader.Core.Registry;
using Xunit;

namespace HLAFomReader.App.Tests;

/// <summary>
/// The windows that protect the registry database: the Settings screen in each encryption state, the
/// password dialog, and the picker shown at startup. Each is laid out for real, off-screen, in both
/// themes, so a missing resource or a broken binding fails here rather than in front of the user.
/// </summary>
[Collection(WpfCollection.Name)]
public sealed class DatabaseWindowTests {
    private readonly WpfAppFixture _wpf;

    public DatabaseWindowTests(WpfAppFixture wpf) => _wpf = wpf;

    [Fact]
    public void SettingsShowsTheRightActionsForEachEncryptionState() {
        var problems = _wpf.Invoke(() => WithBindingErrors(() => {
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark }) {
                ThemeManager.Apply(theme, persist: false);

                foreach (var scheme in new EncryptionScheme?[] { EncryptionScheme.Aegis256, EncryptionScheme.SqlCipher, null }) {
                    using var model = new SettingsViewModel();
                    model.UpdateDatabase(@"X:\example\registry.db", scheme);
                    model.UpdateFomCount(3);

                    var window = Host(new SettingsView { DataContext = model });
                    try {
                        var shown = Visible<Button>(window).Select(Label).ToList();
                        var encrypted = scheme is not null;

                        Assert.Equal(encrypted, shown.Contains("Change Password"));
                        Assert.Equal(encrypted, shown.Contains("Remove Password"));
                        Assert.Equal(!encrypted, shown.Contains("Set Password"));
                        Assert.Contains("Open Another File", shown);
                        Assert.Contains("Create New File", shown);

                        var texts = Visible<TextBlock>(window).Select(t => t.Text).ToList();
                        Assert.Contains(model.PasswordState, texts);
                    } finally {
                        window.Close();
                    }
                }
            }
        }));

        Assert.Empty(problems);
    }

    private static readonly PasswordRequest s_change = new("Change the Password", "Change Password") {
        CurrentLabel = "Current Password",
        NewLabel = "New Password",
        CanKeepCurrent = true,
        Scheme = EncryptionScheme.Aegis256,
        Accepts = password => password == "right",
    };

    /// <summary>The window asks only for what its request names.</summary>
    [Fact]
    public void ThePasswordWindowAsksForWhatItIsTold() => _wpf.Invoke(() => {
        var open = Password(new PasswordRequest("Enter the Password", "Open") {
            CurrentLabel = "Password for registry.db",
            OffersAnotherFile = true,
            Cancel = "Exit",
        });
        try {
            Assert.True(Named<FrameworkElement>(open, "CurrentPart").IsVisible);
            Assert.False(Named<FrameworkElement>(open, "NewPart").IsVisible);
            Assert.False(Named<FrameworkElement>(open, "SchemePart").IsVisible);
            Assert.Equal(new[] { "Exit", "Open Another File", "Open" },
                new[] { "CancelButton", "AnotherFileButton", "OkButton" }.Select(name => Named<Button>(open, name).Content));
        } finally {
            open.Close();
        }

        var set = Password(PasswordWindow.ForNewPassword);
        try {
            Assert.False(Named<FrameworkElement>(set, "CurrentPart").IsVisible);
            Assert.True(Named<FrameworkElement>(set, "NewPart").IsVisible);
            Assert.False(Named<FrameworkElement>(set, "AnotherFileButton").IsVisible);

            // The choice of encryption is there, folded away, on the recommended one.
            Assert.False(Named<Expander>(set, "SchemePart").IsExpanded);
            Assert.True(Named<RadioButton>(set, "AegisChoice").IsChecked);
        } finally {
            set.Close();
        }
    });

    /// <summary>A wrong answer is turned down with the window still open, and says what is wrong.</summary>
    [Theory]
    [InlineData("", "", "", "Enter the password.")]
    [InlineData("right", "one", "two", "The two new passwords are not the same. Type them again.")]
    [InlineData("right", "", "", "Enter a new password, or choose another encryption type.")]
    [InlineData("wrong", "new", "new", PasswordWindow.WrongPassword)]
    [InlineData("right", "right", "right", "The new password is the same as the current one. Enter a different one.")]
    public void AWrongAnswerIsTurnedDownInPlace(string current, string replacement, string again, string reason) => _wpf.Invoke(() => {
        var dialog = Password(s_change);
        try {
            Named<PasswordBox>(dialog, "CurrentBox").Password = current;
            Named<PasswordBox>(dialog, "NewBox").Password = replacement;
            Named<PasswordBox>(dialog, "AgainBox").Password = again;
            Click(Named<Button>(dialog, "OkButton"));

            Assert.True(dialog.IsVisible, "the window closed on a wrong answer");
            Assert.Equal(reason, Named<TextBlock>(dialog, "ErrorText").Text);
            Assert.True(Named<TextBlock>(dialog, "ErrorText").IsVisible);
        } finally {
            dialog.Close();
        }
    });

    /// <summary>A FOM can be renamed, but not to nothing.</summary>
    [Fact]
    public void TheRenameWindowNeedsAName() => _wpf.Invoke(() => {
        var window = Show((Window)Activator.CreateInstance(typeof(NamesWindow),
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
            null, new object[] { new FomNames("Harbour", "HB") }, null)!);
        try {
            Assert.Equal(("Harbour", "HB"), (Named<TextBox>(window, "NameBox").Text, Named<TextBox>(window, "ShortNameBox").Text));

            Named<TextBox>(window, "NameBox").Text = "  ";
            Assert.False(Named<Button>(window, "SaveButton").IsEnabled);
            Named<TextBox>(window, "NameBox").Text = "Port";
            Assert.True(Named<Button>(window, "SaveButton").IsEnabled);
        } finally {
            window.Close();
        }
    });

    [Fact]
    public void ThePickerLaysOutInBothThemes() {
        var problems = _wpf.Invoke(() => WithBindingErrors(() => {
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark }) {
                ThemeManager.Apply(theme, persist: false);

                var picker = Show((Window)Activator.CreateInstance(typeof(DatabasePickerWindow),
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                    null, new object[] { @"X:\example\registry.db" }, null)!);
                try {
                    var shown = Visible<Button>(picker).Select(Label).ToList();
                    Assert.Equal(new[] { "Exit", "Open Existing File", "Save Elsewhere", "Create" }, shown.Where(label => label.Length > 0));
                    Assert.Contains(Visible<TextBlock>(picker), t => t.Text == @"It will be saved as registry.db in X:\example");
                } finally {
                    picker.Close();
                }
            }
        }));

        Assert.Empty(problems);
    }

    // ---- helpers --------------------------------------------------------------------------------

    /// <summary>Runs <paramref name="body"/> with binding errors collected, restoring the theme after.</summary>
    private static List<string> WithBindingErrors(Action body) {
        var starting = ThemeManager.Current;
        var listener = new CollectingTraceListener();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error | SourceLevels.Warning;

        try {
            body();
        } finally {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
            ThemeManager.Apply(starting, persist: false);
        }

        return listener.Messages.ToList();
    }

    private static PasswordWindow Password(PasswordRequest request) =>
        (PasswordWindow)Show((PasswordWindow)Activator.CreateInstance(typeof(PasswordWindow),
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null,
            new object[] { request }, null)!);

    private static Window Host(FrameworkElement content) =>
        Show(new Window { Content = content, Width = 1100, Height = 820 });

    /// <summary>Shows a window off-screen and lays it out, without taking focus from the test run.</summary>
    private static Window Show(Window window) {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -10000;
        window.Top = -10000;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Show();
        window.UpdateLayout();
        return window;
    }

    private static T Named<T>(Window window, string name) where T : class =>
        window.FindName(name) as T ?? throw new InvalidOperationException($"No {typeof(T).Name} named {name}.");

    private static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));

    private static string Label(Button button) => button.Content switch {
        string text => text,
        DependencyObject content => string.Join(" ", Descendants<TextBlock>(content).Select(t => t.Text)).Trim(),
        _ => "",
    };

    /// <summary>A text block's words, whether set as Text or as Runs.</summary>
    private static IEnumerable<T> Visible<T>(DependencyObject root) where T : FrameworkElement =>
        Descendants<T>(root).Where(e => e.IsVisible);

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
