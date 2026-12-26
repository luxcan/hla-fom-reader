using System;
using System.IO;
using System.Linq;
using HLAFomReader.Core.Registry;
using Lxn.Hla.Fom.Model;
using Microsoft.Data.Sqlite;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// Opening a registry database that an older build created.
/// </summary>
/// <remarks>
/// Schema 5 is the first migration that takes something away rather than adding to it, and a
/// migration that drops a table has to be right the first time — the user's registry is the only
/// copy of what they have registered, and there is no undo. So the case is built rather than
/// assumed: a real database is walked back to the shape schema 4 left behind, reopened, and checked
/// for both halves of the change.
/// </remarks>
public sealed class SchemaMigrationTests : IDisposable {
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"hlafomreader-migrate-{Guid.NewGuid():N}.db");

    [Fact]
    public void AVersionFourDatabaseGainsTheModuleListAndLosesTheDependencyTable() {
        long registeredId;

        using (var repository = new SqliteFomRepository(_databasePath))
            registeredId = repository.Register(Module("Core FOM"), "Core FOM", Temp("core.xml")).Id;

        WalkBackToSchemaFour();

        Assert.Equal(4, StoredVersion());
        Assert.True(TableExists("FomDependencies"), "the walk-back did not restore the schema-4 shape");
        Assert.False(ColumnExists("Foms", "ComposedFrom"), "the walk-back left the schema-5 column behind");

        // Reopening is what migrates it.
        using (var repository = new SqliteFomRepository(_databasePath)) {
            // What was already registered is still registered, and still readable.
            var survivor = Assert.Single(repository.ListEntries());
            Assert.Equal(registeredId, survivor.Id);
            Assert.Equal("Core FOM", survivor.DisplayName);
            Assert.False(survivor.IsComposed);
            Assert.Equal(1, repository.LoadDocument(survivor.Id).AttributeCount);

            // And the new column works, rather than merely existing.
            var compiled = repository.Register(
                Module("Module stack"), "Module stack", Temp("modules.xml"),
                composedFrom: new[] { "a.xml", "b.xml" });

            Assert.Equal(
                new[] { "a.xml", "b.xml" },
                repository.ListEntries().Single(e => e.Id == compiled.Id).ComposedModules);
        }

        Assert.Equal(FomDatabase.CurrentSchemaVersion, StoredVersion());
        Assert.False(TableExists("FomDependencies"), "the dependency table survived the migration");
        Assert.False(IndexExists("IX_FomDependencies_DependsOn"), "the dependency index survived the migration");
    }

    /// <summary>
    /// A schema-5 database gains the diagnostic and record-field columns, and its rows read back as
    /// they did before.
    /// </summary>
    /// <remarks>
    /// A row stored before schema 6 has no category, code or column. It reads back as a reading
    /// diagnostic with no code, and a line below 1 is dropped rather than refused.
    /// </remarks>
    [Fact]
    public void AVersionFiveDatabaseGainsTheDiagnosticAndRecordFieldColumns() {
        long registeredId;

        using (var repository = new SqliteFomRepository(_databasePath))
            registeredId = repository.Register(ModuleWithRecord("Fleet"), "Fleet", Temp("fleet.xml")).Id;

        WalkBackToSchemaFive();
        AddLegacyDiagnostic(registeredId, line: 0);

        Assert.Equal(5, StoredVersion());
        Assert.False(ColumnExists("Diagnostics", "Category"), "the walk-back left a schema-6 column behind");
        Assert.False(ColumnExists("DataTypeMembers", "Units"), "the walk-back left a schema-6 column behind");

        using (var repository = new SqliteFomRepository(_databasePath)) {
            var document = repository.LoadDocument(registeredId);

            var stored = Assert.Single(document.Diagnostics, d => d.Message == "Stored before schema 6.");
            Assert.Equal(FomDiagnosticCategory.Reading, stored.Category);
            Assert.Null(stored.Code);
            Assert.Null(stored.Line);
            Assert.Null(stored.Column);
            Assert.Empty(stored.RelatedElements);

            var field = Assert.Single(Assert.Single(document.DataTypes.FixedRecordDataTypes).Fields);
            Assert.Equal("Heading", field.Name);
            Assert.Null(field.Units);

            // And the new columns work, rather than merely existing.
            var registered = repository.Register(ModuleWithRecord("Fleet 2"), "Fleet 2", Temp("fleet-2.xml"));
            var reread = repository.LoadDocument(registered.Id);

            var diagnostic = Assert.Single(reread.Diagnostics);
            Assert.Equal(FomDiagnosticCategory.Completeness, diagnostic.Category);
            Assert.Equal(FomDiagnosticCodes.DataTypeNotDefined, diagnostic.Code);
            Assert.Equal(4, diagnostic.Column);
            Assert.Equal("deg", Assert.Single(Assert.Single(reread.DataTypes.FixedRecordDataTypes).Fields).Units);
        }

        Assert.Equal(FomDatabase.CurrentSchemaVersion, StoredVersion());
        Assert.True(ColumnExists("Diagnostics", "Column"));
        Assert.True(ColumnExists("DataTypeMembers", "AccuracyCondition"));
    }

    /// <summary>A schema-6 database gains the short name; what was registered before has none.</summary>
    [Fact]
    public void AVersionSixDatabaseGainsTheShortName() {
        using (var repository = new SqliteFomRepository(_databasePath))
            repository.Register(Module("Core FOM"), "Core FOM", Temp("core.xml"));

        WalkBackToSchemaSix();
        Assert.False(ColumnExists("Foms", "ShortName"), "the walk-back left the schema-7 column behind");

        using (var repository = new SqliteFomRepository(_databasePath)) {
            Assert.Null(Assert.Single(repository.ListEntries()).ShortName);

            var named = repository.Register(Module("Fleet FOM"), "Fleet FOM", Temp("fleet.xml"), shortName: " Fleet ");
            Assert.Equal("Fleet", repository.GetEntry(named.Id)!.ShortName);
        }

        Assert.Equal(FomDatabase.CurrentSchemaVersion, StoredVersion());
    }

    /// <summary>Earlier builds kept a list of comparisons. It is no longer shown, and must not stop a FOM being removed.</summary>
    [Fact]
    public void ComparisonsStoredByAnEarlierBuildDoNotGetInTheWay() {
        long left;
        using (var repository = new SqliteFomRepository(_databasePath)) {
            left = repository.Register(Module("Core FOM"), "Core FOM", Temp("core.xml")).Id;
            repository.Register(Module("Fleet FOM"), "Fleet FOM", Temp("fleet.xml"));
        }

        WalkBackToSchemaSix();
        Scalar<long>("INSERT INTO Comparisons (LeftFomId, RightFomId, CreatedUtc, OptionsJson) "
                     + "SELECT MIN(Id), MAX(Id), '2026-01-01', '{}' FROM Foms; SELECT COUNT(*) FROM Comparisons;");

        using (var repository = new SqliteFomRepository(_databasePath)) {
            repository.Delete(left);
            Assert.Equal("Fleet FOM", Assert.Single(repository.ListEntries()).DisplayName);
        }

        Assert.Equal(0, Scalar<long>("SELECT COUNT(*) FROM Comparisons;"));
    }

    /// <summary>A database already at the current schema is opened without being migrated.</summary>
    [Fact]
    public void ACurrentDatabaseIsLeftAlone() {
        using (var repository = new SqliteFomRepository(_databasePath))
            repository.Register(Module("Core FOM"), "Core FOM", Temp("core.xml"));

        Assert.Equal(FomDatabase.CurrentSchemaVersion, StoredVersion());

        using (var repository = new SqliteFomRepository(_databasePath))
            Assert.Single(repository.ListEntries());

        Assert.Equal(FomDatabase.CurrentSchemaVersion, StoredVersion());
        Assert.False(TableExists("FomDependencies"));
    }

    // ---- walking a real database back to the older shape ---------------------------------------

    private void WalkBackToSchemaFour() {
        SqliteConnection.ClearAllPools();

        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            ALTER TABLE Foms DROP COLUMN ComposedFrom;

            CREATE TABLE IF NOT EXISTS FomDependencies (
                FomId           INTEGER NOT NULL REFERENCES Foms (Id) ON DELETE CASCADE,
                DependsOnFomId  INTEGER NOT NULL REFERENCES Foms (Id) ON DELETE RESTRICT,
                Ordinal         INTEGER NOT NULL,
                DeclaredAs      TEXT,
                PRIMARY KEY (FomId, DependsOnFomId)
            );

            CREATE INDEX IF NOT EXISTS IX_FomDependencies_DependsOn ON FomDependencies (DependsOnFomId);

            UPDATE SchemaVersion SET Version = 4;
            """;
        command.ExecuteNonQuery();
    }

    private void WalkBackToSchemaSix() {
        SqliteConnection.ClearAllPools();

        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            ALTER TABLE Foms DROP COLUMN ShortName;
            UPDATE SchemaVersion SET Version = 6;
            """;
        command.ExecuteNonQuery();
    }

    private void WalkBackToSchemaFive() {
        SqliteConnection.ClearAllPools();

        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            ALTER TABLE Diagnostics DROP COLUMN Category;
            ALTER TABLE Diagnostics DROP COLUMN Code;
            ALTER TABLE Diagnostics DROP COLUMN Subject;
            ALTER TABLE Diagnostics DROP COLUMN RelatedElements;
            ALTER TABLE Diagnostics DROP COLUMN SourceFile;
            ALTER TABLE Diagnostics DROP COLUMN "Column";

            ALTER TABLE DataTypeMembers DROP COLUMN Cardinality;
            ALTER TABLE DataTypeMembers DROP COLUMN Units;
            ALTER TABLE DataTypeMembers DROP COLUMN Resolution;
            ALTER TABLE DataTypeMembers DROP COLUMN Accuracy;
            ALTER TABLE DataTypeMembers DROP COLUMN AccuracyCondition;

            UPDATE SchemaVersion SET Version = 5;
            """;
        command.ExecuteNonQuery();
    }

    /// <summary>Adds a diagnostic row in the schema-5 shape, as an older build wrote it.</summary>
    private void AddLegacyDiagnostic(long fomId, int line) {
        SqliteConnection.ClearAllPools();

        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Diagnostics (FomId, Severity, Message, Line, Path, Ordinal)
            VALUES (@fomId, 1, 'Stored before schema 6.', @line, NULL, 99);
            """;
        command.Parameters.AddWithValue("@fomId", fomId);
        command.Parameters.AddWithValue("@line", line);
        command.ExecuteNonQuery();
    }

    // ---- reading the raw shape ------------------------------------------------------------------

    private long StoredVersion() => Scalar<long>("SELECT Version FROM SchemaVersion LIMIT 1;");

    private bool TableExists(string name) =>
        Scalar<long>($"SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '{name}';") > 0;

    private bool IndexExists(string name) =>
        Scalar<long>($"SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = '{name}';") > 0;

    private bool ColumnExists(string table, string column) =>
        Scalar<long>($"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = '{column}';") > 0;

    private T Scalar<T>(string sql) {
        SqliteConnection.ClearAllPools();

        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = sql;

        return (T)Convert.ChangeType(command.ExecuteScalar()!, typeof(T));
    }

    // ---- fixtures --------------------------------------------------------------------------------

    private static FomDocument Module(string name) {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010) {
            Identification = new ModelIdentificationBuilder { Name = name }.Build(),
        };

        var root = new FomObjectClass("HLAobjectRoot");
        builder.AddObjectClass(root);
        builder.AddObjectClass(
            new FomObjectClass("Aircraft", attributes: new[] { new FomAttribute("Afterburner", dataType: "HLAboolean") }),
            root);

        return builder.Build();
    }

    /// <summary>
    /// A module with one record datatype whose field carries an HLA 1.3 value description, and one
    /// completeness warning carrying every part a diagnostic can have.
    /// </summary>
    private static FomDocument ModuleWithRecord(string name) {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010) {
            Identification = new ModelIdentificationBuilder { Name = name }.Build(),
        };

        builder.AddObjectClass(new FomObjectClass("HLAobjectRoot"));
        builder.AddDataType(new FixedRecordDataType("Bearing", "HLAfixedRecord", include: null, fields: new[] {
            new RecordField("Heading", "HLAfloat32BE", cardinality: "1", units: "deg", resolution: null,
                accuracy: null, accuracyCondition: null),
        }));
        builder.AddDiagnostic(new FomDiagnostic(
            DiagnosticSeverity.Warning, FomDiagnosticCategory.Completeness, "Datatype 'Speed' is defined nowhere.",
            code: "FOM8001", line: 12, column: 4, subject: "Speed"));

        return builder.Build();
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
