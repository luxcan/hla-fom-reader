using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Threading;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.App.ViewModels;
using HLAFomReader.Core.Reporting;
using HLAFomReader.App.Views;
using HLAFomReader.Core.Registry;

namespace HLAFomReader.App.Tests;

/// <summary>
/// Runs a <see cref="RegistryViewModel"/> against a throwaway database, a scripted dialog service
/// and a private copy of the made-up FOMs in tests/TestData.
/// </summary>
/// <remarks>
/// The copy matters: several of these tests break, lock or delete the file they registered, and
/// doing that to the checked-in test data would poison every other test in the run.
/// </remarks>
internal static class RegistryHarness {
    /// <summary>
    /// Runs <paramref name="body"/> on the WPF thread against a fresh store and work folder, and
    /// removes both afterwards.
    /// </summary>
    /// <param name="wpf">The fixture whose dispatcher the body runs on.</param>
    /// <param name="body">The test, given the view model, the dialogs, the work folder and the store.</param>
    /// <param name="withTestData">
    /// True to copy the made-up FOMs in tests/TestData into the work folder; false for a test that
    /// writes every file it uses, so the work folder starts empty.
    /// </param>
    internal static void Run(
        WpfAppFixture wpf,
        Action<RegistryViewModel, ScriptedDialogs, string, IFomRepository> body,
        bool withTestData = true) {
        wpf.Invoke(() => {
            var databasePath = Path.Combine(Path.GetTempPath(), $"hlafomreader-reg-{Guid.NewGuid():N}.db");
            var work = Path.Combine(Path.GetTempPath(), $"hlafomreader-work-{Guid.NewGuid():N}");
            Directory.CreateDirectory(work);

            try {
                if (withTestData) {
                    foreach (var file in Directory.GetFiles(TestData.Folder))
                        File.Copy(file, Path.Combine(work, Path.GetFileName(file)));
                }

                using var repository = new SqliteFomRepository(databasePath);

                var dialogs = new ScriptedDialogs();
                var vm = new RegistryViewModel(repository, dialogs);
                vm.Load();

                body(vm, dialogs, work, repository);
            } finally {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                foreach (var suffix in new[] { "", "-wal", "-shm" })
                    if (File.Exists(databasePath + suffix)) File.Delete(databasePath + suffix);
                try { Directory.Delete(work, recursive: true); } catch (IOException) { }
            }
        });
    }

    /// <summary>
    /// Runs an async command to completion, pumping the dispatcher so its continuations run.
    /// </summary>
    internal static void Execute(AsyncRelayCommand command) {
        var task = command.ExecuteAsync();
        var deadline = DateTime.UtcNow.AddSeconds(60);

        while (!task.IsCompleted && DateTime.UtcNow < deadline) {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(10);
        }

        task.GetAwaiter().GetResult();
        Drain();
    }

    internal static void Drain() {
        for (var i = 0; i < 6; i++) {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            Thread.Sleep(15);
        }
    }

    /// <summary>Answers the registration dialogs with scripted values and records what was shown.</summary>
    internal sealed class ScriptedDialogs : IDialogService {
        public List<FomRegistrationRequest> Next { get; set; } = new();
        public bool ConfirmAnswer { get; set; }

        /// <summary>Answers each confirmation in place of <see cref="ConfirmAnswer"/> when set.</summary>
        public Func<string, bool>? OnConfirm { get; set; }
        public List<string> Errors { get; } = new();

        /// <summary>Where the save prompt reports the user chose, or null for a cancel.</summary>
        public string? SavePath { get; set; }

        /// <summary>The file name each save prompt opened with, in order.</summary>
        public List<string> SaveSuggestions { get; } = new();

        /// <summary>The message of every confirmation asked for, in order.</summary>
        public List<string> Confirmations { get; } = new();

        /// <summary>What the Register window was opened with again after a refusal.</summary>
        public List<FomRegistrationRequest> Reopened { get; } = new();

        /// <summary>What to register when the window opens again, or null to close it.</summary>
        public List<FomRegistrationRequest>? NextTime { get; set; }

        public IReadOnlyList<FomRegistrationRequest>? RequestRegistrations(FomRegistrationRequest? startFrom = null) {
            if (startFrom is null) return Next;

            Reopened.Add(startFrom);
            return NextTime;
        }

        /// <summary>The names the Rename window answers with, or null to cancel.</summary>
        public FomNames? Names { get; set; }

        public FomNames? RequestNames(FomNames current) => Names;

        /// <summary>The file an open dialog answers with, or null to cancel.</summary>
        public string? OpenPath { get; set; }

        public string[]? OpenFiles(string title, string filter, bool multiSelect = true) => OpenPath is null ? null : new[] { OpenPath };

        public string? SaveFile(string title, string filter, string defaultFileName, string defaultExt) {
            SaveSuggestions.Add(defaultFileName);
            return SavePath;
        }

        /// <summary>The label of the button each question went ahead with, in the order asked.</summary>
        public List<string> Actions { get; } = new();

        public bool Confirm(string title, string message, string action, bool isDestructive = false) {
            Actions.Add(action);
            Confirmations.Add($"{title}: {message}");
            return OnConfirm?.Invoke(message) ?? ConfirmAnswer;
        }

        public void ShowError(string title, string message, string? details = null) =>
            Errors.Add($"{title}: {message}{(details is null ? "" : $"\n{details}")}");

        public bool AskAfterError(string title, string message, string action, string? details = null) {
            Actions.Add(action);
            ShowError(title, message, details);
            return OnConfirm?.Invoke(message) ?? ConfirmAnswer;
        }

        /// <summary>What the Export window answers with. Null is a cancel; None is "just the two sheets".</summary>
        public ClassExportSelection? ExportSelection { get; set; } = ClassExportSelection.None;

        /// <summary>The FOM name each export picker opened on, in order.</summary>
        public List<string> ExportPrompts { get; } = new();

        public ClassExportSelection? RequestExportSelection(ExportSelectionViewModel model) {
            ExportPrompts.Add(model.FomName);
            return ExportSelection;
        }
    }
}
