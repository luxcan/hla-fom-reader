using System;
using System.Globalization;
using System.IO;
using System.Linq;
using HLAFomReader.Core.Comparison;
using HLAFomReader.Core.Registry;
using HLAFomReader.Core.Reporting;
using Lxn.Hla.Fom.Model;
using Microsoft.Data.Sqlite;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// What the user says about a layout the files leave open: where it applies, how long it lasts, and
/// that a sheet read later says it came from a person.
/// </summary>
public sealed class LayoutConfirmationTests : IDisposable {
    private static readonly DateTime s_when = new(2026, 12, 26, 4, 0, 0, DateTimeKind.Utc);

    private readonly string _folder = Directory.CreateTempSubdirectory("hlafomreader-confirm-").FullName;
    private readonly SqliteFomRepository _repository;

    public LayoutConfirmationTests() => _repository = new SqliteFomRepository(Path.Combine(_folder, "registry.db"));

    public void Dispose() {
        _repository.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    // ---- where an answer applies ---------------------------------------------------------------

    [Theory]
    [InlineData(true, AttributeMapStatus.Same)]
    [InlineData(false, AttributeMapStatus.DataTypeChanged)]
    public void AnAnswerSettlesEveryMemberWithTheSameTwoTypes(bool isSame, AttributeMapStatus expected) {
        var (left, right) = (Fom("Kind"), Fom("Kind", "HLAinteger32BE"));
        var open = Row(left, right, "Craft", "Hull");
        Assert.Equal(AttributeMapStatus.Unconfirmed, open.Status);

        var answer = new LayoutConfirmation(open.OpenPair!, isSame, s_when);

        foreach (var (name, member) in new[] { ("Craft", "Hull"), ("Craft", "Mast"), ("Barge", "Tow") }) {
            var row = Row(left, right, name, member, answer);
            Assert.Equal(expected, row.Status);
            Assert.Equal(answer, row.Confirmation);
            Assert.Equal(open.OpenPair, row.OpenPair);
        }

        // Another open type is still open.
        Assert.Equal(AttributeMapStatus.Unconfirmed, Row(left, right, "Craft", "Other", answer).Status);
    }

    [Fact]
    public void TheClassListCountsTheAnswer() {
        var (left, right) = (Fom("Kind"), Fom("Kind", "HLAinteger32BE"));
        var pair = Row(left, right, "Craft", "Hull").OpenPair!;

        Assert.Equal(3, Count());
        Assert.Equal(1, Count(new LayoutConfirmation(pair, true, s_when)));
        Assert.Equal(3, Count(new LayoutConfirmation(pair, false, s_when)));

        int Count(params LayoutConfirmation[] answers) =>
            AttributeMapper.ListPairs(left, right, confirmations: answers).Single(p => p.LeftName == "Craft").ToCheckCount;
    }

    /// <summary>An answer about one definition says nothing about another that took its name.</summary>
    [Fact]
    public void ATypeDefinedDifferentlyIsOpenAgain() {
        var left = Fom("Kind");
        var answer = new LayoutConfirmation(Row(left, Fom("Kind", "HLAinteger32BE"), "Craft", "Hull").OpenPair!, true, s_when);

        var row = Row(left, Fom("Kind", "HLAoctet"), "Craft", "Hull", answer);

        Assert.Equal(AttributeMapStatus.Unconfirmed, row.Status);
        Assert.Null(row.Confirmation);
    }

    /// <summary>Without a type there is only the member to go by, so the answer goes no further than it.</summary>
    [Fact]
    public void WithoutATypeAnAnswerCoversThatMemberOnly() {
        var (left, right) = (Fom(null), Fom("Kind", "HLAinteger32BE"));
        var answer = new LayoutConfirmation(Row(left, right, "Craft", "Hull").OpenPair!, true, s_when);

        Assert.Equal("Object:Hull", answer.Pair.Member);
        Assert.NotEqual(AttributeMapStatus.Unconfirmed, Row(left, right, "Craft", "Hull", answer).Status);
        Assert.Equal(AttributeMapStatus.Unconfirmed, Row(left, right, "Craft", "Mast", answer).Status);
    }

    /// <summary>"none" is one more way of giving no type, not a type that many members share.</summary>
    [Fact]
    public void ATypeWrittenAsNoneIsNoType() {
        var (left, right) = (Fom("none"), Fom("Kind", "HLAinteger32BE"));
        var answer = new LayoutConfirmation(Row(left, right, "Craft", "Hull").OpenPair!, true, s_when);

        Assert.Equal(AttributeMapStatus.Unconfirmed, Row(left, right, "Craft", "Mast", answer).Status);
    }

    /// <summary>A FOM may spell a type two ways, and then it does not matter which is read first.</summary>
    [Fact]
    public void ATypeSpeltInAnotherCaseIsTheSameType() {
        var (left, right) = (Fom("Kind", lastType: "KIND"), Fom("Kind", "HLAinteger32BE"));
        var answer = new LayoutConfirmation(Row(left, right, "Barge", "Tow").OpenPair!, true, s_when);

        Assert.NotNull(Row(left, right, "Craft", "Hull", answer).Confirmation);
        Assert.All(AttributeMapper.ListPairs(left, right, confirmations: new[] { answer }).Where(p => p.LeftName == "Barge"),
            p => Assert.Equal(0, p.ToCheckCount));

        var (a, b) = (Register("a.xml"), Register("b.xml"));
        _repository.SaveConfirmation(a, b, answer);
        _repository.RemoveConfirmation(a, b, Row(left, right, "Craft", "Hull").OpenPair!);
        Assert.Empty(_repository.ListConfirmations(a, b));
    }

    /// <summary>What an enumeration is stored as can be named without being defined, and still be changed.</summary>
    [Fact]
    public void AnUndefinedRepresentationIsPartOfTheDefinition() {
        var right = Fom("Kind", "HLAinteger32BE");
        var answer = new LayoutConfirmation(Row(Fom("Kind", "VendorShort"), right, "Craft", "Hull").OpenPair!, true, s_when);

        Assert.NotNull(Row(Fom("Kind", "VendorShort"), right, "Craft", "Hull", answer).Confirmation);
        Assert.Null(Row(Fom("Kind", "VendorLong"), right, "Craft", "Hull", answer).Confirmation);
    }

    [Fact]
    public void AnAttributeWithoutATypeSaysNothingAboutAParameterOfThatName() {
        var pair = LayoutPairKey.Of(ClassKind.Object, "State", null, null, null, null);

        Assert.Equal(pair, LayoutPairKey.Of(ClassKind.Object, "State", "NA", null, null, null));
        Assert.NotEqual(pair, LayoutPairKey.Of(ClassKind.Interaction, "State", null, null, null, null));
    }

    [Fact]
    public void TheFilesOwnAnswerIsNeverOverruled() {
        var (left, right) = (Fom("Kind", "HLAoctet"), Fom("Kind", "HLAinteger32BE"));
        var row = Row(left, right, "Craft", "Hull");

        Assert.Equal(AttributeMapStatus.DataTypeChanged, row.Status);
        Assert.Null(row.OpenPair);
    }

    [Fact]
    public void TheSheetSaysTheResultWasGivenByHand() {
        var (left, right) = (Fom("Kind"), Fom("Kind", "HLAinteger32BE"));
        var answer = new LayoutConfirmation(Row(left, right, "Craft", "Hull").OpenPair!, true, s_when);
        var map = AttributeMapper.BuildForClasses(left, right, "Craft", "Craft", confirmations: new[] { answer });

        var note = AttributePairExporter.Build(map, map.Rows, left, right).Rows.First(r => r.AttributeName == "Hull").Note;

        Assert.Equal(
            $"Marked as the same by hand on {s_when.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)}. "
            + "The files do not say enough to compare it.", note);
    }

    // ---- how long it lasts ---------------------------------------------------------------------

    [Fact]
    public void AnAnswerIsKeptWhicheverWayRoundTheTwoAreCompared() {
        var (a, b) = (Register("a.xml"), Register("b.xml"));
        var answer = Answer("A type", "B type", isSame: true);

        _repository.SaveConfirmation(a, b, answer);

        Assert.Equal(answer, Assert.Single(_repository.ListConfirmations(a, b)));
        Assert.Equal(answer with { Pair = answer.Pair.Swapped }, Assert.Single(_repository.ListConfirmations(b, a)));

        // Changing it from the other side replaces it, and so does taking it back.
        _repository.SaveConfirmation(b, a, new LayoutConfirmation(answer.Pair.Swapped, false, s_when));
        Assert.False(Assert.Single(_repository.ListConfirmations(a, b)).IsSame);

        _repository.RemoveConfirmation(b, a, answer.Pair.Swapped);
        Assert.Empty(_repository.ListConfirmations(a, b));
    }

    [Fact]
    public void ReadingEitherFileAgainKeepsTheAnswers() {
        var (a, b) = (Register("a.xml"), Register("b.xml"));
        var answer = Answer("A type", "B type", isSame: true);
        _repository.SaveConfirmation(a, b, answer);

        var (a2, b2) = (Register("a.xml"), Register("b.xml"));

        Assert.NotEqual((a, b), (a2, b2));
        Assert.Equal(answer, Assert.Single(_repository.ListConfirmations(a2, b2)));
        Assert.Equal(2, _repository.ListEntries().Count);
        Assert.NotEmpty(_repository.LoadDocument(a2).AllObjectClasses());
    }

    [Fact]
    public void AnswersBelongToOnePairAndGoWithAnUnregisteredFom() {
        var (a, b, c) = (Register("a.xml"), Register("b.xml"), Register("c.xml"));
        _repository.SaveConfirmation(a, b, Answer("A type", "B type", isSame: true));

        Assert.Empty(_repository.ListConfirmations(a, c));

        _repository.Delete(b);
        Assert.Empty(_repository.ListConfirmations(a, Register("b.xml")));
    }

    // ---- made-up FOMs --------------------------------------------------------------------------

    private static LayoutConfirmation Answer(string left, string right, bool isSame) =>
        new(new LayoutPairKey("", left, right, "1", "2"), isSame, s_when);

    private long Register(string fileName) =>
        _repository.Register(Fom("Kind"), fileName, Path.Combine(_folder, fileName)).Id;

    private static AttributeMapRow Row(
        FomDocument left, FomDocument right, string className, string member, params LayoutConfirmation[] answers) =>
        AttributeMapper.BuildForClasses(left, right, className, className, confirmations: answers)
            .Rows.Single(r => r.AttributeName == member);

    /// <summary>An enumeration with no representation has no stated size, so it cannot be compared.</summary>
    private static FomDocument Fom(string? type, string? representation = null, string? lastType = null) {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);
        builder.AddDataType(new EnumeratedDataType("Kind", representation));
        builder.AddDataType(new EnumeratedDataType("OtherKind", representation));
        builder.AddObjectClass(new FomObjectClass("Craft", attributes: new[] {
            new FomAttribute("Hull", type), new FomAttribute("Mast", type), new FomAttribute("Other", "OtherKind"),
        }));
        builder.AddObjectClass(new FomObjectClass("Barge", attributes: new[] { new FomAttribute("Tow", lastType ?? type) }));
        return builder.Build();
    }
}
