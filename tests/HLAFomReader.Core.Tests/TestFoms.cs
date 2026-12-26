using Lxn.Hla.Fom.Model;

namespace HLAFomReader.Core.Tests;

/// <summary>Small documents built in code, for tests about shapes rather than about a sample's content.</summary>
internal static class TestFoms {
    /// <summary>A document with nothing in it.</summary>
    public static FomDocument Empty() => new FomDocumentBuilder(FomStandard.Unknown).Build();

    /// <summary>
    /// A document holding <paramref name="classes"/>, each under its parent or as a root when the
    /// parent is null, in the order given.
    /// </summary>
    public static FomDocument ObjectTree(params (FomObjectClass Class, FomObjectClass? Parent)[] classes) {
        var builder = new FomDocumentBuilder(FomStandard.Unknown);

        foreach (var (objectClass, parent) in classes)
            builder.AddObjectClass(objectClass, parent);

        return builder.Build();
    }

    /// <summary>The interaction equivalent of <see cref="ObjectTree"/>.</summary>
    public static FomDocument InteractionTree(params (FomInteractionClass Class, FomInteractionClass? Parent)[] classes) {
        var builder = new FomDocumentBuilder(FomStandard.Unknown);

        foreach (var (interactionClass, parent) in classes)
            builder.AddInteractionClass(interactionClass, parent);

        return builder.Build();
    }

    /// <summary>An IEEE 1516-2010 document whose only content is <paramref name="dataTypes"/>.</summary>
    public static FomDocument WithDataTypes(params FomDataType[] dataTypes) {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);

        foreach (var dataType in dataTypes)
            builder.AddDataType(dataType);

        return builder.Build();
    }

    /// <summary>A record field that states only its type, as most fields do.</summary>
    public static RecordField Field(string name, string dataType) =>
        new(name, dataType, cardinality: null, units: null, resolution: null, accuracy: null, accuracyCondition: null);
}
