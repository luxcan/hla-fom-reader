using System.Linq;
using HLAFomReader.Core.Comparison;
using Lxn.Hla.Fom.Model;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// How deep the Classes tab reaches into a real class hierarchy.
/// </summary>
/// <remarks>
/// A real FOM can nest five deep before it names a concrete class — <c>ObjectRoot.Asset.FloatingAsset.Vessel.Tug</c>
/// — so a comparison that stops short of the leaves reports on containers and hides everything the
/// reader came to see. These pin the shape of the tree the view is built from, in Core, where the
/// hierarchy is actually assembled.
/// </remarks>
public sealed class ClassTreeDepthTests {
    /// <summary>Builds a five-level harbour spine down to the tug classes, with an optional edit at the leaf.</summary>
    /// <param name="tugDataType">The datatype of the leaf's one attribute.</param>
    /// <param name="vesselSharing">The sharing of the class above the leaf.</param>
    /// <param name="withBarge">Adds a second leaf class beside the tug.</param>
    private static FomDocument Fleet(
        string tugDataType, string vesselSharing = "PublishSubscribe", bool withBarge = false) {
        var root = new FomObjectClass("ObjectRoot");
        var asset = new FomObjectClass("Asset");
        var floating = new FomObjectClass("FloatingAsset");
        var vessel = new FomObjectClass("Vessel", sharing: vesselSharing);
        var tug = new FomObjectClass("Tug",
            attributes: new[] { new FomAttribute("TowHookEngaged", dataType: tugDataType) });

        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);
        builder.AddObjectClass(root);
        builder.AddObjectClass(asset, root);
        builder.AddObjectClass(floating, asset);
        builder.AddObjectClass(vessel, floating);
        builder.AddObjectClass(tug, vessel);

        if (withBarge)
            builder.AddObjectClass(new FomObjectClass("Barge"), vessel);

        return builder.Build();
    }

    private static DiffNode Compare(FomDocument left, FomDocument right, ComparisonDepth? depth = null) =>
        new FomComparer().Compare(left, right,
            depth is null ? new ComparisonOptions() : new ComparisonOptions { Depth = depth.Value }).Root;

    private static DiffNode? Find(DiffNode root, string name) =>
        root.DescendantsAndSelf().FirstOrDefault(n => n.Name == name);

    [Fact]
    public void AClassFiveLevelsDownIsStillReached() {
        var root = Compare(Fleet("uint:8"), Fleet("uint:8"));

        var tug = Find(root, "Tug");

        Assert.NotNull(tug);
        Assert.Equal(DiffCategory.ObjectClass, tug!.Category);
    }

    [Fact]
    public void AChangeAtTheLeafIsReportedOnTheLeafAndNotOnlyOnItsContainers() {
        // Retype the attribute on Tug alone. Every class above it becomes Modified because
        // something beneath it moved, but the change itself has to land on Tug.
        var root = Compare(Fleet("uint:8"), Fleet("float:32"));

        var tug = Find(root, "Tug");
        Assert.NotNull(tug);
        Assert.Equal(DiffKind.Modified, tug!.Kind);

        // Only the attribute owns the edit; Tug is on the path to it.
        var attribute = Find(root, "TowHookEngaged");
        Assert.NotNull(attribute);
        Assert.True(attribute!.HasOwnChange);

        // The containers are marked so the path stays visible, but none of them owns a change.
        foreach (var name in new[] { "Vessel", "FloatingAsset", "Asset", "ObjectRoot" }) {
            var container = Find(root, name);
            Assert.NotNull(container);
            Assert.Equal(DiffKind.Modified, container!.Kind);
            Assert.False(container.HasOwnChange, $"{name} should not own the change");
        }
    }

    [Fact]
    public void AClassLevelEditIsOwnedByTheClassItWasMadeOn() {
        // Sharing is a property of Vessel itself, so at a depth that compares it, Vessel owns
        // this change — as opposed to a container merely sitting above something that moved.
        var root = Compare(Fleet("uint:8"), Fleet("uint:8", vesselSharing: "Publish"), ComparisonDepth.Full);

        var vessel = Find(root, "Vessel");
        Assert.NotNull(vessel);
        Assert.True(vessel!.HasOwnChange);

        var tug = Find(root, "Tug");
        Assert.NotNull(tug);
        Assert.Equal(DiffKind.Unchanged, tug!.Kind);
    }

    [Fact]
    public void AtTheDefaultDepthNoClassLevelPropertyCountsAsADifference() {
        // Worth pinning because it decides what the Classes tab can possibly report. The default
        // depth compares which elements exist and how they are typed; sharing, semantics and notes
        // are shown in the detail pane but deliberately do not count. So on a pair that differs only
        // in class-level prose, no class owns a change — the honest answer, and the reason the tab's
        // Modified chip can read zero while the tree still shows the path to an attribute edit.
        var root = Compare(Fleet("uint:8"), Fleet("uint:8", vesselSharing: "Publish"));

        var vessel = Find(root, "Vessel");
        Assert.NotNull(vessel);
        Assert.False(vessel!.HasOwnChange);

        // Raise the depth and the same edit is owned, counted and reported.
        var deep = Compare(Fleet("uint:8"), Fleet("uint:8", vesselSharing: "Publish"), ComparisonDepth.Full);
        Assert.True(Find(deep, "Vessel")!.HasOwnChange);
    }

    [Fact]
    public void AClassAddedOnOneSideIsOwnedWhateverTheDepth() {
        // Added and removed classes are structural, so they report at every depth — which is what
        // keeps the Classes tab useful at the default one.
        var left = Fleet("uint:8");
        var right = Fleet("uint:8", withBarge: true);

        var root = Compare(left, right);

        var added = Find(root, "Barge");
        Assert.NotNull(added);
        Assert.Equal(DiffKind.Added, added!.Kind);
    }

    [Fact]
    public void AnUnchangedHierarchyIsKeptInTheModelSoAFilterCanRevealIt() {
        // KeepUnchanged defaults on, so nothing is pruned away. An unchanged class is hidden by the
        // view's filter, not deleted by the comparer — which is what makes the "Unchanged" chip able
        // to bring it back.
        var root = Compare(Fleet("uint:8"), Fleet("uint:8"));

        Assert.NotNull(Find(root, "Tug"));
        Assert.Equal(DiffKind.Unchanged, Find(root, "Tug")!.Kind);
    }
}
