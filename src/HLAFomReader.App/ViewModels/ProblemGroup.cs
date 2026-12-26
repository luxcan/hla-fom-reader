using System.Collections.Generic;
using System.IO;
using System.Linq;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.App.ViewModels;

/// <summary>
/// The warnings and errors of one kind that reading a FOM produced: what the kind means in plain
/// words, then where each one is.
/// </summary>
/// <param name="Title">What is wrong, such as "A Closing Quote Is Missing".</param>
/// <param name="Explanation">What the app did about it, or what it means for the user. Empty when there is nothing to add.</param>
/// <param name="Details">One line for each problem, saying where it is or what it is about.</param>
/// <param name="HasErrors">True when any of them is an error rather than a warning.</param>
public sealed record ProblemGroup(string Title, string Explanation, IReadOnlyList<string> Details, bool HasErrors) {
    /// <summary>How many of the elements using an undefined type are named before the rest are counted.</summary>
    private const int UsersShown = 3;

    /// <summary>
    /// Gathers a FOM's problems by kind, errors first and otherwise in the order they were reported.
    /// What the reader only noted for information is not a problem and is left out.
    /// </summary>
    public static IReadOnlyList<ProblemGroup> Gather(IEnumerable<FomDiagnostic> diagnostics) =>
        diagnostics
            .Where(d => d.Severity != DiagnosticSeverity.Info)
            .GroupBy(d => Describe(d.Code))
            .Select(kind => new ProblemGroup(
                kind.Key.Title,
                kind.Key.Explanation,
                kind.Select(DescribeOne).ToList(),
                kind.Any(d => d.Severity == DiagnosticSeverity.Error)))
            .OrderByDescending(group => group.HasErrors)
            .ToList();

    /// <summary>
    /// One problem's line. Where the heading already says what is wrong, the line only says which
    /// element it is about; otherwise it is the reader's own message and where it applies.
    /// </summary>
    private static string DescribeOne(FomDiagnostic diagnostic) => diagnostic switch {
        { Code: FomDiagnosticCodes.PairMismatch, Subject: { } subject, SourceFile: { } file } =>
            $"Only in {Path.GetFileName(file)}: {subject}",

        { Code: FomDiagnosticCodes.DataTypeNotDefined, Subject: { } subject } =>
            subject + UsedBy(diagnostic.RelatedElements),

        _ => Locate(diagnostic),
    };

    private static string UsedBy(IReadOnlyList<string> elements) => elements.Count switch {
        0 => "",
        <= UsersShown => $", used by {string.Join(", ", elements)}",
        _ => $", used by {string.Join(", ", elements.Take(UsersShown))} and {elements.Count - UsersShown} more",
    };

    /// <summary>The problem's message, behind the file and line it is on where the reader knew them.</summary>
    private static string Locate(FomDiagnostic diagnostic) {
        var place = new[] {
            string.IsNullOrWhiteSpace(diagnostic.SourceFile) ? null : Path.GetFileName(diagnostic.SourceFile),
            diagnostic.Line is { } line ? $"line {line}" : null,
        };

        var where = string.Join(", ", place.Where(part => part is not null));
        return where.Length == 0 ? diagnostic.Message : $"{where}: {diagnostic.Message}";
    }

    /// <summary>
    /// The plain wording for a problem code. Codes a user has no separate use for share a wording, and
    /// a code this does not know still shows, under a general heading.
    /// </summary>
    private static (string Title, string Explanation) Describe(string? code) => code switch {
        FomDiagnosticCodes.DataTypeNotDefined =>
            ("A Data Type Is Used but Not Defined",
             "Comparisons that use it cannot be confirmed. Add the type to the file, or register the FOM again with the module that defines it."),

        FomDiagnosticCodes.OmtRecoveryUsed =>
            ("The OMT File Could Not Be Read Normally",
             "The app read it one item at a time instead, so some may be missing. Check the file at the line given here."),

        FomDiagnosticCodes.MalformedSExpression =>
            ("Brackets or Quotes That Do Not Match", "The app carried on past them."),

        FomDiagnosticCodes.OmtUnterminatedString =>
            ("A Closing Quote Is Missing", "The value was taken up to the end of the line."),

        FomDiagnosticCodes.OmtParentNotFound or FomDiagnosticCodes.OmtParentIsSelf
            or FomDiagnosticCodes.OmtParentCycle or FomDiagnosticCodes.OmtIdMissing
            or FomDiagnosticCodes.OmtDuplicateId or FomDiagnosticCodes.OmtParentByName =>
            ("Classes or Interactions with an Unclear Parent",
             "Check where they appear in the class tree. Those whose parent was not found are listed at the top level."),

        FomDiagnosticCodes.PairMismatch =>
            ("The FED and OMT Files Do Not Match", "The FED is used where they disagree."),

        FomDiagnosticCodes.ModuleMergeConflict =>
            ("Modules Define the Same Item Differently", "The definition from the earlier module is used."),

        FomDiagnosticCodes.MixedRevisions =>
            ("The Modules Follow Different Versions of IEEE 1516", ""),

        FomDiagnosticCodes.ClassListedTwice or FomDiagnosticCodes.ClassCycle =>
            ("Classes Listed in More Than One Place", "Only the first place is kept."),

        FomDiagnosticCodes.XmlDataTypeRepeated =>
            ("A Data Type Is Defined Twice", "The first definition is used."),

        FomDiagnosticCodes.StandardAssumed or FomDiagnosticCodes.OmtHeaderMissing =>
            ("The File Does Not Clearly Say Which Standard It Follows", "The app worked it out from the rest of the file."),

        FomDiagnosticCodes.XmlElementEmpty or FomDiagnosticCodes.XmlElementUnnamed
            or FomDiagnosticCodes.Hla13ValueMissing or FomDiagnosticCodes.Hla13ElementUnnamed
            or FomDiagnosticCodes.Hla13TokenCount or FomDiagnosticCodes.FedBlockMissing =>
            ("Parts of the File Are Empty or Incomplete", "The app read what was there."),

        _ => ("Other Problems in the File", ""),
    };
}
