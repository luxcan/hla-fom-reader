using System;
using System.IO;
using System.Linq;
using HLAFomReader.Core.Registry;
using Lxn.Hla.Fom.Model;
using Microsoft.Data.Sqlite;
using Xunit;

namespace HLAFomReader.Core.Tests;

/// <summary>
/// Loading a stored FOM whose rows no longer fit together.
/// </summary>
/// <remarks>
/// Register never writes rows like these, but a registry file outlives the build that wrote it and
/// can be edited by hand, so loading has rules for them: a class whose parent is missing or itself
/// becomes a root, a member whose owner is missing or of the wrong kind is dropped, and a null
/// dimension name is skipped. The case is built rather than found: a small document is registered,
/// its rows are damaged through a second connection, and the document is loaded back.
/// </remarks>
public sealed class StoredRowToleranceTests : IDisposable {
    private const long MissingId = 999999;

    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"hlafomreader-tolerance-{Guid.NewGuid():N}.db");

    [Fact]
    public void RowsThatNoLongerFitTogetherAreReattachedOrDropped() {
        long registeredId;

        using (var repository = new SqliteFomRepository(_databasePath))
            registeredId = repository.Register(Sample(), "Sample", Temp("sample.xml")).Id;

        DamageRows();

        using var reopened = new SqliteFomRepository(_databasePath);
        var document = reopened.LoadDocument(registeredId);

        // A class that is its own parent, or whose parent is not stored, becomes a root.
        Assert.Equal(new[] { "HLAobjectRoot", "Aircraft", "Vehicle" }, document.ObjectClasses.Select(c => c.Name));
        Assert.All(document.ObjectClasses, root => Assert.Null(root.Parent));

        var objectRoot = document.ObjectClasses[0];
        var ship = Assert.Single(objectRoot.Children);
        Assert.Equal("Ship", ship.Name);
        Assert.Same(objectRoot, ship.Parent);

        // An attribute whose class is not stored is dropped; a null dimension name is skipped.
        Assert.Empty(ship.Attributes);
        var afterburner = Assert.Single(document.ObjectClasses[1].Attributes);
        Assert.Equal("Afterburner", afterburner.Name);
        Assert.Equal(new[] { "Region" }, afterburner.Dimensions);

        // A parameter whose class is not stored is dropped.
        var fire = Assert.Single(Assert.Single(document.InteractionClasses).Children);
        Assert.Equal(new[] { "Munition" }, fire.Parameters.Select(p => p.Name));

        // A member is kept only under an owner of its own kind.
        var colour = Assert.Single(document.DataTypes.EnumeratedDataTypes);
        Assert.Equal(new[] { "Red" }, colour.Enumerators.Select(e => e.Name));
        var point = Assert.Single(document.DataTypes.FixedRecordDataTypes);
        Assert.Equal(new[] { "X", "Y" }, point.Fields.Select(f => f.Name));

        // The time representation is rebuilt from its stored row.
        Assert.Equal("TamperedTime", document.Time.TimeStampDataType);
    }

    // ---- damaging the stored rows ----------------------------------------------------------------

    private void DamageRows() {
        SqliteConnection.ClearAllPools();

        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = $"""
            PRAGMA foreign_keys = OFF;

            UPDATE ObjectClasses SET ParentId = Id WHERE Name = 'Aircraft';
            UPDATE ObjectClasses SET ParentId = {MissingId} WHERE Name = 'Vehicle';
            UPDATE ObjectAttributes SET ObjectClassId = {MissingId} WHERE Name = 'Speed';
            UPDATE AttributeDimensions SET DimensionName = NULL WHERE DimensionName = 'Altitude';
            UPDATE InteractionParameters SET InteractionClassId = {MissingId} WHERE Name = 'Range';
            UPDATE DataTypeMembers SET Kind = (SELECT Kind FROM DataTypeMembers WHERE Name = 'X')
                WHERE Name = 'Green';
            UPDATE TimeRepresentation SET TimeStampDataType = 'TamperedTime';
            """;
        command.ExecuteNonQuery();
    }

    // ---- fixtures --------------------------------------------------------------------------------

    private static FomDocument Sample() {
        var builder = new FomDocumentBuilder(FomStandard.Ieee1516_2010) {
            Identification = new ModelIdentificationBuilder { Name = "Sample" }.Build(),
            Time = new FomTime(timeStampDataType: "HLAfloat64Time"),
        };

        var objectRoot = new FomObjectClass("HLAobjectRoot");
        builder.AddObjectClass(objectRoot);
        builder.AddObjectClass(
            new FomObjectClass("Aircraft", attributes: new[] {
                new FomAttribute("Afterburner", dataType: "HLAboolean", dimensions: new[] { "Region", "Altitude" }),
            }),
            objectRoot);
        builder.AddObjectClass(new FomObjectClass("Vehicle"), objectRoot);
        builder.AddObjectClass(
            new FomObjectClass("Ship", attributes: new[] { new FomAttribute("Speed", dataType: "HLAfloat64BE") }),
            objectRoot);

        var interactionRoot = new FomInteractionClass("HLAinteractionRoot");
        builder.AddInteractionClass(interactionRoot);
        builder.AddInteractionClass(
            new FomInteractionClass("Fire", parameters: new[] {
                new FomParameter("Munition", dataType: "HLAunicodeString"),
                new FomParameter("Range", dataType: "HLAfloat64BE"),
            }),
            interactionRoot);

        builder.AddDataType(new EnumeratedDataType("Colour", "HLAinteger32BE", enumerators: new[] {
            new EnumeratorValue("Red", "0"),
            new EnumeratorValue("Green", "1"),
        }));

        builder.AddDataType(new FixedRecordDataType("Point", "HLAfixedRecord", include: null, fields: new[] {
            TestFoms.Field("X", "HLAfloat64BE"),
            TestFoms.Field("Y", "HLAfloat64BE"),
        }));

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
