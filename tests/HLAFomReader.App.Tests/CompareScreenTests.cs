using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using HLAFomReader.App.ViewModels;
using HLAFomReader.Core.Comparison;
using HLAFomReader.Core.Registry;
using Lxn.Hla.Fom;
using Lxn.Hla.Fom.Model;
using Xunit;

namespace HLAFomReader.App.Tests;

/// <summary>
/// The Compare screen: which class is opened, what is listed, and what the panel says about it.
/// </summary>
[Collection(WpfCollection.Name)]
public sealed class CompareScreenTests {
    private const string Old = "Old";
    private const string New = "New";

    private readonly WpfAppFixture _wpf;

    public CompareScreenTests(WpfAppFixture wpf) => _wpf = wpf;

    // ---- choosing what to compare --------------------------------------------------------------

    [Fact]
    public void NothingIsReadUntilTheScreenIsShown() => Run((compare, _, _) => {
        Assert.False(compare.HasLoaded);

        Show(compare);

        Assert.True(compare.HasLoaded);
        Assert.NotNull(compare.Comparison);
    });

    [Fact]
    public void TheFirstClassWithSomethingToCheckIsOpened() => Run((compare, _, _) => {
        Show(compare);

        Assert.Equal("ObjectRoot.Craft", compare.SelectedClass!.Pair.QualifiedName);
        Assert.Equal("Craft", compare.OpenName);
        Assert.Equal("matched by name with", compare.MatchText);
        Assert.Equal("Craft", compare.CounterpartName);
    });

    [Fact]
    public void ChoosingTheOtherFomOnEitherSideSwapsThem() => Run((compare, _, _) => {
        Show(compare);
        var (left, right) = (compare.Left, compare.Right);

        compare.Left = right;
        Pump(compare.PendingWork);

        Assert.Same(right, compare.Left);
        Assert.Same(left, compare.Right);

        compare.SwapCommand.Execute(null);
        Pump(compare.PendingWork);

        Assert.Same(left, compare.Left);
        Assert.Contains(compare.Classes, c => c.Badge == "Only in B");
    });

    /// <summary>Reading a file again stores it under a new id, and the pair must survive that.</summary>
    [Fact]
    public void TheChosenPairSurvivesAFileBeingReadAgain() => Run((compare, repository, _) => {
        Show(compare);
        compare.SwapCommand.Execute(null);
        Pump(compare.PendingWork);
        var (left, right) = (compare.Left!, compare.Right!);

        repository.Register(repository.LoadDocument(left.Id), left.DisplayName, left.FilePath, shortName: left.ShortName);
        compare.RefreshSources(repository.ListEntries());
        Pump(compare.PendingWork);

        Assert.Equal(left.FilePath, compare.Left!.FilePath);
        Assert.NotEqual(left.Id, compare.Left.Id);
        Assert.Equal(right.Id, compare.Right!.Id);
        Assert.NotNull(compare.Comparison);
    });

    [Fact]
    public void OneFomIsNotEnough() => Run((compare, repository, _) => {
        repository.Delete(repository.ListEntries()[0].Id);
        compare.RefreshSources(repository.ListEntries());
        Show(compare);

        Assert.False(compare.HasEnoughSources);
        Assert.False(compare.HasLoaded);

        var asked = false;
        compare.RegisterRequested += (_, _) => asked = true;
        compare.RegisterCommand.Execute(null);
        Assert.True(asked);
    });

    /// <summary>The load that swapping started must not land after the swap was undone.</summary>
    [Fact]
    public void SwappingTwiceQuicklyKeepsTheComparisonTheRightWayRound() => Run((compare, _, _) => {
        Show(compare);

        compare.SwapCommand.Execute(null);
        var overtaken = compare.PendingWork;
        compare.SwapCommand.Execute(null);
        Pump(overtaken);

        Assert.Equal("Old FOM", compare.Left!.DisplayName);
        Assert.Equal(Old, compare.Comparison!.LeftName);
    });

    [Fact]
    public void UnregisteringOneOfTheTwoClearsTheComparison() => Run((compare, repository, _) => {
        Show(compare);
        compare.IsActive = false;

        repository.Delete(compare.Left!.Id);
        compare.RefreshSources(repository.ListEntries());
        Show(compare);

        Assert.False(compare.HasEnoughSources);
        Assert.False(compare.HasLoaded);
        Assert.Null(compare.Comparison);
        Assert.Empty(compare.Classes);
    });

