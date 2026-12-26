using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using HLAFomReader.App.Infrastructure;
using HLAFomReader.App.ViewModels;
using HLAFomReader.App.Views;
using HLAFomReader.Core.Registry;
using Xunit;

namespace HLAFomReader.App.Tests;

/// <summary>
/// What the Registry screen does when registering or re-parsing goes wrong.
/// </summary>
/// <remarks>
/// These exist because the failures used to be silent. A file that has been moved, locked by another
/// program or edited into something that no longer parses would be caught, counted as "1 failed" in
/// the status bar, and its reason discarded — which from the user's chair is indistinguishable from
/// a button that does nothing. Every path that can fail now has to say why.
/// </remarks>
[Collection(WpfCollection.Name)]
public sealed class RegistrationFailureTests {
    private readonly WpfAppFixture _wpf;

    public RegistrationFailureTests(WpfAppFixture wpf) => _wpf = wpf;

    [Fact]
    public void AFileThatCannotBeParsedSaysWhyRatherThanFailingQuietly() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var broken = Path.Combine(work, "broken.xml");
            File.WriteAllText(broken, "<objectModel><this is not: well formed");

            dialogs.Next = new List<FomRegistrationRequest> { new(false, broken, null, null) };
            RegistryHarness.Execute(vm.RegisterCommand);

            Assert.Empty(vm.Entries);

