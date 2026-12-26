using System;

namespace HLAFomReader.Core.Comparison;

/// <summary>What the user found out about a pair of layouts that the files do not say enough to compare.</summary>
/// <param name="IsSame">True when the two are laid out the same way.</param>
/// <param name="ConfirmedUtc">When the user said so.</param>
public sealed record LayoutConfirmation(LayoutPairKey Pair, bool IsSame, DateTime ConfirmedUtc);
