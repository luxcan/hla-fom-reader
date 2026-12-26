using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.Core.Comparison;

/// <summary>
/// Builds the <see cref="AttributeDataMap"/>: the class-by-attribute worksheet somebody reads when
/// they have to move data from one FOM onto another.
/// </summary>
/// <remarks>
/// <para>
/// Only two things decide a row, because on the wire only two things exist: which attributes a
/// class carries, and what each one is typed as. Sharing, ownership and the like describe the model
/// rather than the data, so they are reported beside the result and never change it.
/// </para>
/// <para>
/// "Carries" means the <b>effective</b> set. HLA classes inherit every attribute their ancestors
/// declare, so a class that declares nothing still publishes its ancestors' set — a leaf such as
/// <c>ContainerShip</c> may declare no attributes and inherit dozens. Mapping the declared set would
/// report <c>ContainerShip</c> as empty, which is worse than saying nothing at all. The inheritance walk
/// goes root-down, and an attribute a subclass declares again is listed once, as inherited.
/// </para>
/// <para>
/// Content problems never throw: a malformed document produces a thinner map, not an exception.
/// </para>
/// <para>
/// Datatypes are compared on what they <b>encode as</b>, not on what they are called. Each side's
/// name is resolved through its own document's datatype tables by a <see cref="DataTypeResolver"/>,
/// and <see cref="LayoutComparer"/> decides the row. A generational migration renames nearly
/// everything — <c>short</c> to <c>HLAinteger16BE</c>, <c>long</c> to <c>HLAinteger32BE</c> —
/// and reporting those as changes buries the few that genuinely re-encode, so a rename gets its own
/// status and is kept out of <see cref="AttributeDataMap.ActionableCount"/>.
/// </para>
/// </remarks>
public static class AttributeMapper {
    /// <summary>Generic name of the A side, used when a row or advisory has to point at a side.</summary>
    private const string LeftSideName = "FOM A";

    /// <summary>Generic name of the B side.</summary>
    private const string RightSideName = "FOM B";

    /// <summary>
    /// Maps every attribute of every object class in <paramref name="left"/> against
    /// <paramref name="right"/>.
    /// </summary>
    /// <param name="left">The A side of the map.</param>
    /// <param name="right">The B side of the map.</param>
    /// <param name="options">Matching knobs; strict defaults are used when null.</param>
    /// <returns>
    /// One row per attribute per class, grouped by class in the A document's own tree order, with
    /// classes that exist only in B appended at the end.
    /// </returns>
    /// <exception cref="ArgumentNullException">Either document is null.</exception>
    public static AttributeDataMap Build(FomDocument left, FomDocument right, ComparisonOptions? options = null) {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        // Cloned so a later change to the caller's instance cannot invalidate a map already handed out.
        var effective = (options ?? new ComparisonOptions()).Clone();

        return new Run(left, right, effective, ClassKind.Object).Execute();
    }

    /// <summary>
    /// Lists every class of either FOM, or every interaction, matched by qualified name, with how many
    /// members of each pair need checking.
    /// </summary>
    /// <param name="left">FOM A.</param>
    /// <param name="right">FOM B.</param>
    /// <param name="kind">Which of the two class trees to list.</param>
    /// <param name="options">Matching knobs; strict defaults are used when null.</param>
    /// <param name="confirmations">What the user has said about layouts the files leave open.</param>
    /// <returns>A's classes in tree order, then the ones only B has. A class with no name is left out.</returns>
    /// <exception cref="ArgumentNullException">Either document is null.</exception>
    public static IReadOnlyList<ClassPair> ListPairs(
        FomDocument left, FomDocument right, ClassKind kind = ClassKind.Object, ComparisonOptions? options = null,
        IEnumerable<LayoutConfirmation>? confirmations = null) {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        var effective = (options ?? new ComparisonOptions()).Clone();

        return new Run(left, right, effective, kind, confirmations).ListPairs();
    }