            // The report has to name the file and carry a reason, not just a count.
            var error = Assert.Single(dialogs.Errors);
            Assert.Contains("broken.xml", error, StringComparison.Ordinal);
            Assert.True(error.Length > "Couldn't Register This FOM: broken.xml".Length,
                $"the failure carried no reason: {error}");
        });
    }

    [Fact]
    public void AFileHeldOpenByAnotherProgramSaysSoInsteadOfSilentlyDoingNothing() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var sample = Path.Combine(work, TestData.Ieee2010);

            // Exclusive, which is what an editor or a sync client can hold a FOM with.
            using var _lock = new FileStream(sample, FileMode.Open, FileAccess.Read, FileShare.None);

            dialogs.Next = new List<FomRegistrationRequest> { new(false, sample, null, null) };
            RegistryHarness.Execute(vm.RegisterCommand);

            Assert.Empty(vm.Entries);
            var error = Assert.Single(dialogs.Errors);
            Assert.Contains(TestData.Ieee2010, error, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void AReParseThatFailsSaysSoAndLeavesTheEntryAlone() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var sample = Path.Combine(work, TestData.Ieee2010);

            dialogs.Next = new List<FomRegistrationRequest> { new(false, sample, null, null) };
            RegistryHarness.Execute(vm.RegisterCommand);

            var registered = Assert.Single(vm.Entries);
            var originalTypes = registered.DataTypeCount;
            Assert.True(originalTypes > 0, "the FOM registered with no datatypes, so the count below proves nothing");

            // Break the file underneath the registration, then ask for a re-parse.
            File.WriteAllText(sample, "<objectModel><ruined");
            vm.SelectedEntry = vm.Entries.First();
            RegistryHarness.Execute(vm.ReparseCommand);

            var error = Assert.Single(dialogs.Errors);
            Assert.Contains("Could Not Be Read Again", error, StringComparison.Ordinal);

            // The stored copy is still the good one — a failed re-parse must not empty the entry.
            var after = Assert.Single(vm.Entries);
            Assert.Equal(originalTypes, after.DataTypeCount);
        });
    }

    [Fact]
    public void ReParsingAPairWhoseCompanionHasGoneIsRefusedRatherThanStrippingItsDatatypes() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var fed = Path.Combine(work, TestData.Hla13Fed);
            var omt = Path.Combine(work, TestData.Hla13Omt);

            dialogs.Next = new List<FomRegistrationRequest> { new(true, fed, omt, null) };
            RegistryHarness.Execute(vm.RegisterCommand);

            var pair = Assert.Single(vm.Entries);
            Assert.True(pair.IsPair, "the 1.3 pair did not record its companion");
            Assert.True(pair.DataTypeCount > 0, "the OMT contributed no datatypes");

            // The OMT is where every datatype came from. Losing it must not silently produce a
            // typeless entry, which is what re-parsing the FED alone would do.
            File.Delete(omt);
            vm.SelectedEntry = vm.Entries.First();
            RegistryHarness.Execute(vm.ReparseCommand);

            var error = Assert.Single(dialogs.Errors);
            Assert.Contains(TestData.Hla13Omt, error, StringComparison.Ordinal);

            var after = Assert.Single(vm.Entries);
            Assert.Equal(pair.DataTypeCount, after.DataTypeCount);
        });
    }

    [Fact]
    public void ReParsingKeepsTheDateTheFomWasFirstRegistered() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, repository) => {
            var sample = Path.Combine(work, TestData.Ieee2010);

            RegisterFile(vm, dialogs, sample);
            var first = Assert.Single(vm.Entries).RegisteredUtc;

            Thread.Sleep(1100);
            vm.SelectedEntry = vm.Entries.First();
            RegistryHarness.Execute(vm.ReparseCommand);

            var after = Assert.Single(vm.Entries);

            // Registered is when this FOM entered the registry, not when it was last read. Resetting
            // it also reorders the list, which is what made a re-parse look like it had done nothing
            // — the row moved.
            Assert.Equal(first, after.RegisteredUtc);
            Assert.True(after.LastParsedUtc > first, "the last-parsed time did not move");
            Assert.Single(repository.ListEntries());
        });
    }

    [Fact]
    public void UnregisteringThenRegisteringTheSameFileWorks() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, repository) => {
            var sample = Path.Combine(work, TestData.Ieee2010);

            RegisterFile(vm, dialogs, sample);
            Assert.Single(vm.Entries);

            dialogs.ConfirmAnswer = true;
            vm.SelectedEntry = vm.Entries.First();
            vm.UnregisterCommand.Execute(null);
            RegistryHarness.Drain();

            Assert.Empty(vm.Entries);
            Assert.Empty(repository.ListEntries());

            RegisterFile(vm, dialogs, sample);

            Assert.Single(vm.Entries);
            Assert.Single(repository.ListEntries());
            Assert.Empty(dialogs.Errors);
        });
    }

    /// <summary>
    /// A file another program holds open is offered for a retry, and closing it there before saying
    /// yes registers it.
    /// </summary>
    [Fact]
    public void AFileHeldOpenCanBeRetriedOnceTheOtherProgramLetsGo() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var path = ModuleFiles.Write(work, "held.xml", "Held", "Thing");
            using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

            dialogs.OnConfirm = _ => {
                held.Dispose();
                return true;
            };
            RegisterFile(vm, dialogs, path);

            var question = Assert.Single(dialogs.Errors);
            Assert.StartsWith("The File Is in Use: held.xml is open in another program.", question, StringComparison.Ordinal);
            Assert.Equal("Try Again", Assert.Single(dialogs.Actions));
            Assert.Single(vm.Entries);
        }, withTestData: false);
    }

    /// <summary>Declining the retry is an answer: the file is not reported a second time.</summary>
    [Fact]
    public void DecliningTheRetryEndsThere() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var path = ModuleFiles.Write(work, "held.xml", "Held", "Thing");
            using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

            dialogs.ConfirmAnswer = false;
            RegisterFile(vm, dialogs, path);

            Assert.Empty(vm.Entries);
            Assert.Contains("held.xml", Assert.Single(dialogs.Errors), StringComparison.Ordinal);
        }, withTestData: false);
    }

    /// <summary>
    /// A re-parse of a file another program holds open is offered for a retry too, and keeps the
    /// stored copy until the file can be read.
    /// </summary>
    [Fact]
    public void AReParseOfAFileHeldOpenCanBeRetried() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var path = ModuleFiles.Write(work, "held.xml", "Held", "Thing");
            RegisterFile(vm, dialogs, path);
            Assert.Single(vm.Entries);

            using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            dialogs.OnConfirm = _ => {
                held.Dispose();
                return true;
            };

            vm.SelectedEntry = vm.Entries.First();
            RegistryHarness.Execute(vm.ReparseCommand);

            Assert.Single(dialogs.Errors);
            Assert.Equal("Held was read again", vm.StatusMessage);
        }, withTestData: false);
    }

    // ---- a way on after a refusal ------------------------------------------------------------

    /// <summary>
    /// A FOM with a module missing opens the Register window again with what was chosen, so adding the
    /// module is all that is left to do.
    /// </summary>
    [Fact]
    public void AnIncompleteFomGoesBackToTheChosenFiles() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var partial = new FomRegistrationRequest(false,
                ModuleFiles.Write(work, "fleet.xml", "Fleet", "Vehicle", ("Marking", "FleetMarking")), null, "Fleet", ShortName: "FL");
            var whole = ModuleFiles.Write(work, "whole.xml", "Whole", "Vehicle", ("Marking", "HLAoctet"));

            dialogs.Next = new List<FomRegistrationRequest> { partial };
            dialogs.NextTime = new List<FomRegistrationRequest> { new(false, whole, null, null) };
            dialogs.ConfirmAnswer = true;
            RegistryHarness.Execute(vm.RegisterCommand);

            Assert.Equal("Add Files", Assert.Single(dialogs.Actions));
            Assert.Equal(partial, Assert.Single(dialogs.Reopened));
            Assert.Equal("Whole", Assert.Single(vm.Entries).DisplayName);
        }, withTestData: false);
    }

    /// <summary>
    /// Modules that leave a type undefined are refused before the save prompt, so a good joined file
    /// is never replaced by one that cannot be registered.
    /// </summary>
    [Fact]
    public void ModulesThatAreNotCompleteAreNeverSaved() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var modules = new[] {
                ModuleFiles.Write(work, "fleet.xml", "Fleet", "Vehicle", ("Marking", "FleetMarking")),
                ModuleFiles.Write(work, "harbour.xml", "Harbour", "Crane"),
            };
            dialogs.Next = new List<FomRegistrationRequest> { new(false, modules[0], null, "Joined", ModulePaths: modules) };
            dialogs.SavePath = Path.Combine(work, "joined.xml");
            RegistryHarness.Execute(vm.RegisterCommand);

            Assert.StartsWith("This FOM Is Not Complete", Assert.Single(dialogs.Errors), StringComparison.Ordinal);
            Assert.Empty(dialogs.SaveSuggestions);
            Assert.False(File.Exists(dialogs.SavePath));
        }, withTestData: false);
    }

    // ---- what is selected afterwards ---------------------------------------------------------

    [Fact]
    public void ReadingAgainStaysOnTheSameFom() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            RegisterFile(vm, dialogs, ModuleFiles.Write(work, "older.xml", "Older", "Vehicle"));
            RegisterFile(vm, dialogs, ModuleFiles.Write(work, "newer.xml", "Newer", "Vehicle"));
            vm.SelectedEntry = vm.Entries.Single(e => e.DisplayName == "Older");

            RegistryHarness.Execute(vm.ReparseCommand);
            Assert.Equal("Older", vm.SelectedEntry?.DisplayName);

            // And on the other one, whichever of the two is now listed first.
            vm.SelectedEntry = vm.Entries.Single(e => e.DisplayName == "Newer");
            RegistryHarness.Execute(vm.ReparseCommand);
            Assert.Equal("Newer", vm.SelectedEntry?.DisplayName);
        }, withTestData: false);
    }

    [Fact]
    public void ANewFomIsShownEvenWhenTheSearchWouldHideIt() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            RegisterFile(vm, dialogs, ModuleFiles.Write(work, "older.xml", "Older", "Vehicle"));
            vm.SearchText = "older";
            RegisterFile(vm, dialogs, ModuleFiles.Write(work, "newer.xml", "Newer", "Vehicle"));

            Assert.Equal(("", "Newer"), (vm.SearchText, vm.SelectedEntry?.DisplayName));

            // Unregistering what a search found leaves nothing of it to select.
            vm.SearchText = "newer";
            dialogs.ConfirmAnswer = true;
            vm.UnregisterCommand.Execute(null);
            Assert.Null(vm.SelectedEntry);
            Assert.True(vm.HasNoMatches);
        }, withTestData: false);
    }

    /// <summary>A drive connected again needs no finding: the button notices and says nothing is missing.</summary>
    [Fact]
    public void AFileThatIsBackIsNoticed() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var path = ModuleFiles.Write(work, "fleet.xml", "Fleet", "Vehicle");
            RegisterFile(vm, dialogs, path);

            File.Move(path, path + ".away");
            vm.Load();
            Assert.True(vm.CanFindFile);

            File.Move(path + ".away", path);
            vm.FindFileCommand.Execute(null);
            Assert.False(vm.CanFindFile);
        }, withTestData: false);
    }

    [Fact]
    public void DecliningTheWayOnRegistersNothing() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            RegisterFile(vm, dialogs, ModuleFiles.Write(work, "fleet.xml", "Fleet", "Vehicle", ("Marking", "FleetMarking")));

            Assert.Empty(dialogs.Reopened);
            Assert.Empty(vm.Entries);
        }, withTestData: false);
    }

    // ---- a file that has moved ---------------------------------------------------------------

    /// <summary>Showing where the FED is now is enough for the pair, when the two were moved together.</summary>
    [Fact]
    public void FindingOneFileOfAPairFindsTheOtherBesideIt() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var (fed, omt) = (Path.Combine(work, TestData.Hla13Fed), Path.Combine(work, TestData.Hla13Omt));
            dialogs.Next = new List<FomRegistrationRequest> { new(true, fed, omt, null) };
            RegistryHarness.Execute(vm.RegisterCommand);
            var id = Assert.Single(vm.Entries).Id;

            var moved = Directory.CreateDirectory(Path.Combine(work, "moved")).FullName;
            File.Move(fed, Path.Combine(moved, TestData.Hla13Fed));
            File.Move(omt, Path.Combine(moved, TestData.Hla13Omt));
            vm.Load();
            Assert.True(vm.CanFindFile);
            Assert.Equal($"{TestData.Hla13Fed} was not found.", vm.FileNotice);

            dialogs.OpenPath = Path.Combine(moved, TestData.Hla13Fed);
            vm.FindFileCommand.Execute(null);

            var entry = Assert.Single(vm.Entries);
            Assert.Equal((id, moved, moved), (entry.Id, Path.GetDirectoryName(entry.FilePath), Path.GetDirectoryName(entry.CompanionPath)));
            Assert.Equal((false, false), (entry.IsMissing, entry.IsStale));
            Assert.False(vm.CanFindFile);
            Assert.Null(vm.FileNotice);
        });
    }

    /// <summary>Read again asks for a file that is gone, and carries on once it is found.</summary>
    [Fact]
    public void ReadingAgainAsksForAFileThatIsGone() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var path = ModuleFiles.Write(work, "fleet.xml", "Fleet", "Vehicle");
            RegisterFile(vm, dialogs, path);

            var moved = Path.Combine(work, "renamed.xml");
            File.Move(path, moved);
            dialogs.ConfirmAnswer = true;
            dialogs.OpenPath = moved;
            RegistryHarness.Execute(vm.ReparseCommand);

            Assert.Equal("Find the File", Assert.Single(dialogs.Actions));
            Assert.Equal(moved, Assert.Single(vm.Entries).FilePath);
            Assert.Equal("Fleet was read again", vm.StatusMessage);
        }, withTestData: false);
    }

    /// <summary>Two entries cannot share a file, so the other one is named instead of being replaced.</summary>
    [Fact]
    public void AFileThatIsAlreadyRegisteredCannotStandInForAnother() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var lost = ModuleFiles.Write(work, "lost.xml", "Lost", "Vehicle");
            var kept = ModuleFiles.Write(work, "kept.xml", "Kept", "Vehicle");
            RegisterFile(vm, dialogs, lost);
            RegisterFile(vm, dialogs, kept);

            File.Delete(lost);
            vm.Load();
            vm.SelectedEntry = vm.Entries.Single(e => e.DisplayName == "Lost");
            dialogs.OpenPath = kept;
            vm.FindFileCommand.Execute(null);

            Assert.Equal("That File Is Already Registered: It is registered as Kept. Choose another file.", Assert.Single(dialogs.Errors));
            Assert.Equal(2, vm.Entries.Count);
            Assert.True(vm.CanFindFile);
        }, withTestData: false);
    }

    [Fact]
    public void RenamingChangesBothNamesAndReadingAgainKeepsThem() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            RegisterFile(vm, dialogs, ModuleFiles.Write(work, "fleet.xml", "Fleet", "Vehicle"));

            dialogs.Names = new FomNames("Fleet 2026", "F26");
            vm.RenameCommand.Execute(null);
            RegistryHarness.Execute(vm.ReparseCommand);
            Assert.Equal(("Fleet 2026", "F26"), (vm.Entries[0].DisplayName, vm.Entries[0].ShortName));

            dialogs.Names = new FomNames("Fleet 2026", null);
            vm.RenameCommand.Execute(null);
            Assert.Null(vm.Entries[0].ShortName);

            dialogs.Names = null;
            vm.RenameCommand.Execute(null);
            Assert.Equal("Fleet 2026", vm.Entries[0].DisplayName);
        }, withTestData: false);
    }

    // ---- harness ---------------------------------------------------------------------------

    private static void RegisterFile(RegistryViewModel vm, RegistryHarness.ScriptedDialogs dialogs, string path) {
        dialogs.Next = new List<FomRegistrationRequest> { new(false, path, null, null) };
        RegistryHarness.Execute(vm.RegisterCommand);
    }

}
