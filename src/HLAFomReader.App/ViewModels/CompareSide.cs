using HLAFomReader.Core.Comparison;

namespace HLAFomReader.App.ViewModels;

/// <summary>One of the two FOMs on the Compare screen.</summary>
/// <param name="Name">The short name, used in headings, filters and sentences.</param>
/// <param name="FullName">The name the FOM is registered under.</param>
/// <param name="Types">Reads this FOM's own datatypes.</param>
public sealed record CompareSide(string Name, string FullName, DataTypeResolver Types);