    /// <summary>
    /// Maps <b>one</b> class of <paramref name="left"/> against <b>one</b> class of
    /// <paramref name="right"/>, whatever the two are called.
    /// </summary>
    /// <param name="left">The A side.</param>
    /// <param name="right">The B side.</param>
    /// <param name="leftClassName">Qualified name of the class chosen in A, or null for none.</param>
    /// <param name="rightClassName">Qualified name of the class chosen in B, or null for none.</param>
    /// <param name="options">Matching knobs; strict defaults are used when null.</param>
    /// <param name="kind">Whether the two names are object classes or interactions.</param>
    /// <param name="confirmations">What the user has said about layouts the files leave open.</param>
    /// <returns>
    /// One row per attribute of the union of the two effective sets. With a class on one side only,
    /// every row is <see cref="AttributeMapStatus.Unpaired"/> and carries that side alone. With
    /// neither, the map is empty.
    /// </returns>
    /// <remarks>
    /// <para>
    /// This is what the Compare screen shows for one class, and it is a different question from
    /// <see cref="Build"/>. Build asks "how do these two FOMs line up?" and answers class by matched
    /// class. This asks "if I move this class's data onto that one, what happens?" — a question about
    /// a pairing the user made, which no name matching can discover. A new FOM version may split an
    /// old class such as <c>ContainerShip</c> across a reworked hierarchy, and lining the old class up against the new one
    /// is precisely the judgement the screen exists to support.
    /// </para>
    /// <para>
    /// A name that matches no class resolves to null and behaves exactly like an unpicked side,
    /// per the house rule that content problems yield a thinner result rather than an exception.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">Either document is null.</exception>
    public static AttributeDataMap BuildForClasses(
        FomDocument left,
        FomDocument right,
        string? leftClassName,
        string? rightClassName,
        ComparisonOptions? options = null,
        ClassKind kind = ClassKind.Object,
        IEnumerable<LayoutConfirmation>? confirmations = null) {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        var effective = (options ?? new ComparisonOptions()).Clone();

        return new Run(left, right, effective, kind, confirmations).ExecuteForClasses(leftClassName, rightClassName);
    }

    /// <summary>The advisory shown for a side that carries no datatype information whatsoever.</summary>
    private static string TypelessMessage(string sideName) =>
        $"{sideName} has no datatypes (HLA 1.3 FED); register its .omt to compare encodings";

    /// <summary>Says that a result came from a person, for whoever reads the sheet later.</summary>
    private static string ConfirmedNote(LayoutConfirmation confirmation) =>
        $"Marked as {(confirmation.IsSame ? "the same" : "different")} by hand on "
        + $"{confirmation.ConfirmedUtc.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)}. "
        + "The files do not say enough to compare it.";

    /// <summary>
    /// The advisory that tells the reader how much of the datatype churn is spelling rather than
    /// substance — the single most useful sentence on a generational migration.
    /// </summary>
    private static string RenameMessage(int renamed, int changed) =>
        $"{renamed} attribute{(renamed == 1 ? "" : "s")} changed datatype name only — the encoding " +
        $"is identical, so no conversion is needed. {changed} genuinely re-encode{(changed == 1 ? "s" : "")}.";

    /// <summary>One attribute of a class's effective set, together with the class that declares it.</summary>
    private sealed class ResolvedAttribute {
        /// <summary>How many values the file says the member holds; unspecified outside HLA 1.3.</summary>
        internal FomCardinality Cardinality { get; }

        internal FomNode Node { get; }

        internal ResolvedAttribute(
            string key, Member member, string declaredIn, string declaredInQualified) {
            Key = key;
            Name = RawName(member.Node);
            DataType = member.DataType;
            Cardinality = member.Cardinality;
            Node = member.Node;
            DeclaredIn = declaredIn;
            DeclaredInQualified = declaredInQualified;
        }

        /// <summary>Normalised name, used to line the attribute up with the other side.</summary>
        internal string Key { get; }

        /// <summary>The name as the document spells it, which is what the reader sees.</summary>
        internal string Name { get; }

        /// <summary>Datatype as written; null for a document with no datatype table.</summary>
        internal string? DataType { get; }

        /// <summary>Local name of the declaring class — an ancestor whenever the attribute is inherited.</summary>
        internal string DeclaredIn { get; }

        /// <summary>
        /// Dotted name of the declaring class. Kept beside the local one because two independently
        /// chosen classes may sit in unrelated trees that both contain a <c>Crane</c>.
        /// </summary>
        internal string DeclaredInQualified { get; }
    }

    /// <summary>What an attribute and a parameter have in common.</summary>
    private readonly record struct Member(FomNode Node, string? DataType, FomCardinality Cardinality);

    private static string RawClassKey(FomNode node) {
        if (!string.IsNullOrWhiteSpace(node.QualifiedName)) return node.QualifiedName.Trim();
        return string.IsNullOrWhiteSpace(node.Name) ? string.Empty : node.Name.Trim();
    }

    /// <summary>The name as the document spells it, falling back to the path for an unnamed node.</summary>
    private static string RawName(FomNode node) =>
        string.IsNullOrWhiteSpace(node.Name) ? RawClassKey(node) : node.Name.Trim();

    /// <summary>One build. Holds the per-class resolution cache, so it is never shared between calls.</summary>
    private sealed class Run {
        private readonly ClassKind _kind;

        private readonly FomDocument _left;
        private readonly FomDocument _right;
        private readonly ComparisonOptions _o;
        private readonly Dictionary<LayoutPairKey, LayoutConfirmation> _confirmations = new();

