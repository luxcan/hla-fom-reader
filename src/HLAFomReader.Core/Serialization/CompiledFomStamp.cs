using System;
using System.Collections.Generic;
using System.Linq;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.Core.Serialization;

/// <summary>
/// Gives a model compiled from several modules its own identity before it is written out.
/// </summary>
/// <remarks>
/// The module merge inherits the last module's identification wholesale, dependency references
/// included. Left alone, the compiled file would go on asking for the very modules it now contains.
/// </remarks>
public static class CompiledFomStamp {
    private const string DependencyType = "Dependency";

    /// <summary>
    /// Returns <paramref name="compiled"/> named as the user asked, without its dependency
    /// references, and with a record of what it was compiled from.
    /// </summary>
    /// <param name="compiled">The merged model.</param>
    /// <param name="name">The name to give it. Blank keeps the inherited one; otherwise trimmed.</param>
    /// <param name="moduleNames">
    /// The module file names, in load order. With more than one, a "Compiled from" line is added to
    /// the use history; the description is left alone, because that is what the modules said about
    /// themselves.
    /// </param>
    /// <returns>A new document sharing everything but the identification.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="compiled"/> is null.</exception>
    public static FomDocument Stamp(FomDocument compiled, string? name, IReadOnlyList<string>? moduleNames = null) {
        ArgumentNullException.ThrowIfNull(compiled);

        var identification = compiled.Identification.ToBuilder();

        if (!string.IsNullOrWhiteSpace(name))
            identification.Name = name.Trim();

        foreach (var dependency in identification.References.Where(IsDependency).ToList())
            identification.References.Remove(dependency);

        if (moduleNames is { Count: > 1 }) {
            identification.UseHistory.Add(
                "Compiled from " + moduleNames.Count + " modules, in order: "
                + string.Join(", ", moduleNames) + ".");
        }

        return compiled.WithIdentification(identification.Build());
    }

    /// <summary>
    /// True for a reference that tells a loader which module to load alongside this one.
    /// </summary>
    /// <remarks>
    /// An untyped reference counts only when its text says so, as the flattened text stored before
    /// references were structured did. Any other untyped one is kept: it cannot be shown to be a
    /// dependency, and dropping a citation is worse than keeping a stale loader hint.
    /// </remarks>
    private static bool IsDependency(ModelReference reference) =>
        string.IsNullOrWhiteSpace(reference.Type)
            ? reference.Identification.StartsWith(DependencyType + ":", StringComparison.OrdinalIgnoreCase)
            : string.Equals(reference.Type.Trim(), DependencyType, StringComparison.OrdinalIgnoreCase);
}