    [Fact]
    public void AFomThatCannotBeReadIsExplainedAndTheNextPairStillWorks() => Run((compare, repository, _) => {
        var gone = compare.Left!;
        repository.Delete(gone.Id);
        Show(compare);

        Assert.StartsWith("These two FOMs could not be compared.", compare.Problem);
        Assert.False(compare.HasLoaded);

        repository.Register(OldFom(), gone.DisplayName, gone.FilePath, shortName: Old);
        compare.RefreshSources(repository.ListEntries());
        Pump(compare.PendingWork);

        Assert.Null(compare.Problem);
        Assert.True(compare.HasLoaded);
    });

    /// <summary>With no short name a FOM goes by its full one, and two FOMs never share a name.</summary>
    [Theory]
    [InlineData(null, null, "Old FOM", "New FOM")]
    [InlineData("RPR", "RPR", "Old FOM", "New FOM")]
    [InlineData("RPR1", null, "RPR1", "New FOM")]
    public void EachFomIsCalledByItsShortNameOrItsFullOne(string? left, string? right, string expectedLeft, string expectedRight) =>
        Run((compare, _, _) => {
            Show(compare);

            Assert.Equal(expectedLeft, compare.Comparison!.LeftName);
            Assert.Equal(expectedRight, compare.Comparison.RightName);
        }, left, right);

    /// <summary>
    /// "Explore" on a notice works from any screen. The menu then has to say Registry, where closing
    /// the explorer returns to, or Compare could not be chosen again.
    /// </summary>
    [Fact]
    public void ExploringFromCompareLeavesTheMenuWorking() => Run((_, repository, dialogs) => {
        using var shell = new MainViewModel(repository, dialogs);
        shell.Initialize();
        shell.Navigate(AppScreen.Compare);
        Pump(shell.Compare.PendingWork);

        shell.Registry.SelectedEntry = shell.Registry.Entries[0];
        shell.Registry.OpenDetailCommand.Execute(null);

        Assert.Equal(AppScreen.Registry, shell.SelectedNavigation.Screen);
        Assert.False(shell.Compare.IsActive);

        ((FomDetailViewModel)shell.CurrentView).CloseCommand.Execute(null);
        shell.Navigate(AppScreen.Compare);
        Assert.Same(shell.Compare, shell.CurrentView);
        Assert.True(shell.Compare.IsActive);
    });

    // ---- the list of classes -------------------------------------------------------------------

    [Fact]
    public void TheListSaysHowManyToCheckOrWhichFomAClassIsIn() => Run((compare, _, _) => {
        Show(compare);

        Assert.Equal("6", Item(compare, "Craft").Badge);
        Assert.Equal("None", Item(compare, "Depot").Badge);
        Assert.Equal("Only in A", Item(compare, "Barge").Badge);
        Assert.Equal("Only in B", Item(compare, "Drone").Badge);
    });

    [Fact]
    public void EachScopeShowsAsManyClassesAsItsLabelSays() => Run((compare, _, _) => {
        Show(compare);
        var open = compare.SelectedClass!.Pair;

        foreach (var scope in compare.Scopes.ToList()) {
            compare.SelectedScope = scope;

            Assert.EndsWith($"({compare.Classes.Count})", scope.Label);

            // Filtering the list does not close the class being read.
            Assert.Equal(open.QualifiedName, compare.OpenQualifiedName);
        }
    });

    [Fact]
    public void SortingPutsMostToCheckFirstAndUncomparedClassesLast() => Run((compare, _, _) => {
        Show(compare);
        compare.SortCommand.Execute(null);

        Assert.Equal("Craft", compare.Classes[0].Name);
        Assert.All(compare.Classes.TakeLast(2), c => Assert.False(c.Pair.IsMatched));
    });

    [Fact]
    public void ASearchWithNoMatchSaysSo() => Run((compare, _, _) => {
        Show(compare);

        compare.SearchText = "nothing like this";
        Assert.True(compare.HasNoMatches);

        compare.SearchText = "craft";
        Assert.False(compare.HasNoMatches);
        Assert.Equal("Craft", compare.SelectedClass!.Name);
    });

    [Fact]
    public void InteractionsAreComparedByTheirParameters() => Run((compare, _, _) => {
        Show(compare);
        compare.SelectedClass = Item(compare, "Depot");

        compare.IsInteractionsShown = true;
        Assert.Equal("Fire", compare.OpenName);
        Assert.Equal("Parameter", compare.Comparison!.MemberHeading);
        Assert.Equal(new[] { "All 1", "Difference 1" }, compare.Comparison.Filters.Select(f => $"{f.Label} {f.Count}"));

        // Going back returns to the class that was open.
        compare.IsObjectsShown = true;
        Assert.Equal("Depot", compare.OpenName);
    });

