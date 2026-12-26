using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HLAFomReader.Core;
using HLAFomReader.Core.Comparison;
using Lxn.Hla.Fom.Model;

namespace HLAFomReader.App.ViewModels;

/// <summary>
/// Reads one FOM into the lists and pages the Explore screen shows, in plain words.
/// </summary>
public sealed class ExplorerCatalog {
    private const string Nothing = "–";
    private const int FieldsShown = 10;
    private const int UsersShown = 5;

    private readonly FomDocument _document;
    private readonly DataTypeResolver _resolver;
    private readonly ComparisonOptions _spelling = new();

    /// <summary>This FOM's own types, found whatever the capitals, as <see cref="DataTypeResolver"/> does.</summary>
    private readonly Dictionary<string, ExplorerItem> _typesByName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What uses each type, by type name.</summary>
    private readonly Lazy<ILookup<string, TypeUser>> _usersOf;

    public ExplorerCatalog(FomDocument document) {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _resolver = new DataTypeResolver(document);
        _usersOf = new Lazy<ILookup<string, TypeUser>>(() =>
            ReadUses().ToLookup(use => use.Type, use => use.User, StringComparer.OrdinalIgnoreCase));

        var types = document.DataTypes.AllDataTypes()
            .OrderBy(type => type.Name, StringComparer.OrdinalIgnoreCase)
            .Select(type => new ExplorerItem(type.Name, type.Name, BadgeFor(type), 0, MemberNames(type), () => OpenType(type)))
            .ToList();
        foreach (var item in types) _typesByName.TryAdd(item.Name, item);

        Items = new Dictionary<ExplorerKind, IReadOnlyList<ExplorerItem>> {
            [ExplorerKind.ObjectClasses] = InTreeOrder(document.AllObjectClasses())
                .Select(c => ClassItem(c, c.EffectiveAttributes().Count,
                    c.Attributes.SelectMany(a => Names(a.Name, a.DataType)), () => OpenClass(c)))
                .ToList(),
            [ExplorerKind.Interactions] = InTreeOrder(document.AllInteractionClasses())
                .Select(c => ClassItem(c, c.EffectiveParameters().Count,
                    c.Parameters.SelectMany(p => Names(p.Name, p.DataType)), () => OpenInteraction(c)))
                .ToList(),
            [ExplorerKind.DataTypes] = types,
            [ExplorerKind.Other] = ReadOtherTables().ToList(),
        };
    }

    /// <summary>Every item of the four lists, in the order they are shown.</summary>
    public IReadOnlyDictionary<ExplorerKind, IReadOnlyList<ExplorerItem>> Items { get; }

    /// <summary>The type called <paramref name="name"/>, or null when this FOM does not define it.</summary>
    public ExplorerItem? FindType(string? name) =>
        name is null ? null : _typesByName.GetValueOrDefault(name.Trim());

    // ---- classes and interactions --------------------------------------------------------------

    /// <summary>Parents before their children, and siblings by name.</summary>
    private static IEnumerable<T> InTreeOrder<T>(IEnumerable<T> classes) where T : FomNode =>
        // A dot has to sort before anything a name can hold, or A.B would land after A-1.
        classes.OrderBy(c => c.QualifiedName.Replace('.', '\u0001'), StringComparer.OrdinalIgnoreCase);

    private static ExplorerItem ClassItem(FomNode node, int members, IEnumerable<string> searchable, Func<ExplorerPage> open) =>
        new(node.QualifiedName, node.Name, members.ToString(CultureInfo.CurrentCulture),
            node.QualifiedName.Count(c => c == '.'), searchable.ToList(), open);

