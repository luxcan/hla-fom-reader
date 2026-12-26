using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HLAFomReader.App.ViewModels;
using HLAFomReader.App.Views;
using HLAFomReader.Core.Registry;
using Lxn.Hla.Fom.Model;
using Xunit;

namespace HLAFomReader.App.Tests;

/// <summary>The Explore screen: what each list holds, what a page says, and following a type and back.</summary>
[Collection(WpfCollection.Name)]
public sealed class ExplorerTests {
    private readonly WpfAppFixture _wpf;

    public ExplorerTests(WpfAppFixture wpf) => _wpf = wpf;

    // ---- the lists -----------------------------------------------------------------------------

    [Fact]
    public void EachListSaysHowManyItHolds() => Run((explorer, _) =>
        Assert.Equal(new[] { "Object Classes 5", "Interactions 2", "Data Types 7", "Other 4" },
            explorer.Kinds.Select(k => $"{k.Label} {k.Count}")));

    [Fact]
    public void ClassesAreATreeWithSiblingsByName() => Run((explorer, _) => {
        Assert.Equal(new[] { "ObjectRoot", "Craft", "Barge", "Tug", "Craft-2" }, explorer.Items.Select(i => i.Name));
        Assert.Equal(new[] { 0, 1, 2, 2, 1 }, explorer.Items.Select(i => i.Depth));
        Assert.True(explorer.Items[2].Indent > explorer.Items[1].Indent);

        // The number counts inherited attributes too.
        Assert.Equal(new[] { "1", "3", "3", "5", "1" }, explorer.Items.Select(i => i.Badge));
    });

    [Fact]
    public void ItOpensOnTheFirstClassBelowTheRoot() => Run((explorer, _) => {
        Assert.Equal("Craft", explorer.Page!.Title);
        Assert.Equal("Craft", explorer.SelectedItem!.Name);
    });

    /// <summary>One search covers all four lists, and finds a class by what it declares.</summary>
    [Fact]
    public void ASearchCountsItsMatchesInEveryList() => Run((explorer, _) => {
        explorer.SearchText = "marking";

        Assert.Equal(new[] { 1, 0, 3, 0 }, explorer.Kinds.Select(k => k.Count));
        Assert.Equal(0, Assert.Single(explorer.Items).Indent);

        explorer.SearchText = "tug";
        Assert.Equal("Tug", Assert.Single(explorer.Items).Name);

        // What was open stays open, though the list no longer shows it.
        Assert.Equal("Craft", explorer.Page!.Title);
        Assert.Null(explorer.SelectedItem);

        explorer.SearchText = "nothing like this";
        Assert.True(explorer.HasNoMatches);
        Assert.Equal("Nothing matches. Clear the search.", explorer.EmptyListText);
    });

    [Fact]
    public void SwitchingListsReturnsToWhatWasOpen() => Run((explorer, _) => {
        Open(explorer, ExplorerKind.ObjectClasses, "Tug");
        Kind(explorer, ExplorerKind.Interactions);
        Assert.Equal("Fire", explorer.Page!.Title);

        Kind(explorer, ExplorerKind.ObjectClasses);
        Assert.Equal("Tug", explorer.Page.Title);
        Assert.Single(explorer.Kinds, k => k.IsActive);
    });

    /// <summary>The number on a button promises a match, so that is what choosing it opens.</summary>
    [Fact]
    public void SwitchingListsDuringASearchOpensAMatch() => Run((explorer, _) => {
        explorer.SearchText = "Fancy";
        Kind(explorer, ExplorerKind.DataTypes);

        Assert.Equal("Choice", explorer.Page!.Title);
        Assert.Equal("Choice", explorer.SelectedItem!.Name);
    });

    /// <summary>Clearing the selection, as Ctrl+click does, must not empty the panel of a class.</summary>
    [Fact]
    public void AClassPageAlwaysDescribesARow() => Run((explorer, _) => {
        explorer.Page!.Selected = null;
        Assert.True(explorer.Page.HasDetail);
    });

    // ---- a class -------------------------------------------------------------------------------

