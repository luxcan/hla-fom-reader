using System;
using System.IO;
using System.Linq;
using HLAFomReader.Core.Registry;
using Lxn.Hla.Fom.Model;
using Microsoft.Data.Sqlite;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// What the library reports beyond the OMT tables, stored and read back: every part of a
/// diagnostic, and the HLA 1.3 value description of a record field.
/// </summary>
/// <remarks>
/// Before schema 6 a diagnostic was stored as its severity, message, line and path, and a record
/// field as its name and datatype. A registered entry is what the screens read from, so anything
/// not stored is lost to them the moment the file is registered.
/// </remarks>
public sealed class StoredDetailTests : IDisposable {
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"hlafomreader-detail-{Guid.NewGuid():N}.db");

    [Fact]
    public void EveryPartOfADiagnosticSurvivesStorage() {
        var conflict = new FomDiagnostic(
            DiagnosticSeverity.Warning, FomDiagnosticCategory.ModuleMerge,
            "Object class 'HLAobjectRoot.Vehicle' is defined differently; the first is kept.",
            code: "FOM5001", line: 7, column: 3, path: "objects/objectClass[Vehicle]",
            sourceFile: Path.Combine(Path.GetTempPath(), "fleet-air.xml"),
            subject: "HLAobjectRoot.Vehicle", relatedElements: new[] { "fleet-base.xml", "fleet-air.xml" });

        var appMade = new FomDiagnostic(DiagnosticSeverity.Error, FomDiagnosticCategory.Content, "Made by an application.");

        var document = Register(Document(diagnostics: new[] { conflict, appMade }));

        Assert.Equal(2, document.Diagnostics.Count);

        var stored = document.Diagnostics[0];
        Assert.Equal(conflict.Severity, stored.Severity);
        Assert.Equal(conflict.Category, stored.Category);
        Assert.Equal(conflict.Message, stored.Message);
        Assert.Equal(conflict.Code, stored.Code);
        Assert.Equal(conflict.Line, stored.Line);
        Assert.Equal(conflict.Column, stored.Column);
        Assert.Equal(conflict.Path, stored.Path);
        Assert.Equal(conflict.SourceFile, stored.SourceFile);
        Assert.Equal(conflict.Subject, stored.Subject);
        Assert.Equal(conflict.RelatedElements, stored.RelatedElements);

        // A diagnostic with nothing but a message keeps its category and stays empty elsewhere.
        var bare = document.Diagnostics[1];
        Assert.Equal(FomDiagnosticCategory.Content, bare.Category);
        Assert.Null(bare.Code);
        Assert.Null(bare.SourceFile);
        Assert.Empty(bare.RelatedElements);
    }

    [Fact]
    public void ARecordFieldsValueDescriptionSurvivesStorage() {
        var position = new FixedRecordDataType("Position", "HLAfixedRecord", include: null, fields: new[] {
            new RecordField("Coordinates", "float", cardinality: "3", units: "m", resolution: "0.01",
                accuracy: "0.5", accuracyCondition: "perfect", semantics: "Where it is"),
        });

        var document = Register(Document(dataTypes: new FomDataType[] { position }));

        var field = Assert.Single(Assert.Single(document.DataTypes.FixedRecordDataTypes).Fields);
        Assert.Equal("Coordinates", field.Name);
        Assert.Equal("float", field.DataType);
        Assert.Equal("3", field.Cardinality.Text);
        Assert.Equal("m", field.Units);
        Assert.Equal("0.01", field.Resolution);
        Assert.Equal("0.5", field.Accuracy);
        Assert.Equal("perfect", field.AccuracyCondition);
        Assert.Equal("Where it is", field.Semantics);
    }

    /// <summary>
    /// The category is stored by name, so the library reordering its categories cannot relabel a
    /// stored diagnostic; a number left by an earlier build is not trusted as a category.
    /// </summary>
    [Fact]
    public void ACategoryIsStoredByNameAndAStoredNumberIsNotTrusted() {
        var diagnostic = new FomDiagnostic(DiagnosticSeverity.Warning, FomDiagnosticCategory.Completeness, "Stored by name.");

        long id;
        using (var repository = new SqliteFomRepository(_databasePath))
            id = repository.Register(Document(diagnostics: new[] { diagnostic }), "Fleet", Temp("fleet.xml")).Id;

        Assert.Equal("Completeness", Scalar("SELECT Category FROM Diagnostics;"));

        // 4 was Completeness before the library's reorder and is Loader after it: neither is safe.
        Damage("UPDATE Diagnostics SET Category = 4;");

        using var reopened = new SqliteFomRepository(_databasePath);
        Assert.Equal(FomDiagnosticCategory.Reading, Assert.Single(reopened.LoadDocument(id).Diagnostics).Category);
    }

    /// <summary>
    /// An enumerator value the library computed from an HLA 1.3 AutoSequence is still marked as
    /// computed once stored; a stated value is not.
    /// </summary>
    [Fact]
    public void AComputedEnumeratorValueStaysMarkedAsComputed() {
        var colour = new EnumeratedDataType("Colour", "HLAinteger32BE", enumerators: new[] {
            new EnumeratorValue("Red", "0", hasComputedValues: true),
            new EnumeratorValue("Green", "7"),
        });

        var document = Register(Document(dataTypes: new FomDataType[] { colour }));

        var enumerators = Assert.Single(document.DataTypes.EnumeratedDataTypes).Enumerators;
        Assert.True(enumerators[0].HasComputedValues);
        Assert.Equal("0", enumerators[0].Values);
        Assert.False(enumerators[1].HasComputedValues);
        Assert.Equal("7", enumerators[1].Values);
    }

    /// <summary>
    /// A stored category this build does not know reads back as Reading, and a line or column below
    /// 1 is dropped, rather than the whole document failing to load.
    /// </summary>
    [Fact]
    public void AStoredDiagnosticThatNoLongerFitsIsReadBackWithWhatStillFits() {
        var diagnostic = new FomDiagnostic(
            DiagnosticSeverity.Warning, FomDiagnosticCategory.Completeness, "Out of range once stored.",
            code: "FOM8001", line: 5, column: 9);

        long id;
        using (var repository = new SqliteFomRepository(_databasePath))
            id = repository.Register(Document(diagnostics: new[] { diagnostic }), "Fleet", Temp("fleet.xml")).Id;

        Damage("UPDATE Diagnostics SET Category = 99, Line = 0, \"Column\" = -1;");

        using var reopened = new SqliteFomRepository(_databasePath);
        var stored = Assert.Single(reopened.LoadDocument(id).Diagnostics);

        Assert.Equal(FomDiagnosticCategory.Reading, stored.Category);
        Assert.Equal("FOM8001", stored.Code);
        Assert.Null(stored.Line);
        Assert.Null(stored.Column);
    }

    // ---- fixtures --------------------------------------------------------------------------------

    private static FomDocument Document(
        FomDiagnostic[]? diagnostics = null, FomDataType[]? dataTypes = null) {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010);
        builder.AddObjectClass(new FomObjectClass("HLAobjectRoot"));

        foreach (var dataType in dataTypes ?? Array.Empty<FomDataType>())
            builder.AddDataType(dataType);

        foreach (var diagnostic in diagnostics ?? Array.Empty<FomDiagnostic>())
            builder.AddDiagnostic(diagnostic);

        return builder.Build();
    }

    /// <summary>Registers <paramref name="document"/> and loads it back through a fresh connection.</summary>
    private FomDocument Register(FomDocument document) {
        long id;
        using (var repository = new SqliteFomRepository(_databasePath))
            id = repository.Register(document, "Fleet", Temp("fleet.xml")).Id;

        using var reopened = new SqliteFomRepository(_databasePath);
        return reopened.LoadDocument(id);
    }

    private string? Scalar(string sql) {
        SqliteConnection.ClearAllPools();

        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar()?.ToString();
    }

    private void Damage(string sql) {
        SqliteConnection.ClearAllPools();

        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private string Temp(string name) =>
        Path.Combine(Path.GetDirectoryName(_databasePath)!, $"{Guid.NewGuid():N}-{name}");

    public void Dispose() {
        SqliteConnection.ClearAllPools();

        foreach (var suffix in new[] { "", "-wal", "-shm" }) {
            if (File.Exists(_databasePath + suffix)) File.Delete(_databasePath + suffix);
        }
    }
}