    // ---- the counterpart -----------------------------------------------------------------------

    [Fact]
    public void AClassWithNoNamesakeCanBeComparedWithAnother() => Run((compare, _, _) => {
        Show(compare);
        compare.SelectedClass = Item(compare, "Barge");

        Assert.Equal("compare with", compare.MatchText);
        Assert.Equal($"Choose from {New}", compare.CounterpartName);
        Assert.Equal($"{New} has no class with the same full name. This class has 1 attribute.", compare.Summary);
        Assert.Empty(compare.Comparison!.Filters);
        Assert.Equal("Not Compared Yet", compare.Comparison.Detail!.Status);

        compare.IsCounterpartOpen = true;
        compare.CounterpartSearch = "dro";
        compare.ChooseCounterpartCommand.Execute(Assert.Single(compare.Counterparts));

        Assert.False(compare.IsCounterpartOpen);
        Assert.Equal("compared with", compare.MatchText);
        Assert.Equal("ObjectRoot.Barge", compare.Comparison.Map.LeftClassName);
        Assert.Equal("ObjectRoot.Drone", compare.Comparison.Map.RightClassName);
        Assert.Equal("", compare.Summary);
        Assert.Equal(new[] { "All 1", "Same 1" }, compare.Comparison.Filters.Select(f => $"{f.Label} {f.Count}"));
    });

    /// <summary>A class only the second FOM has takes its counterpart from the first, and stays on its own side.</summary>
    [Fact]
    public void AClassOnlyInTheSecondFomChoosesFromTheFirst() => Run((compare, _, _) => {
        Show(compare);
        compare.SelectedClass = Item(compare, "Drone");

        Assert.Equal($"Choose from {Old}", compare.CounterpartName);

        compare.IsCounterpartOpen = true;
        compare.ChooseCounterpartCommand.Execute(compare.Counterparts.Single(c => c.Name == "Barge"));

        Assert.Equal("ObjectRoot.Barge", compare.Comparison!.Map.LeftClassName);
        Assert.Equal("ObjectRoot.Drone", compare.Comparison.Map.RightClassName);
    });

    // ---- one class -----------------------------------------------------------------------------

    [Fact]
    public void EveryAttributeIsListedFirstAndEachFilterNarrowsIt() => Run((compare, _, _) => {
        Show(compare);
        var craft = compare.Comparison!;

        Assert.Equal("", compare.Summary);
        Assert.Equal(CompareFilter.All, Assert.Single(craft.Filters, f => f.IsActive).Filter);
        Assert.Equal(8, craft.Members.Count);

        // A filter with nothing to list is left out, and each of the rest says how many it lists.
        Assert.Equal(new[] { "All 8", "Difference 2", "Could Not Confirm 1", "Only in A 1", "Only in B 2", "Same 2" },
            craft.Filters.Select(f => $"{f.Label} {f.Count}"));

        foreach (var filter in craft.Filters) {
            filter.IsActive = true;
            Assert.Equal(filter.Count, craft.ShownRows.Count);
            Assert.Single(craft.Filters, f => f.IsActive);
        }
    });

    /// <summary>The types are marked only where they need a conversion, not for every other difference.</summary>
    [Fact]
    public void EachRowSaysWhatDiffersAndALayoutIsMarked() => Run((compare, _, _) => {
        Show(compare);

        Assert.Equal(new[] {
            "Speed: Layout", "Marking: Layout", "Damage: Could Not Confirm", "Position: Only in A",
            "Spatial: Only in B", "Wake: Only in B", "Name: Same", "Fuel: Same",
        }, compare.Comparison!.Members.Select(m => $"{m.Name}: {m.Result}"));
        Assert.Equal(new[] { "Speed", "Marking" }, compare.Comparison.Members.Where(m => m.IsLayoutDifferent).Select(m => m.Name));
    });

    // ---- answering what the files leave open ---------------------------------------------------