        /// <summary>
        /// Effective sets already worked out, keyed by class instance. <see cref="FomNode"/>
        /// does not override Equals, so the default comparer is reference identity — which is what is
        /// wanted here, since two different classes may legitimately share a local name, and since
        /// both documents share this one cache.
        /// </summary>
        private readonly Dictionary<FomNode, IReadOnlyList<ResolvedAttribute>> _resolved = new();

        /// <summary>
        /// Datatype resolution for the A side. One per document, built once and memoising every
        /// answer: a real FOM types thousands of attributes with a few hundred datatypes, so
        /// building a resolver per attribute would re-walk the same records over and over. A name
        /// must be resolved against its <em>own</em> document's tables, which is why there are two.
        /// </summary>
        /// <remarks>Deferred, so a comparison that types nothing on one side does not read its tables.</remarks>
        private readonly Lazy<DataTypeResolver> _leftTypes;

        /// <summary>Datatype resolution for the B side; see <see cref="_leftTypes"/>.</summary>
        private readonly Lazy<DataTypeResolver> _rightTypes;

        private bool _leftTypeless;
        private bool _rightTypeless;

        /// <summary>
        /// Whether a change of declaring class is worth reporting as <see cref="AttributeMapStatus.Moved"/>.
        /// </summary>
        /// <remarks>
        /// True for the whole-FOM map, where both sides walk the same matched class and a different
        /// ancestor really is a move. False for a class pair the user chose by hand: see the comment
        /// in <see cref="MatchedRow"/>.
        /// </remarks>
        private bool _reportMoves = true;

        internal Run(
            FomDocument left, FomDocument right, ComparisonOptions options, ClassKind kind,
            IEnumerable<LayoutConfirmation>? confirmations = null) {
            _kind = kind;
            _left = left;
            _right = right;
            _o = options;

            foreach (var confirmation in confirmations ?? Array.Empty<LayoutConfirmation>())
                _confirmations[confirmation.Pair] = confirmation;

            _leftTypes = new Lazy<DataTypeResolver>(() => new DataTypeResolver(left));
            _rightTypes = new Lazy<DataTypeResolver>(() => new DataTypeResolver(right));
        }

        internal AttributeDataMap Execute() {
            var leftClasses = ClassesInTreeOrder(_left);
            var rightClasses = ClassesInTreeOrder(_right);

            // Whether a side carries datatypes at all is a property of the whole map rather than of a
            // row, and it decides how every matched row is judged, so it is settled up front. The
            // resolution work is cached, so this pass costs nothing the row building would not.
            _leftTypeless = IsTypeless(leftClasses);
            _rightTypeless = IsTypeless(rightClasses);

            var note = TypelessNote();

            var rightByKey = new Dictionary<string, FomNode>(_o.NameComparer);
            foreach (var objectClass in rightClasses) {
                var key = ClassKey(objectClass);
                if (key.Length == 0) continue;

                // A repeated qualified name means a malformed document. Keeping the first is
                // deterministic, and quietly ignoring the rest beats throwing over bad content.
                rightByKey.TryAdd(key, objectClass);
            }

            var rows = new List<AttributeMapRow>();
            var matchedRight = new HashSet<FomNode>();

            foreach (var leftClass in leftClasses) {
                var key = ClassKey(leftClass);

                // The A document's spelling wins for a class both sides have: the reader is working
                // from what they already know.
                var className = RawClassKey(leftClass);

                if (key.Length != 0 && rightByKey.TryGetValue(key, out var rightClass)) {
                    matchedRight.Add(rightClass);
                    AddMatchedClass(rows, className, leftClass, rightClass, note);
                } else {
                    AddOneSidedClass(rows, className, leftClass, AttributeMapStatus.OnlyInLeft, onLeft: true);
                }
            }

            // Classes only B has come last: they are additions, and a reader works through what they
            // already have before reading what is new.
            foreach (var rightClass in rightClasses) {
                if (matchedRight.Contains(rightClass)) continue;
                AddOneSidedClass(rows, RawClassKey(rightClass), rightClass, AttributeMapStatus.OnlyInRight, onLeft: false);
            }

            var map = new AttributeDataMap {
                Rows = rows,
                LeftLabel = Label(_left, LeftSideName),
                RightLabel = Label(_right, RightSideName),
            };

            // Once, not per row: the rows carry the same text as a Note, but the reader needs to be
            // told the map's fidelity before they start reading it.
            if (_leftTypeless) map.Advisories.Add(TypelessMessage(LeftSideName));
            if (_rightTypeless) map.Advisories.Add(TypelessMessage(RightSideName));

            // The headline of a generational migration: how much of the datatype churn is a rename.
            // Said only when there is something to say — on a pair that renamed nothing, the line
            // would be a zero taking up room the real advisories need.
            if (map.RenamedCount > 0)
                map.Advisories.Add(RenameMessage(map.RenamedCount, map.DataTypeChangedCount));

            return map;
        }