    private ExplorerPage OpenClass(FomObjectClass objectClass) {
        var rows = OwnFirst(
            objectClass.EffectiveAttributes().Select(e => (Owner: (FomNode)e.DeclaredBy, Member: e.Attribute)), objectClass,
            (attribute, group, owner) => MemberRow(attribute, attribute.DataType, attribute.Cardinality, group, new[] {
                Fact("Declared In", owner),
                Fact("Sent", SayText(attribute.UpdateType)),
                Fact("Update Condition", attribute.UpdateCondition),
                Fact("Ownership", Say(OmtNormalizer.NormalizeOwnership(attribute.Ownership))),
                Fact("Sharing", Say(OmtNormalizer.NormalizeSharing(attribute.Sharing))),
                Fact("Delivery", Say(OmtNormalizer.NormalizeTransportation(attribute.Transportation, _spelling))),
                Fact("Order", Say(OmtNormalizer.NormalizeOrder(attribute.Order, _spelling))),
                Fact("Dimensions", string.Join(", ", attribute.Dimensions)),
                Fact("Routing Space", attribute.RoutingSpace),
            }, attribute.Units, attribute.Resolution, attribute.Accuracy, attribute.AccuracyCondition, objectClass));

        return new ExplorerPage(rows) {
            Title = objectClass.Name,
            FullName = objectClass.QualifiedName,
            Summary = CountMembers(rows.Count, objectClass.Attributes.Count, "attribute"),
            About = Clean(objectClass.Semantics),
            Settings = SaySettings(("Sharing", Say(OmtNormalizer.NormalizeSharing(objectClass.Sharing))),
                ("Notes", objectClass.Notes)),
            NameHeading = "Attribute",
        };
    }

    private ExplorerPage OpenInteraction(FomInteractionClass interaction) {
        var rows = OwnFirst(
            interaction.EffectiveParameters().Select(e => (Owner: (FomNode)e.DeclaredBy, Member: e.Parameter)), interaction,
            (parameter, group, owner) => MemberRow(parameter, parameter.DataType, parameter.Cardinality, group,
                new[] { Fact("Declared In", owner) },
                parameter.Units, parameter.Resolution, parameter.Accuracy, parameter.AccuracyCondition, interaction));

        return new ExplorerPage(rows) {
            Title = interaction.Name,
            FullName = interaction.QualifiedName,
            Summary = CountMembers(rows.Count, interaction.Parameters.Count, "parameter"),
            About = Clean(interaction.Semantics),
            Settings = SaySettings(
                ("Sharing", Say(OmtNormalizer.NormalizeSharing(interaction.Sharing))),
                ("Delivery", Say(OmtNormalizer.NormalizeTransportation(interaction.Transportation, _spelling))),
                ("Order", Say(OmtNormalizer.NormalizeOrder(interaction.Order, _spelling))),
                ("Dimensions", string.Join(", ", interaction.Dimensions)),
                ("Routing Space", interaction.RoutingSpace),
                ("Notes", interaction.Notes)),
            NameHeading = "Parameter",
        };
    }

