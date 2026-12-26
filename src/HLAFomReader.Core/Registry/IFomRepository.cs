using System;
using System.Collections.Generic;
using HLAFomReader.Core.Comparison;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.Core.Registry;

/// <summary>Persistent store of parsed FOMs. Backed by SQLite.</summary>
public interface IFomRepository : IDisposable {
    /// <summary>Absolute path of the SQLite database file.</summary>
    string DatabasePath { get; }

    /// <summary>How the database file is encrypted, or null when it is not.</summary>
    EncryptionScheme? Encryption { get; }

    /// <summary>Every registered FOM, newest registration first.</summary>
    IReadOnlyList<FomRegistryEntry> ListEntries();

    FomRegistryEntry? GetEntry(long id);

    /// <summary>Finds an entry by absolute source path, ordinal-ignore-case.</summary>
    FomRegistryEntry? FindByPath(string filePath);

    /// <summary>
    /// Writes a parsed document and all of its OMT tables into the database.
    /// Replaces any existing entry with the same <paramref name="filePath"/>.
    /// </summary>
    /// <param name="companionPath">
    /// The second source file when the document was merged from a pair — an HLA 1.3 FED and its OMT.
    /// Recorded so the entry can be re-parsed from both later. Null for a single-file entry.
    /// </param>
    /// <param name="composedFrom">
    /// The modules this document was compiled from, in compile order, or null for a FOM registered
    /// from a single file. File names rather than paths: the compiled model is already stored here
    /// in full, so this is a record of where it came from and not a route back to it.
    /// </param>
    /// <param name="shortName">What the comparison screen calls this FOM; null or blank for its full name.</param>
    FomRegistryEntry Register(FomDocument document, string displayName, string filePath,
        string? companionPath = null, IReadOnlyList<string>? composedFrom = null, string? shortName = null);

    /// <summary>Rebuilds the full <see cref="FomDocument"/> from the stored rows.</summary>
    FomDocument LoadDocument(long id);

    /// <summary>Changes the names an entry goes by.</summary>
    /// <param name="shortName">What the comparison screen calls it; null or blank for its full name.</param>
    void Rename(long id, string displayName, string? shortName);

    /// <summary>
    /// Records where an entry's files are now. The stored copy is left alone, and so is what is known of
    /// the files' contents, so a different file in the new place shows up as a changed one.
    /// </summary>
    /// <param name="companionPath">Where the second file of a pair is, or null for a single-file entry.</param>
    /// <exception cref="InvalidOperationException">Another entry is registered from that file.</exception>
    void Relocate(long id, string filePath, string? companionPath);

    void Delete(long id);

    /// <summary>Recomputes IsStale / IsMissing for every entry against the files on disk.</summary>
    void RefreshFileState(IEnumerable<FomRegistryEntry> entries);

    /// <summary>
    /// What the user has said about layouts that the files of two FOMs leave open, whichever way round
    /// the two were compared at the time. Reading either file again keeps it; unregistering drops it.
    /// </summary>
    /// <param name="leftId">The FOM to give as the left one of each pair.</param>
    IReadOnlyList<LayoutConfirmation> ListConfirmations(long leftId, long rightId);

    /// <summary>Records an answer, in place of any earlier one for the same pair of layouts.</summary>
    void SaveConfirmation(long leftId, long rightId, LayoutConfirmation confirmation);

    /// <summary>Forgets the answer for a pair of layouts, if there is one.</summary>
    void RemoveConfirmation(long leftId, long rightId, LayoutPairKey pair);
}