        /// <summary>Backs <see cref="AttributeMapper.ListPairs"/>.</summary>
        internal IReadOnlyList<ClassPair> ListPairs() {
            var leftClasses = ClassesInTreeOrder(_left);
            var rightClasses = ClassesInTreeOrder(_right);

            var rightByKey = new Dictionary<string, FomNode>(_o.NameComparer);
            foreach (var node in rightClasses) {
                var key = ClassKey(node);
                if (key.Length != 0) rightByKey.TryAdd(key, node);
            }

            var pairs = new List<ClassPair>(leftClasses.Count + rightClasses.Count);

            // A repeated name means a malformed document. Only the first can be opened by name.
            var seen = new HashSet<string>(_o.NameComparer);
            var matched = new HashSet<FomNode>();
            var rows = new List<AttributeMapRow>();

            foreach (var node in leftClasses) {
                var key = ClassKey(node);
                if (key.Length == 0 || !seen.Add(key)) continue;

                if (!rightByKey.TryGetValue(key, out var counterpart)) {
                    pairs.Add(new ClassPair(RawClassKey(node), null, 0));
                    continue;
                }

                matched.Add(counterpart);
                rows.Clear();
                AddMatchedClass(rows, RawClassKey(node), node, counterpart, note: null);
                pairs.Add(new ClassPair(RawClassKey(node), RawClassKey(counterpart), rows.Count(r => r.IsToCheck)));
            }

            foreach (var node in rightClasses)
                if (!matched.Contains(node) && ClassKey(node) is { Length: > 0 } key && seen.Add(key))
                    pairs.Add(new ClassPair(null, RawClassKey(node), 0));

            return pairs;
        }

        /// <summary>Backs <see cref="AttributeMapper.BuildForClasses"/>.</summary>
        internal AttributeDataMap ExecuteForClasses(string? leftClassName, string? rightClassName) {
            var leftClasses = ClassesInTreeOrder(_left);
            var rightClasses = ClassesInTreeOrder(_right);

            // Whether a side carries datatypes at all stays a property of the whole document rather
            // than of the chosen class: a FED has no datatype table anywhere, and saying so from one
            // class's attributes would depend on which class the user happened to pick.
            _leftTypeless = IsTypeless(leftClasses);
            _rightTypeless = IsTypeless(rightClasses);

            var leftClass = FindClass(leftClasses, leftClassName);
            var rightClass = FindClass(rightClasses, rightClassName);

            var rows = new List<AttributeMapRow>();

            if (leftClass is not null && rightClass is not null) {
                // The two classes were chosen by hand, so a different declaring ancestor on each
                // side is the pairing itself rather than a move. See MatchedRow.
                _reportMoves = SameClass(leftClass, rightClass);

                // A's spelling leads for a matched pair, as it does on the whole-FOM map; the two
                // qualified names are carried on the map itself, where they can say which is which.
                AddMatchedClass(rows, RawClassKey(leftClass), leftClass, rightClass, TypelessNote());
            } else if (leftClass is not null) {
                AddOneSidedClass(
                    rows, RawClassKey(leftClass), leftClass, AttributeMapStatus.Unpaired, onLeft: true);
            } else if (rightClass is not null) {
                AddOneSidedClass(
                    rows, RawClassKey(rightClass), rightClass, AttributeMapStatus.Unpaired, onLeft: false);
            }

            var map = new AttributeDataMap {
                Rows = rows,
                Kind = _kind,
                ClassDifferences = leftClass is null || rightClass is null
                    ? Array.Empty<DetailDifference>()
                    : Differences(leftClass, rightClass),
                LeftLabel = Label(_left, LeftSideName),
                RightLabel = Label(_right, RightSideName),

                // The name as the document spells it, not as the caller typed it: the two are the
                // same string today, but the map is read back by the export and the headline, and
                // echoing the caller would let a differently cased request rename the class on screen.
                LeftClassName = leftClass is null ? null : RawClassKey(leftClass),
                RightClassName = rightClass is null ? null : RawClassKey(rightClass),
            };

            if (_leftTypeless) map.Advisories.Add(TypelessMessage(LeftSideName));
            if (_rightTypeless) map.Advisories.Add(TypelessMessage(RightSideName));

            if (map.RenamedCount > 0)
                map.Advisories.Add(RenameMessage(map.RenamedCount, map.DataTypeChangedCount));

            return map;
        }

