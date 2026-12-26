namespace HLAFomReader.Core.Comparison;

/// <summary>Whether two datatypes put the same bits on the wire, as far as the two FOM files can tell.</summary>
/// <remarks>Ordered by how much a reader has to care, so the worst part of a record speaks for the whole.</remarks>
public enum LayoutMatch {
    Same = 0,

    /// <summary>A type, size or count is missing or unclear, so neither answer can be given.</summary>
    Unconfirmed = 1,

    Different = 2,
}