    [Fact]
    public void AClassListsItsOwnAttributesBeforeTheInheritedOnes() => Run((explorer, _) => {
        var tug = Open(explorer, ExplorerKind.ObjectClasses, "Tug");

        Assert.Equal("5 attributes, 2 declared here and 3 inherited.", tug.Summary);
        Assert.Equal(new[] { "Declared Here (2)", "From Craft (2)", "From ObjectRoot (1)" },
            tug.Rows.Select(r => r.Group.Title).Distinct());
        Assert.Equal("Sharing: Publish only.", tug.Settings);
        Assert.Equal("Pulls other craft", tug.About);
    });

    [Theory]
    [InlineData("ObjectRoot", "1 attribute, declared here.")]
    [InlineData("Craft-2", "1 attribute, inherited.")]
    [InlineData("Barge", "3 attributes, all inherited.")]
    public void TheSummarySaysWhereTheAttributesComeFrom(string name, string expected) => Run((explorer, _) =>
        Assert.Equal(expected, Open(explorer, ExplorerKind.ObjectClasses, name).Summary));

    [Fact]
    public void AnAttributeIsDescribedInPlainWords() => Run((explorer, _) => {
        var tug = Open(explorer, ExplorerKind.ObjectClasses, "Tug");
        tug.Selected = tug.Rows.Single(r => r.Name == "Pull");
        var pull = tug.Detail!;

        Assert.Equal("Force on the line", pull.Text);
        Assert.Equal(("Force", "Force", "Simple type, 32-bit floating point"), (pull.Type, pull.TypeLink, pull.TypeAbout));
        Assert.Equal(new[] {
            "Units: kN", "Declared In: Tug", "Sent: Once, then on request", "Ownership: Can be handed over",
            "Sharing: Publish and subscribe", "Delivery: Reliable", "Order: By timestamp", "How Many: 3",
            "Accuracy: 1", "Full Name: ObjectRoot.Craft.Tug.Pull",
        }, Facts(pull));
    });

    [Fact]
    public void AnInteractionSaysHowItIsSent() => Run((explorer, _) => {
        var fire = Open(explorer, ExplorerKind.Interactions, "Fire");

        Assert.Equal("Sharing: Publish and subscribe. Delivery: Best effort.", fire.Settings);
        Assert.Equal("1 parameter, declared here.", fire.Summary);
        Assert.Equal("Parameter", fire.NameHeading);
    });

    /// <summary>Only the types this FOM defines can be opened, and the panel says what the others are.</summary>
    [Theory]
    [InlineData("Pull", "Force", "Simple type, 32-bit floating point")]
    [InlineData("Horn", null, "HLA 1.3 basic type, 16-bit signed")]
    [InlineData("Load", null, "Not defined in this FOM")]
    public void ATypeSaysWhereItComesFrom(string attribute, string? link, string about) => Run((explorer, _) => {
        var page = Open(explorer, ExplorerKind.ObjectClasses, attribute == "Load" ? "Craft" : "Tug");
        var row = page.Rows.Single(r => r.Name == attribute);

        Assert.Equal(link, row.Link);
        Assert.Equal(link, row.Detail.TypeLink);
        Assert.Equal(about, row.Detail.TypeAbout);
    });

    // ---- a type --------------------------------------------------------------------------------

    [Fact]
    public void ARecordListsItsFieldsWithTheirSizes() => Run((explorer, _) => {
        var marking = Open(explorer, ExplorerKind.DataTypes, "Marking");

        Assert.Equal("Record with 2 fields.", marking.Summary);
        Assert.Equal(new[] { "Kind: MarkingKind, Size not stated", "Letters: octet, 11 × 8-bit" },
            marking.Rows.Select(r => $"{r.Name}: {r.Value}, {r.Text}"));

        // The panel describes the type until a field is chosen, and can go back to it.
        Assert.Equal("About This Type", marking.Detail!.Name);
        Assert.Contains("Used By: Craft.Marking, Choice", Facts(marking.Detail));

        marking.Selected = marking.Rows[1];
        Assert.Equal("Painted on the hull", marking.Detail.Text);
        Assert.Contains("Units: letters", Facts(marking.Detail));
        Assert.True(marking.CanShowAbout);

        marking.ShowAboutCommand.Execute(null);
        Assert.Equal("About This Type", marking.Detail.Name);
        Assert.False(marking.CanShowAbout);
    });