    [Fact]
    public void AnAnswerReplacesCouldNotConfirmAndIsRemembered() => Run((compare, repository, dialogs) => {
        Show(compare);
        var craft = compare.Comparison!;
        var place = craft.Members.ToList().FindIndex(m => m.Name == "Damage");

        var asked = Select(compare, "Damage").Confirmation!;
        Assert.Equal(("Checked It Yourself?", false), (asked.Title, asked.IsAnswered));
        Assert.Equal("Your answer covers every attribute and parameter that uses DamageEnum in both FOMs.", asked.Covers);
        Assert.Null(Select(compare, "Speed").Confirmation);

        Select(compare, "Damage");
        craft.MarkSameCommand.Execute(null);

        // The same screen, the same row in the same place, and one less to check.
        Assert.Same(craft, compare.Comparison);
        Assert.Equal(("Damage", "Confirmed Same"), (craft.Selected!.Name, craft.Selected.Result));
        Assert.Equal(place, craft.Members.ToList().IndexOf(craft.Selected));
        Assert.DoesNotContain(craft.Filters, f => f.Filter == CompareFilter.Unconfirmed);
        Assert.Equal("5", Item(compare, "Craft").Badge);
        Assert.Equal("Craft", compare.SelectedClass!.Name);
        Assert.StartsWith("You marked this as the same on ", craft.Detail!.Confirmation!.Title, StringComparison.Ordinal);
        Assert.Contains("the one you gave", craft.Detail.Explanation, StringComparison.Ordinal);

        // Remembered by the registry, and the right way round after a swap.
        var again = new CompareViewModel(repository, dialogs);
        again.RefreshSources(repository.ListEntries());
        Show(again);
        Assert.Equal("Confirmed Same", again.Comparison!.Members.Single(m => m.Name == "Damage").Result);
        again.SwapCommand.Execute(null);
        Pump(again.PendingWork);
        Assert.Equal("Confirmed Same", again.Comparison!.Members.Single(m => m.Name == "Damage").Result);
    });

    [Fact]
    public void AnAnswerCanBeChangedAtAnyTime() => Run((compare, _, _) => {
        Show(compare);
        var craft = compare.Comparison!;

        Select(compare, "Damage");
        craft.MarkDifferentCommand.Execute(null);
        Assert.Equal(("Confirmed Different", true), (craft.Selected!.Result, craft.Selected.IsLayoutDifferent));
        Assert.Equal("6", Item(compare, "Craft").Badge);
        Assert.Contains(craft.Selected, Shown(craft, CompareFilter.Difference));

        Select(compare, "Damage");
        craft.UndoAnswerCommand.Execute(null);
        Shown(craft, CompareFilter.All);
        Assert.False(Select(compare, "Damage").Confirmation!.IsAnswered);
        Assert.Equal("Could Not Confirm", craft.Selected!.Result);

        craft.MarkSameCommand.Execute(null);
        Assert.Equal("Confirmed Same", craft.Selected!.Result);
    });

    /// <summary>Working through that filter, the last answer empties it, and the whole list comes back.</summary>
    [Fact]
    public void AnsweringTheLastOneGoesBackToTheWholeList() => Run((compare, _, _) => {
        Show(compare);
        var craft = compare.Comparison!;
        Assert.Equal("Damage", Assert.Single(Shown(craft, CompareFilter.Unconfirmed)).Name);

        craft.MarkSameCommand.Execute(null);

        Assert.Equal(CompareFilter.All, Assert.Single(craft.Filters, f => f.IsActive).Filter);
        Assert.Equal((8, "Damage"), (craft.Members.Count, craft.Selected!.Name));
    });

    /// <summary>A search that finds only the row just answered still has it to show, with Undo beside it.</summary>
    [Fact]
    public void AnAnswerNeverLeavesTheListEmpty() {
        var comparison = Open(("X", "KindA"), ("Y", "KindB"));
        Shown(comparison, CompareFilter.Unconfirmed);
        comparison.SearchText = "x";

        Answer(comparison, "KindA");

        Assert.Equal(("X", "Confirmed Same"), (comparison.Selected!.Name, comparison.Selected.Result));
        Assert.True(comparison.Detail!.Confirmation!.IsAnswered);
    }

    /// <summary>One answer can settle rows above the selected one too, and the next open row must not be skipped.</summary>
    [Fact]
    public void TheNextOpenRowIsSelectedWhenAnAnswerSettlesSeveral() {
        var comparison = Open(("X", "KindA"), ("Y", "KindB"), ("Z", "KindA"), ("W", "KindC"), ("V", "KindD"));
        Shown(comparison, CompareFilter.Unconfirmed);
        comparison.Selected = comparison.Members.Single(m => m.Name == "Z");

        Answer(comparison, "KindA");

        Assert.Equal(new[] { "Y", "W", "V" }, comparison.Members.Select(m => m.Name));
        Assert.Equal("W", comparison.Selected!.Name);
    }

    [Fact]
    public void ClassesWithoutAttributesSaySoUnlessTheirOwnDetailsDiffer() {
        var comparison = Open();
        Assert.Equal("Neither class has any attributes.", comparison.EmptyText);

        Shown(comparison, CompareFilter.Difference);
        Assert.True(comparison.HasClassDetails);
        Assert.Equal("", comparison.EmptyText);
    }

    private FomDocument? _oldCraft;
    private FomDocument? _newCraft;