        /// <summary>
        /// The class a picker's qualified name names, or null when nothing is chosen or nothing
        /// matches. Folded through the same normalisation the rest of the matching uses, so a
        /// dialect spelling of the root does not lose the class.
        /// </summary>
        private FomNode? FindClass(List<FomNode> classes, string? qualifiedName) {
            if (string.IsNullOrWhiteSpace(qualifiedName)) return null;

            var wanted = ClassKey(qualifiedName.Trim());
            if (string.IsNullOrEmpty(wanted)) return null;

            foreach (var objectClass in classes) {
                var key = ClassKey(objectClass);
                if (key.Length != 0 && string.Equals(key, wanted, _o.NameComparison)) return objectClass;
            }

            return null;
        }

        /// <summary>True when both sides picked what is, after folding, the same class.</summary>
        private bool SameClass(FomNode left, FomNode right) {
            var a = ClassKey(left);
            var b = ClassKey(right);

            return a.Length != 0 && b.Length != 0 && string.Equals(a, b, _o.NameComparison);
        }

        // ------------------------------------------------------------------------- rows

        /// <summary>Emits the rows for a class both documents have.</summary>
        private void AddMatchedClass(
            List<AttributeMapRow> rows,
            string className,
            FomNode leftClass,
            FomNode rightClass,
            string? note) {
            var leftItems = Resolve(leftClass);
            var rightItems = Resolve(rightClass);

            var rightByKey = new Dictionary<string, ResolvedAttribute>(_o.NameComparer);
            foreach (var item in rightItems) rightByKey.TryAdd(item.Key, item);

            var matched = new HashSet<string>(_o.NameComparer);

            foreach (var item in leftItems) {
                if (rightByKey.TryGetValue(item.Key, out var counterpart)) {
                    matched.Add(item.Key);
                    rows.Add(MatchedRow(className, item, counterpart, note));
                } else {
                    rows.Add(OneSidedRow(className, item, AttributeMapStatus.OnlyInLeft, onLeft: true));
                }
            }

            // Attributes B adds to the class trail the ones A already had, so the block still reads in
            // the order the detail screen shows.
            foreach (var item in rightItems) {
                if (matched.Contains(item.Key)) continue;
                rows.Add(OneSidedRow(className, item, AttributeMapStatus.OnlyInRight, onLeft: false));
            }
        }

        /// <summary>
        /// Emits the rows for a class only one document has. A whole class appearing or disappearing is
        /// precisely what a remap has to account for, so every effective attribute it carries earns a
        /// row rather than vanishing with the class.
        /// </summary>
        private void AddOneSidedClass(
            List<AttributeMapRow> rows,
            string className,
            FomNode objectClass,
            AttributeMapStatus status,
            bool onLeft) {
            foreach (var item in Resolve(objectClass))
                rows.Add(OneSidedRow(className, item, status, onLeft));
        }

        private AttributeMapRow MatchedRow(
            string className,
            ResolvedAttribute left,
            ResolvedAttribute right,
            string? note) {
            var leftType = OmtNormalizer.NormalizeText(left.DataType, _o);
            var rightType = OmtNormalizer.NormalizeText(right.DataType, _o);

            // Resolved even when the classification will not need it: the encoding columns are the
            // reader's evidence, and an unresolved "?(Foo)" showing there is itself the answer to
            // "why is this row still flagged when the two names look interchangeable?".
            var leftSignature = leftType is null ? null : _leftTypes.Value.Resolve(left.DataType, left.Cardinality);
            var rightSignature = rightType is null ? null : _rightTypes.Value.Resolve(right.DataType, right.Cardinality);

            // The attribute is still on the class either way — inheritance sees to that — so a change
            // of declaring class is context for the reader rather than work for them.
            //
            // Only ever reported when the two sides are looking at the same class. Once the user
            // picks ContainerShip against CargoVessel, the two attributes are necessarily declared
            // on different ancestors of two different trees, so every single row would come back
            // "Moved" — restating the pairing the user made themselves as though it were a finding.
            var moved = _reportMoves && !SameDeclaringClass(left.DeclaredIn, right.DeclaredIn);

            AttributeMapStatus status;
            var rowNote = note;

            // The two names say nothing on their own: each is resolved through its own document's tables,
            // so one name can hide two layouts and two names can share one.
            var match = CompareLayouts(left, leftSignature, rightSignature);

            // Where the files leave it open, the user may have found out and said so.
            var openPair = match == LayoutMatch.Unconfirmed
                ? LayoutPairKey.Of(_kind, left.Key, leftType, leftSignature, rightType, rightSignature)
                : null;
            var confirmation = openPair is null ? null : _confirmations.GetValueOrDefault(openPair);
            if (confirmation is not null) {
                match = confirmation.IsSame ? LayoutMatch.Same : LayoutMatch.Different;
                rowNote = ConfirmedNote(confirmation);
            }

            switch (match) {
                case LayoutMatch.Different:
                    status = AttributeMapStatus.DataTypeChanged;
                    break;

                case LayoutMatch.Unconfirmed:
                    status = AttributeMapStatus.Unconfirmed;
                    rowNote ??= (UnresolvedName(leftSignature) ?? UnresolvedName(rightSignature)) is { } unresolved
                        ? $"The layout of '{unresolved}' could not be worked out from the file."
                        : null;
                    break;

                default:
                    // A type only one file gives has not been renamed.
                    status = leftType is not null && rightType is not null && !SameText(leftType, rightType)
                            ? AttributeMapStatus.Renamed
                        : moved ? AttributeMapStatus.Moved
                        : AttributeMapStatus.Same;
                    break;
            }

            return new AttributeMapRow {
                ClassName = className,
                AttributeName = left.Name,

                // Only when the spellings genuinely differ. The two sides matched on a normalised
                // key, which folds privilegeToDelete onto HLAprivilegeToDeleteObject, and the
                // side-by-side sheet has to be able to print both names.
                RightAttributeName =
                    string.Equals(left.Name, right.Name, StringComparison.Ordinal) ? null : right.Name,

                LeftDeclaredIn = left.DeclaredIn,
                LeftDeclaredInQualified = left.DeclaredInQualified,
                LeftDataType = leftType,
                LeftEncoding = leftSignature?.Canonical,
                RightDeclaredIn = right.DeclaredIn,
                RightDeclaredInQualified = right.DeclaredInQualified,
                RightDataType = rightType,
                RightEncoding = rightSignature?.Canonical,
                LeftLayout = leftSignature,
                RightLayout = rightSignature,
                OtherDifferences = Differences(left.Node, right.Node),
                OpenPair = openPair,
                Confirmation = confirmation,
                Status = status,
                Note = rowNote,
            };
        }