    /// <summary>What the class declares itself, then what it inherits, nearest parent first.</summary>
    private static List<ExplorerRow> OwnFirst<T>(
        IEnumerable<(FomNode Owner, T Member)> members, FomNode opened, Func<T, ExplorerGroup, string, ExplorerRow> toRow) {
        var owners = members.GroupBy(m => m.Owner, m => m.Member, ReferenceEqualityComparer.Instance).Reverse().ToList();
        var repeated = owners.GroupBy(o => ((FomNode)o.Key!).Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();

        return owners.SelectMany(group => {
            var owner = (FomNode)group.Key!;
            var name = repeated.Contains(owner.Name) ? owner.QualifiedName : owner.Name;
            var title = ReferenceEquals(owner, opened) ? "Declared Here" : $"From {name}";
            var heading = new ExplorerGroup($"{title} ({group.Count()})");

            return group.Select(member => toRow(member, heading, name));
        }).ToList();
    }

    private static string CountMembers(int total, int own, string noun) {
        if (total == 0) return $"No {noun}s.";

        var counted = CountText.Of(total, noun, noun + "s");
        var all = total == 1 ? "" : "all ";

        return own == 0 ? $"{counted}, {all}inherited."
            : own >= total ? $"{counted}, {all}declared here."
            : $"{counted}, {own} declared here and {total - own} inherited.";
    }

    private ExplorerRow MemberRow(
        FomNode member, string? dataType, FomCardinality count, ExplorerGroup group, IEnumerable<DetailFact> facts,
        string? units, string? resolution, string? accuracy, string? accuracyCondition, FomNode opened) {
        return TypedRow(member.Name, dataType, member.Semantics, group, () => DescribeTyped(member, dataType, facts
            .Append(Fact("How Many", count.Text))
            .Concat(Measures(units, resolution, accuracy, accuracyCondition))
            .Append(Fact("Notes", member.Notes))
            .Append(Fact("Full Name", $"{opened.QualifiedName}.{member.Name}"))));
    }

    // ---- data types ----------------------------------------------------------------------------

    private static string BadgeFor(FomDataType type) => type switch {
        BasicDataType => "Basic",
        SimpleDataType => "Simple",
        EnumeratedDataType => "Enum",
        ArrayDataType => "Array",
        FixedRecordDataType => "Record",
        VariantRecordDataType => "Variant",
        _ => "",
    };

    private static IReadOnlyList<string> MemberNames(FomDataType type) => type switch {
        EnumeratedDataType enumeration => enumeration.Enumerators.Select(e => e.Name).ToList(),
        FixedRecordDataType record => record.Fields.SelectMany(f => Names(f.Name, f.DataType)).ToList(),
        VariantRecordDataType variant => variant.Alternatives.SelectMany(a => Names(a.Name, a.Enumerator, a.DataType))
            .Concat(Names(variant.Discriminant, variant.DataType)).ToList(),
        _ => Array.Empty<string>(),
    };

    private ExplorerPage OpenType(FomDataType type) {
        var (rows, summary, nameHeading, valueHeading, textHeading, empty) = type switch {
            EnumeratedDataType enumeration => (ReadValues(enumeration),
                $"Enumeration with {CountText.Of(enumeration.Enumerators.Count, "value", "values")}.",
                "Name", "Value", "Description", ""),
            FixedRecordDataType record => (ReadFields(record),
                $"Record with {CountText.Of(record.Fields.Count, "field", "fields")}.", "Field", "Type", "Size", ""),
            VariantRecordDataType variant => (ReadChoices(variant),
                $"Variant record with {CountText.Of(variant.Alternatives.Count, "choice", "choices")}.", "Choice", "Type", "Size", ""),
            ArrayDataType array => (new List<ExplorerRow>(),
                Clean(array.DataType).Length == 0 ? "Array." : $"Array of {array.DataType}.", "", "", "",
                "An array has no fields of its own. Open its item type to see what each item holds."),
            BasicDataType => (new List<ExplorerRow>(), "Basic type.", "", "", "", "This type holds a single value."),
            _ => (new List<ExplorerRow>(), "Simple type.", "", "", "", "This type holds a single value."),
        };

        return new ExplorerPage(rows, DescribeType(type)) {
            Title = type.Name,
            FullName = type.Name,
            Summary = summary,
            About = Clean(type.Semantics),
            NameHeading = nameHeading,
            ValueHeading = valueHeading,
            TextHeading = textHeading,
            EmptyText = empty,
        };
    }

    private List<ExplorerRow> ReadFields(FixedRecordDataType record) {
        var group = new ExplorerGroup("Fields");
        return record.Fields.Select(field => TypedRow(field.Name, field.DataType, SizeOf(field.DataType, field.Cardinality), group, () => DescribeTyped(field, field.DataType,
            Measures(field.Units, field.Resolution, field.Accuracy, field.AccuracyCondition)
                .Prepend(Fact("How Many", field.Cardinality.Text))
                .Append(Fact("Notes", field.Notes))))).ToList();
    }

    private List<ExplorerRow> ReadChoices(VariantRecordDataType variant) {
        var group = new ExplorerGroup("Choices");
        return variant.Alternatives.Select(choice => TypedRow(choice.Name, choice.DataType, SizeOf(choice.DataType, default), group, () => DescribeTyped(choice, choice.DataType,
            // As it is: a value can be called NA, which elsewhere means there is nothing to say.
            new[] { new DetailFact("Sent When", choice.Enumerator?.Trim() ?? ""), Fact("Notes", choice.Notes) }))).ToList();
    }

    private static List<ExplorerRow> ReadValues(EnumeratedDataType enumeration) {
        var group = new ExplorerGroup("Values");
        return enumeration.Enumerators.Select(e => {
            // An HLA 1.3 AutoSequence position the library worked out, not a value the file states.
            var value = e.HasComputedValues ? $"{e.Values} (computed)" : e.Values;
            var text = Clean(e.Semantics);

            return new ExplorerRow(e.Name, OrNothing(value), OrNothing(text), group, null, () => new ExplorerDetail {
                Name = e.Name,
                Text = text,
                Facts = Given(new[] { Fact("Value", value), Fact("Notes", e.Notes) }),
            });
        }).ToList();
    }

    private string SizeOf(string? dataType, FomCardinality count) =>
        Clean(dataType).Length == 0 ? "" : LayoutText.Capitalise(LayoutText.Size(_resolver.Resolve(dataType, count)));

    /// <summary>What the panel says about a type itself.</summary>
    private ExplorerDetail DescribeType(FomDataType type) {
        var layout = _resolver.Resolve(type);

        var (madeOf, role) = type switch {
            ArrayDataType array => (array.DataType, "Each item in the array"),
            EnumeratedDataType enumeration => (enumeration.Representation, "How each value is stored"),
            VariantRecordDataType variant => (variant.DataType, "Decides which choice is sent"),
            SimpleDataType stored => (stored.Representation, "How it is stored"),
            _ => (null, ""),
        };

        var users = _usersOf.Value[type.Name].DistinctBy(user => user.FullName).Where(user => user.FullName != type.Name)
            .Select(user => user.Name).ToList();
        var basic = type as BasicDataType;
        var simple = type as SimpleDataType;
        var encoding = type switch {
            BasicDataType b => b.Encoding,
            ArrayDataType a => a.Encoding,
            FixedRecordDataType r => r.Encoding,
            VariantRecordDataType v => v.Encoding,
            _ => null,
        };

        // A size the reader cannot turn into bits is still what the file says.
        var size = type is FixedRecordDataType or VariantRecordDataType ? ""
            : basic is not null && layout.Bits is null && Clean(basic.Size).Length > 0 ? basic.Size
            : LayoutText.Capitalise(LayoutText.Size(layout));

        return new ExplorerDetail {
            Name = "About This Type",
            Type = Clean(madeOf) is { Length: > 0 } made ? made : null,
            TypeLink = FindType(madeOf)?.Name,
            TypeAbout = role,
            Facts = Given(new[] {
                Fact("Size", size),
                Fact("Range", type is EnumeratedDataType ? "" : LayoutText.Range(layout)),
                Fact("Holds", basic?.Interpretation),
                Fact("Array Length", (type as ArrayDataType)?.Cardinality is { } count
                    ? count.Kind == FomCardinalityKind.Dynamic ? "Any" : count.Text : ""),
                Fact("Chosen By", (type as VariantRecordDataType)?.Discriminant),
            }.Concat(Measures(simple?.Units, simple?.Resolution, simple?.Accuracy, null)).Concat(new[] {
                Fact("Byte Order", ByteOrderOf(basic, layout)),
                Fact("Encoding", encoding),
                Fact("Include", (type as FixedRecordDataType)?.Include),
                Fact("Notes", type.Notes),
                Fact("Used By", users.Count == 0 ? "Nothing in this FOM"
                    : string.Join(", ", users.Take(UsersShown))
                      + (users.Count > UsersShown ? $" and {users.Count - UsersShown} more" : "")),
            })),
        };
    }

    /// <summary>As the file words it when it is not one of the two orders, such as "Middle".</summary>
    private static string ByteOrderOf(BasicDataType? basic, DataTypeSignature layout) =>
        LayoutText.ByteOrder(layout) is { Length: > 0 } order ? order
        : layout.Endian is null ? Clean(basic?.Endian) : "";

    /// <summary>Something that uses a type: how to call it, and what tells it apart from a namesake.</summary>
    private sealed record TypeUser(string Name, string FullName);

    /// <summary>Every place a type is named.</summary>
    private IEnumerable<(string Type, TypeUser User)> ReadUses() {
        var uses = _document.AllObjectClasses().SelectMany(c => c.Attributes.Select(a => (a.DataType, new TypeUser($"{c.Name}.{a.Name}", $"{c.QualifiedName}.{a.Name}"))))
            .Concat(_document.AllInteractionClasses().SelectMany(c => c.Parameters.Select(p => (p.DataType, new TypeUser($"{c.Name}.{p.Name}", $"{c.QualifiedName}.{p.Name}")))))
            .Concat(_document.DataTypes.AllDataTypes().SelectMany(type => PartsOf(type).Select(part => (part, new TypeUser(type.Name, type.Name)))))
            .Concat(_document.Dimensions.Select(d => (d.DataType, Other("Dimension", d))))
            .Concat(_document.Synchronizations.Select(s => (s.DataType, Other("Synchronization", s))))
            .Concat(_document.Tags.Select(t => (t.DataType, Other("Tag", t))))
            .Append((_document.Time.TimeStampDataType, new TypeUser("Time Stamp", "Time: Time Stamp")))
            .Append((_document.Time.LookaheadDataType, new TypeUser("Lookahead", "Time: Lookahead")));

        foreach (var (type, user) in uses)
            if (!string.IsNullOrWhiteSpace(type)) yield return (type.Trim(), user);

        static TypeUser Other(string kind, FomNode node) => new(node.Name, $"{kind}: {node.Name}");
    }

    private static IEnumerable<string?> PartsOf(FomDataType type) => type switch {
        SimpleDataType simple => new[] { simple.Representation },
        EnumeratedDataType enumeration => new[] { enumeration.Representation },
        ArrayDataType array => new[] { array.DataType },
        FixedRecordDataType record => record.Fields.Select(f => f.DataType),
        VariantRecordDataType variant => variant.Alternatives.Select(a => a.DataType).Prepend(variant.DataType),
        _ => Array.Empty<string?>(),
    };

    // ---- the smaller tables --------------------------------------------------------------------

    private IEnumerable<ExplorerItem> ReadOtherTables() {
        var tables = new[] {
            Table("Dimensions", "Type", _document.Dimensions, d => d.DataType, d => d.Semantics, d => new[] {
                Fact("Upper Bound", d.UpperBound), Fact("Normalization", d.Normalization), Fact("Value", d.Value),
            }),
            Table("Routing Spaces", "Dimensions", _document.RoutingSpaces, s => string.Join(", ", s.Dimensions), s => s.Semantics),
            Table("Transportations", "Reliable", _document.Transportations, t => t.Reliable, t => t.Semantics),
            Table("Synchronizations", "Type", _document.Synchronizations, s => s.DataType, s => s.Semantics,
                s => new[] { Fact("Capability", s.Capability) }),
            Table("Update Rates", "Rate", _document.UpdateRates, u => u.Rate, u => u.Semantics),
            Table("Switches", "Enabled", _document.Switches, s => s.IsEnabled, s => s.Semantics,
                s => new[] { Fact("Resign Switch", s.ResignSwitch) }),
            Table("Tags", "Type", _document.Tags, t => t.DataType, t => t.Semantics),
            Table("Notes", "", _document.Notes, _ => null, n => n.Text ?? n.Semantics, n => new[] {
                Fact("Label", n.Label == n.Name ? null : n.Label),
                Fact("Description", n.Text is null ? null : n.Semantics),
            }),
            TimeTable(),
        };

        return tables.OfType<ExplorerItem>();
    }

    /// <summary>One table as a list entry, or null when the FOM leaves it empty.</summary>
    /// <param name="valueHeading">The heading over what <paramref name="value"/> reads.</param>
    private ExplorerItem? Table<T>(
        string title, string valueHeading, IReadOnlyCollection<T> entries,
        Func<T, string?> value, Func<T, string?> text, Func<T, DetailFact[]>? facts = null) where T : FomNode {
        var group = new ExplorerGroup(title);

        return Table(title, valueHeading, entries.Select(entry => valueHeading == "Type"
            ? TypedRow(entry.Name, value(entry), text(entry), group, () => DescribeTyped(entry, value(entry), OwnFacts(entry)))
            : new ExplorerRow(entry.Name, valueHeading.Length == 0 ? "" : OrNothing(value(entry)), OrNothing(text(entry)), group, null,
                () => new ExplorerDetail {
                    Name = entry.Name,
                    Text = Clean(text(entry)),
                    Facts = Given(OwnFacts(entry).Prepend(Fact(valueHeading, value(entry)))),
                })).ToList());

        IEnumerable<DetailFact> OwnFacts(T entry) =>
            (facts?.Invoke(entry) ?? Array.Empty<DetailFact>()).Append(Fact("Notes", entry.Notes));
    }

    private static ExplorerItem? Table(string title, string valueHeading, List<ExplorerRow> rows) => rows.Count == 0
        ? null
        : new ExplorerItem(title, title, rows.Count.ToString(CultureInfo.CurrentCulture), 0,
            rows.SelectMany(r => new[] { r.Name, r.Value, r.Text }).ToList(),
            () => new ExplorerPage(rows) {
                Title = title,
                FullName = title,
                Summary = $"{rows.Count} in this FOM.",
                ValueHeading = valueHeading,
            });

    private ExplorerItem? TimeTable() {
        var time = _document.Time;
        var group = new ExplorerGroup("Time");

        return Table("Time", "Type", new[] {
            (Name: "Time Stamp", Type: time.TimeStampDataType, Text: time.TimeStampSemantics),
            (Name: "Lookahead", Type: time.LookaheadDataType, Text: time.LookaheadSemantics),
        }
            .Where(t => !string.IsNullOrWhiteSpace(t.Type) || !string.IsNullOrWhiteSpace(t.Text))
            .Select(t => TypedRow(t.Name, t.Type, t.Text, group, () => DescribeTyped(t.Name, t.Text, t.Type, Array.Empty<DetailFact>())))
            .ToList());
    }

    // ---- the panel -----------------------------------------------------------------------------

    private ExplorerDetail DescribeTyped(FomNode node, string? dataType, IEnumerable<DetailFact> facts) =>
        DescribeTyped(node.Name, node.Semantics, dataType, facts);

    /// <summary>Something that holds a data type: what the type is, what is in it, and the rest of the facts.</summary>
    private ExplorerDetail DescribeTyped(string name, string? text, string? dataType, IEnumerable<DetailFact> facts) {
        var typeName = Clean(dataType);
        if (typeName.Length == 0) return new ExplorerDetail { Name = name, Text = Clean(text), Facts = Given(facts) };

        var type = _resolver.Explain(typeName);
        var layout = _resolver.Resolve(typeName);

        // An array is only as clear as what it repeats, so its items' fields are the ones listed.
        var holder = type.Table == DataTypeTable.Array && type.Members is [{ Type: { HasMembers: true } element }] ? element : type;
        var fields = holder.Members
            .Where(m => m.Role is DataTypeMemberRole.Field or DataTypeMemberRole.Alternative or DataTypeMemberRole.Enumerator)
            .ToList();
        var hidden = fields.Count - FieldsShown;

        return new ExplorerDetail {
            Name = name,
            Text = Clean(text),
            Type = typeName,
            TypeLink = FindType(typeName)?.Name,
            TypeAbout = DescribeKind(type, layout),
            Fields = fields.Take(FieldsShown)
                .Select(m => new DetailFact(m.Name, m.Role == DataTypeMemberRole.Enumerator
                    ? LayoutText.Value(m) : LayoutText.Capitalise(LayoutText.Size(m.Layout))))
                .ToList(),
            More = hidden > 0 ? $"and {hidden} more" : "",
            Facts = Given(new[] {
                Fact("Range", type.Table == DataTypeTable.Enumerated ? "" : LayoutText.Range(layout)),
                Fact("Byte Order", LayoutText.ByteOrder(layout)),
            }.Concat(MergeMeasures(facts.ToList(), type))),
        };
    }

    /// <summary>Adds the units and accuracy the type states where the member itself states none.</summary>
    private static IEnumerable<DetailFact> MergeMeasures(IReadOnlyList<DetailFact> facts, DataTypeDetail type) {
        var stated = facts.Where(f => f.Value.Length > 0).Select(f => f.Label).ToHashSet(StringComparer.Ordinal);
        return Measures(type.Units, type.Resolution, type.Accuracy, null).Where(f => !stated.Contains(f.Label)).Concat(facts);
    }

    private string DescribeKind(DataTypeDetail type, DataTypeSignature layout) {
        var source = type.IsFromStandardMim ? "defined by the HLA standard"
            : type.Table == DataTypeTable.Primitive ? "HLA 1.3 basic type"
            : LayoutText.Kind(type);

        // The kind already says record or array; only a size adds to it.
        var size = layout.IsResolved ? LayoutText.Size(layout) : "";
        return LayoutText.Capitalise(size.Length == 0 || size == source ? source : $"{source}, {size}");
    }

    private ExplorerRow TypedRow(string name, string? dataType, string? text, ExplorerGroup group, Func<ExplorerDetail> describe) =>
        new(name, OrNothing(dataType), OrNothing(text), group, FindType(dataType)?.Name, describe);

    // ---- words ---------------------------------------------------------------------------------

    private static DetailFact Fact(string label, string? value) => new(label, Clean(value));

    private static IEnumerable<DetailFact> Measures(string? units, string? resolution, string? accuracy, string? condition) => new[] {
        Fact("Units", units), Fact("Resolution", resolution), Fact("Accuracy", accuracy), Fact("Accuracy Condition", condition),
    };

    private static IReadOnlyList<DetailFact> Given(IEnumerable<DetailFact> facts) => facts.Where(f => f.Value.Length > 0).ToList();

    /// <summary>The text on one line, or empty when the file leaves it out or says it does not apply.</summary>
    private static string Clean(string? text) {
        var line = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return OmtNormalizer.IsNotApplicable(line) ? "" : line;
    }

    private static string OrNothing(string? text) => Clean(text) is { Length: > 0 } given ? given : Nothing;

    private static string SayText(string? value) => Say(Clean(value));

    private static string Say(string? value) => string.IsNullOrWhiteSpace(value) ? "" : CompareWording.Say(value);

    private static IEnumerable<string> Names(params string?[] names) => names.OfType<string>();

    private static string SaySettings(params (string Label, string? Value)[] settings) =>
        string.Join(" ", settings
            .Select(s => (s.Label, Value: Clean(s.Value)))
            .Where(s => s.Value.Length > 0)
            .Select(s => $"{s.Label}: {s.Value}."));
}