    /// <summary>Two classes whose members have enumerations of a size only the second FOM states.</summary>
    private ComparedClassViewModel Open(params (string Name, string Type)[] members) {
        (_oldCraft, _newCraft) = (Craft("P", null), Craft("PS", "HLAinteger32BE"));
        return new ComparedClassViewModel(AttributeMapper.BuildForClasses(_oldCraft, _newCraft, "Craft", "Craft"),
            new CompareSide(Old, Old, new DataTypeResolver(_oldCraft)), new CompareSide(New, New, new DataTypeResolver(_newCraft)));

        FomDocument Craft(string sharing, string? representation) {
            var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);
            foreach (var type in members.Select(m => m.Type).Distinct()) builder.AddDataType(new EnumeratedDataType(type, representation));
            builder.AddObjectClass(new FomObjectClass("Craft", sharing: sharing,
                attributes: members.Select(m => new FomAttribute(m.Name, m.Type)).ToArray()));
            return builder.Build();
        }
    }

    private void Answer(ComparedClassViewModel comparison, string type) {
        var pair = comparison.Map.Rows.First(r => r.LeftDataType == type).OpenPair!;
        comparison.Update(AttributeMapper.BuildForClasses(_oldCraft!, _newCraft!, "Craft", "Craft",
            confirmations: new[] { new LayoutConfirmation(pair, true, DateTime.UtcNow) }));
    }

    /// <summary>The swapped view was already being read when the answer came, and must still have it.</summary>
    [Fact]
    public void AnAnswerGivenDuringASwapIsInTheSwappedView() => Run((compare, _, _) => {
        Show(compare);
        Select(compare, "Damage");

        compare.SwapCommand.Execute(null);
        compare.Comparison!.MarkSameCommand.Execute(null);
        Pump(compare.PendingWork);

        Assert.Equal("New FOM", compare.Left!.DisplayName);
        Assert.Equal("Confirmed Same", compare.Comparison!.Members.Single(m => m.Name == "Damage").Result);
    });

    [Fact]
    public void AnAnswerThatCannotBeSavedChangesNothing() => Run((compare, repository, dialogs) => {
        Show(compare);
        Select(compare, "Damage");
        repository.Delete(compare.Left!.Id);

        compare.Comparison!.MarkSameCommand.Execute(null);

        Assert.StartsWith("Your Answer Could Not Be Saved: Nothing has changed.", Assert.Single(dialogs.Errors), StringComparison.Ordinal);
        Assert.Equal("Could Not Confirm", compare.Comparison.Selected!.Result);
    });

    [Fact]
    public void WhatNeedsWorkIsListedFirstAndExplained() => Run((compare, _, _) => {
        Show(compare);

        Assert.Equal("Speed", compare.Comparison!.ShownRows[0].AttributeName);
        Assert.Equal("Layout", compare.Comparison.Detail!.Status);
        Assert.Equal(
            $"{Old} sends one 16-bit signed value. {New} sends one 32-bit floating point value.",
            compare.Comparison.Detail.Explanation);
    });

    [Theory]
    [InlineData("Damage", "Could Not Confirm", "Old does not state the size of DamageEnum.")]
    [InlineData("Position", "Only in A", "New has a field with this name inside Spatial.")]
    [InlineData("Spatial", "Only in B", "It holds a field that Old sends separately: Position.")]
    [InlineData("Wake", "Only in B", "The Old class has no attribute with this name.")]
    [InlineData("Marking", "Layout", "The fields have the same names, but the layout of Letters is different.")]
    public void ThePanelSaysWhatIsWrong(string attribute, string status, string explanation) => Run((compare, _, _) => {
        Show(compare);
        var detail = Select(compare, attribute);

        Assert.Equal(status, detail.Status);
        Assert.Equal(explanation, detail.Explanation);
    });

    [Fact]
    public void OnlyTheFieldsThatDifferAreHighlighted() => Run((compare, _, _) => {
        Show(compare);
        var sides = Select(compare, "Marking").Sides;

        Assert.All(sides, side => {
            Assert.Equal("Letters", Assert.Single(side.Fields, f => f.IsHighlighted).Name);
            Assert.Equal(2, side.Fields.Count);
        });
        Assert.Equal("11 × 8-bit", sides[0].Fields[1].Value);
        Assert.Equal("12 × 8-bit", sides[1].Fields[1].Value);
    });

    [Fact]
    public void ATypeOpensInThePanelAndBackReturnsToTheAttribute() => Run((compare, _, _) => {
        Show(compare);
        var craft = compare.Comparison!;
        var link = Select(compare, "Marking").Sides[1].TypeLink!;

        craft.OpenTypeCommand.Execute(link);
        Assert.Equal("MarkingRecord", craft.Detail!.Name);
        Assert.Equal("Type in New FOM", craft.Detail.Status);
        Assert.Equal("Marking", craft.Detail.BackTo);

        craft.OpenTypeCommand.Execute(craft.Detail.Sides[0].Fields.Single(f => f.Name == "Letters").Link);
        Assert.Equal("LetterArray", craft.Detail.Name);
        Assert.Equal("MarkingRecord", craft.Detail.BackTo);

        craft.BackCommand.Execute(null);
        craft.BackCommand.Execute(null);
        Assert.Equal("Marking", craft.Detail.Name);
        Assert.Null(craft.Detail.BackTo);
    });

    /// <summary>Ownership and delivery count as differences, in words, but never add to the number to check.</summary>
    [Fact]
    public void OtherDetailsAreDifferencesWithoutAConversion() => Run((compare, _, _) => {
        Show(compare);
        compare.SelectedClass = Item(compare, "Depot");
        var depot = compare.Comparison!;

        Assert.Equal("None", Item(compare, "Depot").Badge);

        // One attribute, and the sharing of the class itself.
        Assert.Equal(new[] { "All 2", "Difference 2", "Same 1" }, depot.Filters.Select(f => $"{f.Label} {f.Count}"));
        Assert.False(depot.HasClassDetails);

        var member = Assert.Single(Shown(depot, CompareFilter.Difference));
        Assert.Equal(("Load", "Delivery", false), (member.Name, member.Result, member.IsLayoutDifferent));
        Assert.True(depot.HasClassDetails);
        Assert.Equal(new DetailLine("Sharing", "Publish only", "Publish and subscribe"), Assert.Single(depot.ClassDetails));

        // The panel leads with them, because they are all there is to say.
        Assert.True(depot.Detail!.ShowsOtherDetailsFirst);
        Assert.Equal(new DetailLine("Delivery", "Reliable", "Best effort"), Assert.Single(depot.Detail.OtherDetails));

        // Searching away the only attribute still leaves the class's own details to read.
        depot.SearchText = "nothing like this";
        Assert.StartsWith("Nothing matches.", depot.EmptyText, StringComparison.Ordinal);
    });

    [Fact]
    public void SearchFindsATypeAndKeepsTheSelection() => Run((compare, _, _) => {
        Show(compare);
        var craft = compare.Comparison!;
        Select(compare, "Marking");

        craft.SearchText = "markingrecord";
        Assert.Equal("Marking", Assert.Single(craft.ShownRows).AttributeName);
        Assert.Equal("Marking", craft.Selected!.Name);

        craft.SearchText = "nothing like this";
        Assert.False(craft.HasDetail);
        Assert.StartsWith("Nothing matches.", craft.EmptyText);
        Assert.False(compare.ExportCommand.CanExecute(null));
    });

    // ---- explanations, one pair of types at a time -----------------------------------------------

    private static string Explain(FomDataType left, FomDataType right) {
        var map = AttributeMapper.BuildForClasses(Holding(left), Holding(right), "Craft", "Craft");
        var side = (string name, FomDataType type) => new CompareSide(name, name, new DataTypeResolver(Holding(type)));

        return new CompareDetailBuilder(side("A", left), side("B", right), map)
            .Describe(map.Rows.Single()).Explanation;

        static FomDocument Holding(FomDataType type) {
            // The type is copied, because one instance belongs to one document.
            FomDataType copy = type switch {
                FixedRecordDataType record => Record("Thing", record.Fields
                    .Select(f => Field(f.Name, f.DataType!, f.Cardinality.Text)).ToArray()),
                ArrayDataType array => new ArrayDataType("Thing", array.DataType, array.Cardinality.Text, array.Encoding),
                BasicDataType basic => new BasicDataType("Thing", basic.Size, basic.Interpretation, basic.Endian, null),
                _ => throw new ArgumentOutOfRangeException(nameof(type)),
            };

            var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);
            builder.AddDataType(copy);
            builder.AddDataType(new EnumeratedDataType("Unsized", representation: null));
            builder.AddObjectClass(new FomObjectClass("Craft", attributes: new[] { new FomAttribute("Value", "Thing") }));
            return builder.Build();
        }
    }

    /// <summary>A field with no stated size must not take the blame for the order being different.</summary>
    [Fact]
    public void AnUnclearFieldIsNotBlamedForAnotherDifference() => Assert.Equal(
        "The fields have the same names, but they are in a different order.",
        Explain(
            Record("R", Field("K", "Unsized"), Field("A", "HLAoctet"), Field("B", "HLAfloat64BE")),
            Record("R", Field("K", "HLAoctet"), Field("B", "HLAfloat64BE"), Field("A", "HLAoctet"))));

    [Fact]
    public void AFieldTooFarDownToBeListedIsNamed() => Assert.Contains(
        "the layout of F14 is different",
        Explain(Long("HLAoctet"), Long("HLAfloat32BE")), StringComparison.Ordinal);

    private static FixedRecordDataType Long(string last) =>
        Record("R", Enumerable.Range(1, 14).Select(i => Field($"F{i}", i == 14 ? last : "HLAoctet")).ToArray());

    [Theory]
    [InlineData("HLAinteger16BE", "3", null, "HLAinteger16LE", "3", null,
        "The size is the same, but the bytes are sent in the opposite order.")]
    [InlineData("HLAoctet", "11", null, "HLAoctet", "12", null,
        "A sends 11 items of 8 bits each. B sends 12 items of 8 bits each.")]
    [InlineData("HLAoctet", "Dynamic", "HLAvariableArray", "HLAoctet", "Dynamic", "Lengthless",
        "A uses the encoding HLAvariableArray and B uses Lengthless. Check what each one means.")]
    [InlineData("HLAoctet", "Dynamic", null, "Missing", "Dynamic", null, "B does not define Missing.")]
    [InlineData("HLAoctet", "Dynamic", null, "NA", "Dynamic", null,
        "The layout of one of these types is not clear in the FOM file. Check both types yourself.")]
    public void ArraysAreExplained(
        string leftItem, string leftCount, string? leftEncoding,
        string rightItem, string rightCount, string? rightEncoding, string expected) =>
        Assert.Equal(expected, Explain(
            new ArrayDataType("L", leftItem, leftCount, leftEncoding),
            new ArrayDataType("L", rightItem, rightCount, rightEncoding)));

    [Fact]
    public void ABasicTypeThatDoesNotSayWhatItHoldsReadsNaturally() => Assert.Equal(
        "A sends one 32-bit value. B sends one 16-bit value.",
        Explain(
            new BasicDataType("Flags", "32", "Bit field", null, null),
            new BasicDataType("Flags", "16", "Bit field", null, null)));

    // ---- export --------------------------------------------------------------------------------

    [Fact]
    public void ExportWritesTheRowsShownAndSaysSo() => Run((compare, _, dialogs) => {
        Show(compare);
        dialogs.SavePath = Path.Combine(Path.GetTempPath(), $"hlafomreader-compare-{Guid.NewGuid():N}.xlsx");
        var notices = new List<string>();
        compare.NoticeRequested += (_, notice) => notices.Add(notice.Text);

        try {
            compare.ExportCommand.Execute(null);

            Assert.Equal("Craft-to-Craft-attributes.xlsx", Assert.Single(dialogs.SaveSuggestions));
            Assert.True(new FileInfo(dialogs.SavePath).Length > 0);
            Assert.Equal($"{Path.GetFileName(dialogs.SavePath)} was saved", Assert.Single(notices));

            // Excel holding the file open is the usual reason a save fails.
            using (File.Open(dialogs.SavePath, FileMode.Open, FileAccess.Read, FileShare.None))
                compare.ExportCommand.Execute(null);

            Assert.Contains("open in Excel", Assert.Single(dialogs.Errors), StringComparison.Ordinal);
            Assert.Single(notices);
        } finally {
            File.Delete(dialogs.SavePath);
        }
    });

    // ---- the two FOMs --------------------------------------------------------------------------

    private void Run(
        Action<CompareViewModel, IFomRepository, RegistryHarness.ScriptedDialogs> body,
        string? leftShort = Old, string? rightShort = New) =>
        RegistryHarness.Run(_wpf, (_, dialogs, _, repository) => {
            repository.Register(NewFom(), "New FOM", @"C:\foms\new.xml", shortName: rightShort);
            repository.Register(OldFom(), "Old FOM", @"C:\foms\old.omt", shortName: leftShort);

            var compare = new CompareViewModel(repository, dialogs);
            compare.RefreshSources(repository.ListEntries().OrderByDescending(e => e.DisplayName));
            body(compare, repository, dialogs);
        }, withTestData: false);

    private static FomDocument OldFom() {
        var builder = new FomDocumentBuilder(FomStandard.Hla13);

        builder.AddDataType(new EnumeratedDataType("DamageEnum", representation: null));
        builder.AddDataType(Record("MarkingRecord", Field("Encoding", "octet"),
            Field("Letters", "octet", "11")));
        builder.AddDataType(Record("PositionRecord", Field("X", "double"), Field("Y", "double")));

        var objects = new FomObjectClass("ObjectRoot");
        builder.AddObjectClass(objects);
        builder.AddObjectClass(new FomObjectClass("Craft", attributes: new[] {
            new FomAttribute("Name", "short"), new FomAttribute("Fuel", "float"),
            new FomAttribute("Speed", "short"), new FomAttribute("Damage", "DamageEnum"),
            new FomAttribute("Marking", "MarkingRecord"), new FomAttribute("Position", "PositionRecord"),
        }), objects);
        builder.AddObjectClass(new FomObjectClass("Depot", sharing: "P", attributes: new[] {
            new FomAttribute("Load", "short", transportation: "reliable"),
            new FomAttribute("Room", "short", sharing: "UR"),
        }), objects);
        builder.AddObjectClass(new FomObjectClass("Barge", attributes: new[] { new FomAttribute("Tow", "short") }), objects);

        var interactions = new FomInteractionClass("InteractionRoot");
        builder.AddInteractionClass(interactions);
        builder.AddInteractionClass(new FomInteractionClass("Fire", parameters: new[] { new FomParameter("Range", "short") }), interactions);

        return builder.Build();
    }

    private static FomDocument NewFom() {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);

        builder.AddDataType(new EnumeratedDataType("DamageEnum", representation: "HLAinteger32BE"));
        builder.AddDataType(new ArrayDataType("LetterArray", "HLAoctet", "12", encoding: null));
        builder.AddDataType(Record("MarkingRecord", Field("Encoding", "HLAoctet"),
            Field("Letters", "LetterArray")));
        builder.AddDataType(Record("PositionRecord", Field("X", "HLAfloat64BE"), Field("Y", "HLAfloat64BE")));
        builder.AddDataType(Record("SpatialRecord", Field("Position", "PositionRecord"),
            Field("Heading", "HLAfloat32BE")));

        var objects = new FomObjectClass("ObjectRoot");
        builder.AddObjectClass(objects);
        builder.AddObjectClass(new FomObjectClass("Craft", attributes: new[] {
            new FomAttribute("Name", "HLAinteger16BE"), new FomAttribute("Fuel", "HLAfloat32BE"),
            new FomAttribute("Speed", "HLAfloat32BE"), new FomAttribute("Damage", "DamageEnum"),
            new FomAttribute("Marking", "MarkingRecord"), new FomAttribute("Spatial", "SpatialRecord"),
            new FomAttribute("Wake", "HLAoctet"),
        }), objects);
        builder.AddObjectClass(new FomObjectClass("Depot", sharing: "PublishSubscribe", attributes: new[] {
            new FomAttribute("Load", "HLAinteger16BE", transportation: "HLAbestEffort"),
            new FomAttribute("Room", "HLAinteger16BE", sharing: "PublishSubscribe"),
        }), objects);
        builder.AddObjectClass(new FomObjectClass("Drone", attributes: new[] { new FomAttribute("Tow", "HLAinteger16BE") }), objects);

        var interactions = new FomInteractionClass("InteractionRoot");
        builder.AddInteractionClass(interactions);
        builder.AddInteractionClass(new FomInteractionClass("Fire", parameters: new[] { new FomParameter("Range", "HLAinteger32BE") }), interactions);

        return builder.Build();
    }

    private static FixedRecordDataType Record(string name, params RecordField[] fields) =>
        new(name, encoding: null, include: null, fields: fields);

    private static RecordField Field(string name, string dataType, string? count = null) =>
        new(name, dataType, count, units: null, resolution: null, accuracy: null, accuracyCondition: null);

    // ---- helpers -------------------------------------------------------------------------------

    private static void Show(CompareViewModel compare) {
        compare.IsActive = true;
        Pump(compare.PendingWork);
    }

    private static ComparedClassItem Item(CompareViewModel compare, string name) =>
        compare.Classes.Single(c => c.Name == name);

    private static IReadOnlyList<ComparedMember> Shown(ComparedClassViewModel comparison, CompareFilter filter) {
        comparison.Filters.Single(f => f.Filter == filter).IsActive = true;
        return comparison.Members;
    }

    private static CompareDetail Select(CompareViewModel compare, string attribute) {
        var comparison = compare.Comparison!;
        comparison.Selected = comparison.Members.Single(m => m.Name == attribute);
        return comparison.Detail!;
    }

    private static void Pump(Task task) {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(5);
        }

        Assert.True(task.IsCompleted, "The comparison did not finish within 30 seconds.");
        task.GetAwaiter().GetResult();
    }
}
