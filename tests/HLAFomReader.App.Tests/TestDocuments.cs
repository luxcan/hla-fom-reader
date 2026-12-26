using Lxn.Hla.Fom.Model;

namespace HLAFomReader.App.Tests;

/// <summary>Small made-up FOMs built in code, for tests that must not depend on sample files.</summary>
internal static class TestDocuments {
    /// <summary>
    /// HLAobjectRoot (1) &gt; Vessel (2) &gt; ContainerShip (3); HLAobjectRoot &gt; Crane (2);
    /// HLAinteractionRoot (1) &gt; BerthRequest (2).
    /// </summary>
    public static FomDocument Harbour() {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);
        var root = new FomObjectClass("HLAobjectRoot");
        var vessel = new FomObjectClass("Vessel", sharing: "PublishSubscribe");
        builder.AddObjectClass(root);
        builder.AddObjectClass(vessel, root);
        builder.AddObjectClass(new FomObjectClass("ContainerShip", sharing: "PublishSubscribe"), vessel);
        builder.AddObjectClass(new FomObjectClass("Crane", sharing: "PublishSubscribe"), root);

        var interactionRoot = new FomInteractionClass("HLAinteractionRoot");
        builder.AddInteractionClass(interactionRoot);
        builder.AddInteractionClass(new FomInteractionClass("BerthRequest"), interactionRoot);

        return builder.Build();
    }
}
