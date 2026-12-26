using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Lxn.Hla.Fom;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.App.Tests;

/// <summary>Loads a sample a test changes, from memory.</summary>
/// <remarks>
/// A loaded document cannot be changed, so a test that needs a sample with one thing altered
/// edits the file's XML in memory and loads it through a stream.
/// </remarks>
internal static class InMemoryFoms {
    /// <summary>
    /// Loads the XML sample at <paramref name="samplePath"/> after <paramref name="edit"/> has
    /// changed it in memory; the file itself is left alone.
    /// </summary>
    public static FomDocument LoadEdited(string samplePath, Action<XDocument> edit) {
        var xml = XDocument.Load(samplePath, LoadOptions.PreserveWhitespace);
        edit(xml);

        using var stream = new MemoryStream();
        xml.Save(stream, SaveOptions.DisableFormatting);
        stream.Position = 0;
        return FomLoader.Load(stream, Path.GetFileName(samplePath)).Document;
    }

    /// <summary>The name an OMT element states, as a child element or as an attribute.</summary>
    public static string? NameOf(XElement element) =>
        Child(element, "name")?.Value.Trim() ?? element.Attribute("name")?.Value;

    /// <summary>The first child of <paramref name="element"/> called <paramref name="kind"/>, or null.</summary>
    public static XElement? Child(XElement element, string kind) =>
        element.Elements().FirstOrDefault(child => child.Name.LocalName == kind);
}
