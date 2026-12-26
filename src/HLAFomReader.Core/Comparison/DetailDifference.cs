namespace HLAFomReader.Core.Comparison;

/// <summary>
/// One detail other than the datatype, such as ownership or delivery, that both FOMs state and state
/// differently.
/// </summary>
/// <param name="Name">What the detail is, e.g. <c>Delivery</c>.</param>
/// <param name="Left">What FOM A says, folded to one spelling across the HLA versions.</param>
/// <param name="Right">What FOM B says, folded the same way.</param>
public sealed record DetailDifference(string Name, string Left, string Right);
