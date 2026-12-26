using System;
using System.Collections.Generic;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.Core;

/// <summary>The one line of text the reader shows and stores for a model's references.</summary>
public static class ModelReferenceText {
    /// <summary>
    /// Joins <paramref name="references"/> into the flat text earlier versions stored, each one as
    /// "type: identification" and separated by "; ".
    /// </summary>
    /// <param name="references">The identification's structured references.</param>
    /// <returns>Null when there are none, so an absent list and an empty one read the same.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="references"/> is null.</exception>
    public static string? JoinReferences(IReadOnlyList<ModelReference> references) {
        ArgumentNullException.ThrowIfNull(references);

        return references.Count == 0 ? null : string.Join("; ", references);
    }
}
