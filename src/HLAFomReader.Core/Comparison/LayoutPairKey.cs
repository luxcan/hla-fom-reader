using System;
using System.Security.Cryptography;
using System.Text;

namespace HLAFomReader.Core.Comparison;

/// <summary>
/// Two layouts the files do not say enough to compare, one from each FOM. An answer given for a pair
/// holds wherever the same two types meet, and no longer once either of them is defined differently.
/// Names are compared ignoring case, as a FOM's own references to its types are.
/// </summary>
/// <param name="Member">
/// Which attribute or parameter it is, when a side gives no type and there is nothing else to know the
/// pair by; otherwise empty.
/// </param>
/// <param name="LeftType">The type in FOM A, or empty when it gives none.</param>
/// <param name="RightType">The type in FOM B, or empty when it gives none.</param>
/// <param name="LeftLayout">A digest of everything known about A's layout.</param>
/// <param name="RightLayout">The same for B.</param>
public sealed record LayoutPairKey(string Member, string LeftType, string RightType, string LeftLayout, string RightLayout) {
    /// <summary>The same pair with the two FOMs the other way round.</summary>
    public LayoutPairKey Swapped => new(Member, RightType, LeftType, RightLayout, LeftLayout);

    public bool Equals(LayoutPairKey? other) =>
        other is not null
        && string.Equals(Member, other.Member, StringComparison.OrdinalIgnoreCase)
        && string.Equals(LeftType, other.LeftType, StringComparison.OrdinalIgnoreCase)
        && string.Equals(RightType, other.RightType, StringComparison.OrdinalIgnoreCase)
        && LeftLayout == other.LeftLayout
        && RightLayout == other.RightLayout;

    public override int GetHashCode() => HashCode.Combine(LeftLayout, RightLayout);

    /// <param name="kind">Whether the member is an attribute or a parameter; one can share the other's name.</param>
    /// <param name="member">The name both FOMs know the member by.</param>
    public static LayoutPairKey Of(
        ClassKind kind, string member, string? leftType, DataTypeSignature? left, string? rightType, DataTypeSignature? right) {
        var (a, b) = (NameOf(leftType), NameOf(rightType));
        return new LayoutPairKey(a.Length == 0 || b.Length == 0 ? $"{kind}:{member}" : "", a, b, Digest(left), Digest(right));
    }

    private static string NameOf(string? type) =>
        string.IsNullOrWhiteSpace(type) || DataTypeResolver.IsNotApplicable(type.Trim()) ? "" : type.Trim();

    private static string Digest(DataTypeSignature? layout) {
        if (layout is null) return "";

        var text = new StringBuilder();
        Write(layout);

        // A type is known by whichever spelling was met first, which must not make it another type.
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString().ToUpperInvariant())));

        void Write(DataTypeSignature part) {
            foreach (var fact in new[] {
                         part.Shape.ToString(), part.SourceName, part.Canonical, part.Bits?.ToString(), part.Count?.Text,
                         part.Encoding, part.Endian, string.Join('\n', part.Labels),
                     })
                text.Append(fact).Append('\0');

            text.Append('(');
            foreach (var inner in part.Parts) Write(inner);
            text.Append(')');
        }
    }
}