    [Fact]
    public void AnEnumerationListsItsValues() => Run((explorer, _) => {
        var kind = Open(explorer, ExplorerKind.DataTypes, "MarkingKind");

        Assert.Equal("Enumeration with 2 values.", kind.Summary);
        Assert.Equal(new[] { "Plain = 0", "Fancy = 1" }, kind.Rows.Select(r => $"{r.Name} = {r.Value}"));
        Assert.Contains("Used By: Marking, Choice", Facts(kind.Detail!));
    });

    [Fact]
    public void AVariantRecordSaysWhatChoosesEachPart() => Run((explorer, _) => {
        var choice = Open(explorer, ExplorerKind.DataTypes, "Choice");

        Assert.Equal("Variant record with 1 choice.", choice.Summary);
        Assert.Contains("Sent When: Fancy", Facts(choice.Rows[0].Detail));
        Assert.Equal(("MarkingKind", "Decides which choice is sent"), (choice.Detail!.TypeLink, choice.Detail.TypeAbout));
    });

    [Fact]
    public void ASingleValueHasNoRowsButStillHasFacts() => Run((explorer, _) => {
        var level = Open(explorer, ExplorerKind.DataTypes, "Level");

        Assert.Empty(level.Rows);
        Assert.Equal("This type holds a single value.", level.EmptyText);
        Assert.Equal(new[] { "Size: 8-bit unsigned", "Range: 0 to 255", "Holds: Unsigned integer", "Used By: Nothing in this FOM" },
            Facts(level.Detail!));
    });

    [Fact]
    public void AnArrayPointsToItsItems() => Run((explorer, _) => {
        var list = Open(explorer, ExplorerKind.DataTypes, "Forces");

        Assert.Equal("Array of Force.", list.Summary);
        Assert.StartsWith("An array has no fields of its own.", list.EmptyText);
        Assert.Equal("Force", list.Detail!.TypeLink);
        Assert.Contains("Array Length: Any", Facts(list.Detail));
    });

    // ---- FOMs that rely on the standard, and malformed ones --------------------------------------

