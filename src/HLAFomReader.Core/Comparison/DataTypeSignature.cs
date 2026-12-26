using System;
using System.Collections.Generic;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.Core.Comparison;

/// <summary>The structural family a datatype resolves to.</summary>
public enum DataTypeShape {
    /// <summary>Could not be resolved — the name is not in any datatype table and is not a known primitive.</summary>
    Unknown = 0,

    /// <summary>A scalar: integer, unsigned, float, octet, char, boolean.</summary>
    Scalar,

    /// <summary>An enumeration over a scalar representation.</summary>
    Enumerated,

    /// <summary>A repeated element, fixed or variable length.</summary>
    Array,

    /// <summary>An ordered set of named fields.</summary>
    Record,

    /// <summary>A discriminated union.</summary>
    Variant,
}

/// <summary>
/// What a datatype actually is once its name is resolved through the FOM's datatype tables.
/// </summary>
/// <remarks>
/// This exists because comparing datatype <em>names</em> across FOM versions is misleading. A
/// FOM moving from HLA 1.3 to IEEE 1516 can rename almost every type: <c>short</c> becomes
/// <c>HLAinteger16BE</c>, <c>long</c> becomes <c>HLAinteger32BE</c>, <c>double</c> becomes
/// <c>DraughtMetres</c>. Those are the same bits on the wire and need no conversion, yet a
/// name-only comparison reports all of them as changes — hundreds of them on a large FOM pair,
/// drowning the handful that genuinely re-encode, such as a fixed record becoming a
/// variable-length array.
/// <para>
/// Resolving to a canonical structural form separates "renamed" from "re-encoded", which is the
/// difference between no work and real work.
/// </para>
/// </remarks>
public sealed class DataTypeSignature : IEquatable<DataTypeSignature> {
    public required DataTypeShape Shape { get; init; }

    /// <summary>
    /// A stable, human-readable canonical form, e.g. <c>uint:32</c>, <c>float:32</c>,
    /// <c>record(float:32,float:32,float:32)</c>, <c>array(uint:8,31)</c>. Two datatypes with the
    /// same canonical form encode identically.
    /// </summary>
    public required string Canonical { get; init; }

    /// <summary>Width in bits for a scalar, or the resolved representation of an enumeration.</summary>
    public int? Bits { get; init; }

    /// <summary>How many elements an array holds, as the FOM states it. Null for anything else.</summary>
    public FomCardinality? Count { get; init; }

    /// <summary>
    /// The named encoding rule of an array, record or variant record, e.g. <c>HLAvariableArray</c>.
    /// Null means unstated, as it always is in HLA 1.3.
    /// </summary>
    public string? Encoding { get; init; }

    /// <summary>
    /// The field names of a record, or the enumerators that choose each alternative of a variant record.
    /// Empty for anything else, or when one of them is missing.
    /// </summary>
    public IReadOnlyList<string> Labels { get; init; } = Array.Empty<string>();

    /// <summary>Byte order when the FOM states one. Null means unstated, which matches anything.</summary>
    public string? Endian { get; init; }

    /// <summary>The name as written in the FOM, before resolution.</summary>
    public required string SourceName { get; init; }

    /// <summary>Element, field or alternative signatures, for the composite shapes.</summary>
    public IReadOnlyList<DataTypeSignature> Parts { get; init; } = Array.Empty<DataTypeSignature>();

    public bool IsResolved => Shape != DataTypeShape.Unknown;

    public bool Equals(DataTypeSignature? other) =>
        other is not null
        && Shape == other.Shape
        && string.Equals(Canonical, other.Canonical, StringComparison.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as DataTypeSignature);

    public override int GetHashCode() => HashCode.Combine((int)Shape, Canonical);

    public override string ToString() => Canonical;

    /// <summary>A signature for a name that could not be resolved to anything.</summary>
    public static DataTypeSignature Unresolved(string? name) => new() {
        Shape = DataTypeShape.Unknown,
        Canonical = string.IsNullOrWhiteSpace(name) ? "?" : $"?({name.Trim()})",
        SourceName = name?.Trim() ?? "",
    };
}