        /// <summary>
        /// A row carrying one side only.
        /// </summary>
        /// <param name="onLeft">
        /// Which side's columns to fill. Passed rather than derived from
        /// <paramref name="status"/>, because <see cref="AttributeMapStatus.Unpaired"/> says nothing
        /// about which side the attribute came from — only that the other one has no class chosen.
        /// </param>
        private AttributeMapRow OneSidedRow(
            string className, ResolvedAttribute item, AttributeMapStatus status, bool onLeft) {
            var dataType = OmtNormalizer.NormalizeText(item.DataType, _o);

            // A one-sided row has nothing to compare against, but its encoding is still worth
            // showing: it is what a reader needs in order to choose the attribute on the other side
            // that this data could be moved onto.
            var layout = dataType is null
                ? null
                : (onLeft ? _leftTypes.Value : _rightTypes.Value).Resolve(item.DataType, item.Cardinality);
            var encoding = layout?.Canonical;

            return new AttributeMapRow {
                ClassName = className,
                AttributeName = item.Name,
                LeftDeclaredIn = onLeft ? item.DeclaredIn : null,
                LeftDeclaredInQualified = onLeft ? item.DeclaredInQualified : null,
                LeftDataType = onLeft ? dataType : null,
                LeftEncoding = onLeft ? encoding : null,
                RightDeclaredIn = onLeft ? null : item.DeclaredIn,
                RightDeclaredInQualified = onLeft ? null : item.DeclaredInQualified,
                RightDataType = onLeft ? null : dataType,
                RightEncoding = onLeft ? null : encoding,
                LeftLayout = onLeft ? layout : null,
                RightLayout = onLeft ? null : layout,
                Status = status,
            };
        }

        private static LayoutMatch CompareLayouts(
            ResolvedAttribute left, DataTypeSignature? leftLayout, DataTypeSignature? rightLayout) {
            var match = LayoutComparer.Compare(leftLayout, rightLayout);

            // The standard defines this attribute and the RTI handles it. Files usually leave its type
            // out, which would otherwise put one thing to check on every single class.
            return match == LayoutMatch.Unconfirmed && left.Key == OmtNormalizer.PrivilegeToDeleteName
                ? LayoutMatch.Same
                : match;
        }