    /// <summary>One IEEE 1516 class whose attributes are given, and the types it may use.</summary>
    private void With(FomDataType[] types, FomAttribute[] attributes, Action<FomDetailViewModel> body) =>
        RegistryHarness.Run(_wpf, (_, dialogs, _, repository) => {
            var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);
            foreach (var type in types) builder.AddDataType(type);
            var root = new FomObjectClass("HLAobjectRoot");
            builder.AddObjectClass(root);
            builder.AddObjectClass(new FomObjectClass("Craft", attributes: attributes), root);

            var entry = repository.Register(builder.Build(), "Harbour", @"C:\foms\harbour.xml");
            body(new FomDetailViewModel(repository, dialogs, entry));
        }, withTestData: false);

    private static FixedRecordDataType Record(string name, params (string Name, string Type)[] fields) =>
        new(name, encoding: null, include: null,
            fields: fields.Select(f => new RecordField(f.Name, f.Type, null, null, null, null, null)));

    /// <summary>A FOM uses the standard's types without declaring them, so they are not missing.</summary>
    [Theory]
    [InlineData("HLAboolean", "Defined by the HLA standard, 32-bit signed", "Big endian")]
    [InlineData("HLAfloat64LE", "Defined by the HLA standard, 64-bit floating point", "Little endian")]
    [InlineData("HLAoctet", "Defined by the HLA standard, 8-bit unsigned", null)]
    [InlineData("Lost", "Not defined in this FOM", null)]
    public void AStandardTypeIsRecognised(string type, string about, string? byteOrder) =>
        With(Array.Empty<FomDataType>(), new[] { new FomAttribute("Value", type) }, explorer => {
            var value = explorer.Page!.Detail!;

            Assert.Equal(about, value.TypeAbout);
            Assert.Null(value.TypeLink);
            Assert.Equal(byteOrder, value.Facts.SingleOrDefault(f => f.Label == "Byte Order")?.Value);
        });

    [Fact]
    public void ATypeDeclaredTwiceShowsEachDeclarationAsItIs() =>
        With(new FomDataType[] { new SimpleDataType("Twin", "HLAfloat32BE", "m", null, null), new EnumeratedDataType("Twin", "HLAoctet") },
            Array.Empty<FomAttribute>(), explorer => {
                Kind(explorer, ExplorerKind.DataTypes);
                var facts = explorer.Items.ToDictionary(i => i.Badge, i => Facts(i.Open().Detail!).ToList());

                Assert.Contains("Size: 32-bit floating point", facts["Simple"]);
                Assert.Contains("Size: 8-bit unsigned", facts["Enum"]);
                Assert.DoesNotContain("Units: m", facts["Enum"]);
            });

    [Fact]
    public void ARecordThatHoldsItselfOpensAndIsNotItsOwnUser() =>
        With(new FomDataType[] { Record("Node", ("Next", "Node")) }, Array.Empty<FomAttribute>(), explorer => {
            var node = Open(explorer, ExplorerKind.DataTypes, "Node");
            Assert.Contains("Used By: Nothing in this FOM", Facts(node.Detail!));

            // Following it leads to the page already open, so the panel turns to the type.
            node.Selected = node.Rows[0];
            explorer.OpenTypeCommand.Execute("Node");
            Assert.Equal("About This Type", explorer.Page!.Detail!.Name);
            Assert.Null(explorer.BackTo);
        });

    [Theory]
    [InlineData("[2..5]", "2 to 5 8-bit values")]
    [InlineData("1+", "1 or more 8-bit values")]
    [InlineData("[0..2147483647]", "Any number of 8-bit values")]
    [InlineData("4", "4 × 8-bit")]
    [InlineData(null, "An unstated number of 8-bit values")]
    public void AnArraysSizeAgreesWithItsLength(string? count, string size) =>
        With(new FomDataType[] { new ArrayDataType("List", "HLAoctet", count, null) }, Array.Empty<FomAttribute>(), explorer =>
            Assert.Contains($"Size: {size}", Facts(Open(explorer, ExplorerKind.DataTypes, "List").Detail!)));

    [Fact]
    public void ASizeThatIsNoNumberIsShownAsWritten() =>
        With(new FomDataType[] { new BasicDataType("Blob", "variable", "Anything", null, null) }, Array.Empty<FomAttribute>(), explorer =>
            Assert.Contains("Size: variable", Facts(Open(explorer, ExplorerKind.DataTypes, "Blob").Detail!)));

    /// <summary>Two classes on the way up can share a name; their attributes must stay apart.</summary>
    [Fact]
    public void AncestorsWithOneNameKeepTheirOwnHeadings() => RegistryHarness.Run(_wpf, (_, dialogs, _, repository) => {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);
        FomObjectClass? parent = null;
        foreach (var (name, attribute) in new[] { ("A", "One"), ("B", "Two"), ("A", "Three"), ("C", "Four") }) {
            var next = new FomObjectClass(name, attributes: new[] { new FomAttribute(attribute, "HLAoctet") });
            builder.AddObjectClass(next, parent);
            parent = next;
        }

        var entry = repository.Register(builder.Build(), "Harbour", @"C:\foms\harbour.xml");
        var page = Open(new FomDetailViewModel(repository, dialogs, entry), ExplorerKind.ObjectClasses, "C");

        Assert.Equal(new[] { "Declared Here (1): Four", "From A.B.A (1): Three", "From B (1): Two", "From A (1): One" },
            page.RowsView.Groups!.Cast<System.Windows.Data.CollectionViewGroup>()
                .Select(g => $"{((ExplorerGroup)g.Name).Title}: {((ExplorerRow)g.Items.Single()).Name}"));
    }, withTestData: false);

    // ---- following types -----------------------------------------------------------------------

    [Fact]
    public void BackRetracesEveryTypeOpened() => Run((explorer, _) => {
        explorer.SearchText = "craft";
        var craft = Open(explorer, ExplorerKind.ObjectClasses, "Craft");
        craft.Selected = craft.Rows.Single(r => r.Name == "Marking");

        explorer.OpenTypeCommand.Execute("Marking");
        Assert.Equal(("Marking", "Craft"), (explorer.Page!.Title, explorer.BackTo));
        Assert.Equal("Marking", explorer.SelectedItem!.Name);
        Assert.Equal("", explorer.SearchText);
        Assert.True(explorer.Kinds.Single(k => k.Kind == ExplorerKind.DataTypes).IsActive);

        explorer.OpenTypeCommand.Execute("MarkingKind");
        Assert.Equal("Marking", explorer.BackTo);

        explorer.BackCommand.Execute(null);
        explorer.BackCommand.Execute(null);

        // Exactly as it was left: the same class, row, list and search.
        Assert.Same(craft, explorer.Page);
        Assert.Equal("Marking", explorer.Page!.Selected!.Name);
        Assert.Equal("craft", explorer.SearchText);
        Assert.Null(explorer.BackTo);
    });

    [Fact]
    public void ChoosingSomethingElseForgetsTheWayBack() => Run((explorer, _) => {
        explorer.OpenTypeCommand.Execute("Marking");
        explorer.SelectedItem = explorer.Items.Single(i => i.Name == "Force");
        Assert.Null(explorer.BackTo);

        explorer.OpenTypeCommand.Execute("no such type");
        Assert.Equal("Force", explorer.Page!.Title);
    });

    /// <summary>
    /// The screen refills its list of rows when a page opens, and the list then clears its selection.
    /// That must not reach the page, or it would open on nothing.
    /// </summary>
    [Fact]
    public void TheSelectionSurvivesThePageBeingShown() => Run((explorer, _) => {
        var view = new FomDetailView { DataContext = explorer };
        Show();

        var craft = Open(explorer, ExplorerKind.ObjectClasses, "Craft");
        Show();
        Assert.Same(craft.Rows[0], craft.Selected);

        craft.Selected = craft.Rows[1];
        explorer.OpenTypeCommand.Execute("Marking");
        Show();
        Assert.Null(explorer.Page!.Selected);

        explorer.BackCommand.Execute(null);
        Show();
        Assert.Same(craft.Rows[1], explorer.Page.Selected);

        void Show() {
            view.Measure(new System.Windows.Size(1200, 800));
            view.Arrange(new System.Windows.Rect(0, 0, 1200, 800));
            view.UpdateLayout();
            RegistryHarness.Drain();
        }
    });

    // ---- the smaller tables ----------------------------------------------------------------------

    [Fact]
    public void TheSmallerTablesAreUnderOther() => Run((explorer, _) => {
        Kind(explorer, ExplorerKind.Other);
        Assert.Equal(new[] { "Routing Spaces", "Tags", "Notes", "Time" }, explorer.Items.Select(i => i.Name));

        var tags = Open(explorer, ExplorerKind.Other, "Tags");
        Assert.Equal("1 in this FOM.", tags.Summary);
        Assert.Equal("Force", tags.Rows[0].Link);

        var spaces = Open(explorer, ExplorerKind.Other, "Routing Spaces");
        Assert.Equal(("Dimensions", "X, Y"), (spaces.ValueHeading, spaces.Rows[0].Value));

        Assert.Equal("Check the winch", Open(explorer, ExplorerKind.Other, "Notes").Rows[0].Text);
        Assert.Equal("Time Stamp", Open(explorer, ExplorerKind.Other, "Time").Rows.Single().Name);
    });

    // ---- failures ------------------------------------------------------------------------------

    [Fact]
    public void AFomThatCannotBeReadSaysSoAndCanBeClosed() => Run((explorer, repository) => {
        repository.Delete(explorer.Entry.Id);
        var dialogs = new RegistryHarness.ScriptedDialogs();
        var gone = new FomDetailViewModel(repository, dialogs, explorer.Entry);

        Assert.StartsWith("The FOM Could Not Be Opened", Assert.Single(dialogs.Errors));
        Assert.Null(gone.Page);
        Assert.False(gone.HasNoMatches);
        Assert.False(gone.ExportHierarchyCommand.CanExecute(null));

        var closed = false;
        gone.CloseRequested += (_, _) => closed = true;
        gone.CloseCommand.Execute(null);
        Assert.True(closed);
    });

    // ---- the FOM -------------------------------------------------------------------------------

    private void Run(Action<FomDetailViewModel, IFomRepository> body) =>
        RegistryHarness.Run(_wpf, (_, dialogs, _, repository) => {
            var entry = repository.Register(Sample(), "Harbour", @"C:\foms\harbour.omt");
            body(new FomDetailViewModel(repository, dialogs, entry), repository);
        }, withTestData: false);

    private static FomDocument Sample() {
        var builder = new FomDocumentBuilder(FomStandard.Hla13);

        builder.AddDataType(new BasicDataType("Level", "8", "Unsigned integer", "Big", null));
        builder.AddDataType(new SimpleDataType("Force", "float", "kN", null, null));
        builder.AddDataType(new EnumeratedDataType("MarkingKind", null, enumerators: new[] {
            new EnumeratorValue("Plain", "0"), new EnumeratorValue("Fancy", "1"),
        }));
        builder.AddDataType(new ArrayDataType("Forces", "Force", "Dynamic", null));
        builder.AddDataType(new FixedRecordDataType("Marking", encoding: null, include: null, fields: new[] {
            new RecordField("Kind", "MarkingKind", null, null, null, null, null),
            new RecordField("Letters", "octet", "11", "letters", null, null, null, semantics: "Painted on the hull"),
        }));
        builder.AddDataType(new VariantRecordDataType("Choice", "Which", "MarkingKind", encoding: null,
            alternatives: new[] { new VariantAlternative("Extra", "Fancy", "Marking") }));
        builder.AddDataType(new SimpleDataType("Spare", "octet", null, null, null));

        var root = new FomObjectClass("ObjectRoot", attributes: new[] { new FomAttribute("privilegeToDelete") });
        var craft = new FomObjectClass("Craft", attributes: new[] {
            new FomAttribute("Marking", "Marking"), new FomAttribute("Load", "Lost"),
        });
        builder.AddObjectClass(root);
        builder.AddObjectClass(new FomObjectClass("Craft-2"), root);
        builder.AddObjectClass(craft, root);
        builder.AddObjectClass(new FomObjectClass("Tug", sharing: "P", semantics: "Pulls other\n  craft", attributes: new[] {
            new FomAttribute("Pull", "Force", updateType: "Static", updateCondition: "NA", ownership: "TA", sharing: "UR",
                transportation: "reliable", order: "timestamp", cardinality: "3", accuracy: "1", semantics: "Force on the line"),
            new FomAttribute("Horn", "short"),
        }), craft);
        builder.AddObjectClass(new FomObjectClass("Barge"), craft);

        var interactions = new FomInteractionClass("InteractionRoot");
        builder.AddInteractionClass(interactions);
        builder.AddInteractionClass(new FomInteractionClass("Fire", sharing: "IR", transportation: "best_effort", order: "NA",
            parameters: new[] { new FomParameter("Range", "Force") }), interactions);

        builder.AddRoutingSpace(new FomRoutingSpace("Sea", dimensions: new[] { "X", "Y" }));
        builder.AddTag(new FomTag("Update", "Force"));
        builder.AddNote(new FomNote("1", text: "Check the winch"));
        builder.Time = new FomTime("Force", null, null, null);

        return builder.Build();
    }

    // ---- helpers -------------------------------------------------------------------------------

    private static void Kind(FomDetailViewModel explorer, ExplorerKind kind) =>
        explorer.Kinds.Single(k => k.Kind == kind).IsActive = true;

    private static ExplorerPage Open(FomDetailViewModel explorer, ExplorerKind kind, string name) {
        Kind(explorer, kind);
        explorer.SelectedItem = explorer.Items.Single(i => i.Name == name);
        return explorer.Page!;
    }

    private static IEnumerable<string> Facts(ExplorerDetail detail) => detail.Facts.Select(f => $"{f.Label}: {f.Value}");
}
