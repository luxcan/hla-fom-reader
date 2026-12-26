using System;
using System.Collections.Generic;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.Core.Reporting;

/// <summary>One class as the export sees it: the class and how deep it sits.</summary>
/// <typeparam name="T">
/// <see cref="FomObjectClass"/> or <see cref="FomInteractionClass"/>. The two are separate types
/// with no common base beyond <see cref="FomNode"/>, which carries neither children nor members.
/// </typeparam>
/// <param name="Class">The class itself.</param>
/// <param name="Level">Depth, counting the root as 1 — the number the hierarchy sheet writes.</param>
internal readonly record struct ClassPath<T>(T Class, int Level);

/// <summary>
/// Depth-first pre-order walks of a document's two class trees, shared by every sheet the export
/// writes.
/// </summary>
/// <remarks>
/// <para>
/// One walk rather than one per sheet, because the sheets have to agree with each other. The
/// hierarchy sheet's merges are only rectangles because pre-order puts a class immediately before
/// its descendants and nothing else, and the member sheet's rows are only in the same order as the
/// hierarchy sheet's because it is the same order. Two copies of that traversal would be two
/// chances to drift apart, and the workbook would say two different things about one FOM.
/// </para>
/// <para>
/// The cycle and depth guards live here for the same reason. A class tree is a tree, but a
/// hand-assembled or malformed document can contain a cycle, and a guard that only some of the
/// sheets applied would leave one of them spinning on a file the others survived.
/// </para>
/// </remarks>
internal static class ClassWalk {
    /// <summary>
    /// Recursion limit. Deep enough that no real FOM comes close — they rarely go deeper than about ten levels — and shallow
    /// enough that a cycle the visited-set somehow missed still terminates.
    /// </summary>
    public const int MaxDepth = 64;

    /// <summary>The object class tree, depth-first, roots in declaration order.</summary>
    public static List<ClassPath<FomObjectClass>> Objects(FomDocument document) {
        ArgumentNullException.ThrowIfNull(document);
        return Walk<FomObjectClass>(document.ObjectClasses, c => c.Children);
    }

    /// <summary>The interaction class tree, depth-first, roots in declaration order.</summary>
    public static List<ClassPath<FomInteractionClass>> Interactions(FomDocument document) {
        ArgumentNullException.ThrowIfNull(document);
        return Walk<FomInteractionClass>(document.InteractionClasses, c => c.Children);
    }

    private static List<ClassPath<T>> Walk<T>(IEnumerable<T?> roots, Func<T, IEnumerable<T?>> children)
        where T : class {
        var paths = new List<ClassPath<T>>();
        var visited = new HashSet<T>(ReferenceEqualityComparer.Instance);

        foreach (var root in roots)
            Visit(root, level: 1, paths, visited, children);

        return paths;
    }

    private static void Visit<T>(
        T? node,
        int level,
        List<ClassPath<T>> paths,
        HashSet<T> visited,
        Func<T, IEnumerable<T?>> children)
        where T : class {
        if (node is null || level > MaxDepth || !visited.Add(node)) return;

        paths.Add(new ClassPath<T>(node, level));

        foreach (var child in children(node))
            Visit(child, level + 1, paths, visited, children);
    }
}