        /// <summary>What two matched classes or members state differently, their datatypes aside.</summary>
        /// <remarks>
        /// A detail only one side states is not a difference: HLA 1.3 and IEEE 1516 record different
        /// things, and a FED records hardly any of them.
        /// </remarks>
        private IReadOnlyList<DetailDifference> Differences(FomNode left, FomNode right) {
            var found = new List<DetailDifference>();

            switch (left, right) {
                case (FomAttribute a, FomAttribute b):
                    Add("Sent", Text(a.UpdateType), Text(b.UpdateType));
                    Add("Update Condition", Text(a.UpdateCondition), Text(b.UpdateCondition));
                    Add("Ownership", OmtNormalizer.NormalizeOwnership(a.Ownership), OmtNormalizer.NormalizeOwnership(b.Ownership));
                    Add("Sharing", OmtNormalizer.NormalizeSharing(a.Sharing), OmtNormalizer.NormalizeSharing(b.Sharing));
                    Add("Delivery", Delivery(a.Transportation), Delivery(b.Transportation));
                    Add("Order", Order(a.Order), Order(b.Order));
                    break;

                case (FomObjectClass a, FomObjectClass b):
                    Add("Sharing", OmtNormalizer.NormalizeSharing(a.Sharing), OmtNormalizer.NormalizeSharing(b.Sharing));
                    break;

                case (FomInteractionClass a, FomInteractionClass b):
                    Add("Sharing", OmtNormalizer.NormalizeSharing(a.Sharing), OmtNormalizer.NormalizeSharing(b.Sharing));
                    Add("Delivery", Delivery(a.Transportation), Delivery(b.Transportation));
                    Add("Order", Order(a.Order), Order(b.Order));
                    break;
            }

            return found;

            void Add(string name, string? a, string? b) {
                if (a is null || b is null) return;
                if (!string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) found.Add(new DetailDifference(name, a, b));
            }

            string? Text(string? value) =>
                OmtNormalizer.NormalizeText(value, _o) is { } text && !OmtNormalizer.IsNotApplicable(text) ? text : null;

            string? Delivery(string? value) => Text(OmtNormalizer.NormalizeTransportation(value, _o));

            string? Order(string? value) => Text(OmtNormalizer.NormalizeOrder(value, _o));
        }

        /// <summary>
        /// The datatype name behind a signature that could not be resolved, or null when the
        /// signature is absent or did resolve. Used to name the culprit in a row's note.
        /// </summary>
        private static string? UnresolvedName(DataTypeSignature? signature) {
            if (signature is null || signature.IsResolved) return null;
            return string.IsNullOrWhiteSpace(signature.SourceName) ? null : signature.SourceName;
        }

        // ------------------------------------------------------------- effective attributes

        /// <summary>
        /// Every attribute the class actually has: everything inherited from its ancestors, in
        /// ancestor order, followed by the ones it declares itself.
        /// </summary>
        /// <remarks>
        /// An attribute a subclass declares again is listed once, as inherited. Results are memoised: a real
        /// FOM has thousands of attributes across a deep tree, and re-walking the ancestry for every
        /// class would make the map quadratic in the depth of the tree for no reason.
        /// </remarks>
        private IReadOnlyList<ResolvedAttribute> Resolve(FomNode objectClass) {
            if (_resolved.TryGetValue(objectClass, out var cached)) return cached;

            // Climb only as far as the nearest ancestor already resolved — normally the direct parent,
            // because classes are visited root-down — so each class costs its own attributes rather
            // than a fresh walk of the whole ancestry. The guard set also stops a malformed parent
            // cycle from looping for ever.
            var chain = new List<FomNode>();
            var guard = new HashSet<FomNode>();
            IReadOnlyList<ResolvedAttribute> resolved = Array.Empty<ResolvedAttribute>();

            for (var current = objectClass; current is not null && guard.Add(current); current = ParentOf(current)) {
                if (_resolved.TryGetValue(current, out var known)) {
                    resolved = known;
                    break;
                }

                chain.Add(current);
            }

            // The chain was collected leaf-first; replay it root-down so inherited attributes lead.
            for (var i = chain.Count - 1; i >= 0; i--) {
                var owner = chain[i];

                var items = new List<ResolvedAttribute>(resolved);
                var seen = new HashSet<string>(_o.NameComparer);
                foreach (var item in items) seen.Add(item.Key);

                foreach (var member in MembersOf(owner)) {
                    var key = MemberKey(member.Node);

                    // A nameless attribute is the mark of a partial parse: it can never be matched, and
                    // admitting it would collide with every other nameless one.
                    if (key.Length == 0) continue;
                    if (!seen.Add(key)) continue;

                    items.Add(new ResolvedAttribute(
                        key, member, RawName(owner), RawClassKey(owner)));
                }

                resolved = items;
                _resolved[owner] = items;
            }

            return resolved;
        }

        /// <summary>
        /// True when the side has attributes but not one of them names a datatype — the signature of an
        /// HLA 1.3 FED, which has no datatype table at all.
        /// </summary>
        /// <remarks>
        /// A side with no attributes is not typeless, it is empty, and must not raise the advisory.
        /// </remarks>
        private bool IsTypeless(List<FomNode> classes) {
            var anyAttributes = false;

            foreach (var objectClass in classes) {
                foreach (var item in Resolve(objectClass)) {
                    anyAttributes = true;
                    if (OmtNormalizer.NormalizeText(item.DataType, _o) is not null) return false;
                }
            }

            return anyAttributes;
        }

