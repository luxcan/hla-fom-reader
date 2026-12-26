using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Lxn.Hla.Fom;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// Loads FOM text a test writes, or a sample a test changes, from memory.
/// </summary>
/// <remarks>
/// A loaded document cannot be changed, so a test that needs a FOM written inline, or a sample
/// with one thing altered, builds the file's text and loads it through a stream.
/// </remarks>
internal static class InMemoryFoms {
    /// <summary>Loads <paramref name="content"/> as a file with <paramref name="extension"/>.</summary>
    /// <param name="content">The whole file, as UTF-8.</param>
    /// <param name="extension">The extension, with its dot, which tells the loader the file kind.</param>
    public static FomDocument Load(string content, string extension) {
        using var stream = new MemoryStream(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(content));
        return FomLoader.Load(stream, "inline" + extension).Document;
    }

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

    /// <summary>
    /// The first element called <paramref name="kind"/> under <paramref name="container"/> whose
    /// name is <paramref name="name"/>, for example the <c>objectClass</c> named <c>Customer</c>.
    /// </summary>
    /// <remarks>Matched on local names, so it works whichever IEEE 1516 namespace the file uses.</remarks>
    public static XElement Named(XContainer container, string kind, string name) =>
        container.Descendants().First(element => element.Name.LocalName == kind && NameOf(element) == name);

    /// <summary>The name an OMT element states, as a child element or as an attribute.</summary>
    public static string? NameOf(XElement element) =>
        Child(element, "name")?.Value.Trim() ?? element.Attribute("name")?.Value;

    /// <summary>Gives <paramref name="element"/> a new name, where it states its name.</summary>
    public static void SetName(XElement element, string name) {
        if (Child(element, "name") is { } child) child.Value = name;
        else element.SetAttributeValue("name", name);
    }

    /// <summary>The first child of <paramref name="element"/> called <paramref name="kind"/>, or null.</summary>
    public static XElement? Child(XElement element, string kind) =>
        element.Elements().FirstOrDefault(child => child.Name.LocalName == kind);
}
