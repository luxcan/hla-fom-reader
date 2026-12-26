using System.IO;
using System.Linq;
using HLAFomReader.Core.Serialization;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.App.Tests;

/// <summary>Writes small IEEE 1516-2010 modules for tests that must not depend on the samples.</summary>
internal static class ModuleFiles {
    /// <summary>
    /// A module holding one class and its attributes, hung off the object root, written to
    /// <paramref name="folder"/>.
    /// </summary>
    /// <remarks>
    /// A datatype named here is defined nowhere in the module, so only HLA-prefixed names the MIM
    /// accounts for leave it complete on its own terms; any other name makes a module that
    /// registration refuses.
    /// </remarks>
    /// <returns>The path of the written file.</returns>
    public static string Write(
        string folder, string fileName, string modelName,
        string className, params (string Attribute, string DataType)[] attributes) {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010) {
            Identification = new ModelIdentificationBuilder { Name = modelName }.Build(),
        };

        var root = new FomObjectClass("HLAobjectRoot", sharing: "Neither");
        var target = new FomObjectClass(className, sharing: "PublishSubscribe", attributes: attributes.Select(
            attribute => new FomAttribute(
                attribute.Attribute,
                dataType: attribute.DataType,
                updateType: "Conditional",
                ownership: "NoTransfer",
                sharing: "PublishSubscribe",
                transportation: "HLAreliable",
                order: "TimeStamp")));

        builder.AddObjectClass(root);
        builder.AddObjectClass(target, root);
        var document = builder.Build();

        var path = Path.Combine(folder, fileName);
        Ieee1516XmlWriter.Write(document, path);
        return path;
    }
}