        /// <summary>The note carried by every matched row when a side cannot express datatypes.</summary>
        private string? TypelessNote() {
            if (_leftTypeless && _rightTypeless)
                return $"{TypelessMessage(LeftSideName)} {TypelessMessage(RightSideName)}";

            if (_leftTypeless) return TypelessMessage(LeftSideName);
            if (_rightTypeless) return TypelessMessage(RightSideName);

            return null;
        }

        // ---------------------------------------------------------------------- matching

        /// <summary>
        /// Every object class of the document, root first and then depth-first through the children —
        /// the order the map is read in.
        /// </summary>
        private List<FomNode> ClassesInTreeOrder(FomDocument document) {
            var ordered = new List<FomNode>();

            foreach (var node in AllClasses(document)) {
                // The MOM is the RTI's own housekeeping model rather than federation data, and it
                // is a subtree, so skipping a class skips everything below it too.
                if (_o.IgnoreManagementObjectModel && OmtNormalizer.IsManagementClass(RawClassKey(node)))
                    continue;

                ordered.Add(node);
            }

            return ordered;
        }

        private IEnumerable<FomNode> AllClasses(FomDocument document) =>
            _kind == ClassKind.Object ? document.AllObjectClasses() : document.AllInteractionClasses();

        private static FomNode? ParentOf(FomNode node) => node switch {
            FomObjectClass objectClass => objectClass.Parent,
            FomInteractionClass interaction => interaction.Parent,
            _ => null,
        };

        private static IEnumerable<Member> MembersOf(FomNode node) => node switch {
            FomObjectClass objectClass =>
                objectClass.Attributes.Select(a => new Member(a, a.DataType, a.Cardinality)),
            FomInteractionClass interaction =>
                interaction.Parameters.Select(p => new Member(p, p.DataType, p.Cardinality)),
            _ => Enumerable.Empty<Member>(),
        };

        /// <summary>Datatype equality, where null and empty are the same thing.</summary>
        private bool SameText(string? left, string? right) {
            if (left is null || right is null) return left is null && right is null;
            return string.Equals(left, right, _o.NameComparison);
        }

        /// <summary>
        /// True when both sides declare the attribute on the same class, folding the dialect spellings
        /// of the root so <c>ObjectRoot</c> and <c>HLAobjectRoot</c> are not read as a move.
        /// </summary>
        /// <remarks>
        /// An unknown declaring class on either side counts as agreement: a partial parse should not
        /// invent work for the reader.
        /// </remarks>
        private bool SameDeclaringClass(string? left, string? right) {
            var a = OmtNormalizer.NormalizeName(left, _o)?.Trim();
            var b = OmtNormalizer.NormalizeName(right, _o)?.Trim();

            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return true;

            return string.Equals(a, b, _o.NameComparison);
        }

        /// <summary>Normalised dotted name, used to match a class with its counterpart.</summary>
        private string ClassKey(FomNode node) => ClassKey(RawClassKey(node));

        /// <summary>
        /// The normalised path below the root, or the root's own name. An HLA 1.3 OMT may leave the
        /// root out, and its Vessel is still the HLAobjectRoot.Vessel of an IEEE 1516 FOM.
        /// </summary>
        private string ClassKey(string qualifiedName) {
            var key = OmtNormalizer.NormalizeQualifiedName(qualifiedName, _o)?.Trim() ?? string.Empty;
            var root = (_kind == ClassKind.Object ? OmtNormalizer.ObjectRootName : OmtNormalizer.InteractionRootName) + ".";

            return key.StartsWith(root, StringComparison.Ordinal) ? key[root.Length..] : key;
        }

        /// <summary>
        /// Normalised local name, used to match attributes — which is also what folds
        /// <c>privilegeToDelete</c> onto <c>HLAprivilegeToDeleteObject</c>.
        /// </summary>
        private string MemberKey(FomNode node) =>
            OmtNormalizer.NormalizeName(RawName(node), _o)?.Trim() ?? string.Empty;

        /// <summary>
        /// Names a side: the model name, else the file name, else the generic label. The model name
        /// leads because that is what the author called the FOM; the path is only where it happens to
        /// sit on this machine.
        /// </summary>
        private static string Label(FomDocument document, string fallback) {
            var name = document.Identification.Name;
            if (!string.IsNullOrWhiteSpace(name)) return name.Trim();

            var path = document.SourcePath;
            if (!string.IsNullOrWhiteSpace(path)) {
                var file = Path.GetFileName(path);
                if (!string.IsNullOrWhiteSpace(file)) return file;
            }

            return fallback;
        }
    }
}
