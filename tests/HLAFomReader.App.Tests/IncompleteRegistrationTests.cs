using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HLAFomReader.App.Views;
using Lxn.Hla.Fom.Model;
using Xunit;

namespace HLAFomReader.App.Tests;

/// <summary>
/// Registering a FOM that uses datatypes nothing defines: refused at registration, kept on re-parse.
/// </summary>
/// <remarks>
/// <para>
/// The loader reports each undefined datatype once, as a completeness warning naming the datatype
/// and every element that uses it. A new registration is refused on those warnings, because such a
/// FOM is a module missing the modules it was written against. An entry already registered is not
/// taken away on re-parse: the warnings are stored with it instead.
/// </para>
/// <para>
/// Every file is written by the test, so none of this depends on the samples folder.
/// </para>
/// </remarks>
[Collection(WpfCollection.Name)]
public sealed class IncompleteRegistrationTests {
    private readonly WpfAppFixture _wpf;

    public IncompleteRegistrationTests(WpfAppFixture wpf) => _wpf = wpf;

    [Fact]
    public void ADatatypeNothingDefinesRefusesTheRegistrationAndSaysWhich() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var path = ModuleFiles.Write(work, "fleet.xml", "Fleet", "Vehicle",
                ("Marking", "FleetMarking"), ("Callsign", "FleetMarking"), ("Fuel", "FuelLevel"));

            dialogs.Next = new List<FomRegistrationRequest> { new(false, path, null, null) };
            RegistryHarness.Execute(vm.RegisterCommand);

            Assert.Empty(vm.Entries);
            Assert.Equal(
                "This FOM Is Not Complete: 2 data types are used but never defined, so a module is probably missing.\n\n"
                + "FleetMarking, FuelLevel\n\nAdd the missing module, then register again.",
                Assert.Single(dialogs.Errors));
        }, withTestData: false);
    }

    /// <summary>The refusal names the first six undefined datatypes and says there are more.</summary>
    [Fact]
    public void ARefusalListsAtMostSixUndefinedDatatypes() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var attributes = Enumerable.Range(1, 7).Select(i => ($"Value{i}", $"Kind{i}")).ToArray();
            var path = ModuleFiles.Write(work, "fleet.xml", "Fleet", "Vehicle", attributes);

            dialogs.Next = new List<FomRegistrationRequest> { new(false, path, null, null) };
            RegistryHarness.Execute(vm.RegisterCommand);

            Assert.Empty(vm.Entries);
            Assert.Contains(
                "Kind1, Kind2, Kind3, Kind4, Kind5, Kind6 and more\n\n",
                Assert.Single(dialogs.Errors), StringComparison.Ordinal);
        }, withTestData: false);
    }

    /// <summary>
    /// An HLA 1.3 pair is registered whatever its datatypes, because the loader does not judge it on
    /// them: a FED has none to define.
    /// </summary>
    [Fact]
    public void AnHla13PairIsNeverRefusedForItsDatatypes() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, _) => {
            var fed = Path.Combine(work, "harbour.fed");
            var omt = Path.Combine(work, "harbour.omt");
            File.WriteAllText(fed, HarbourFed);
            File.WriteAllText(omt, HarbourOmt);

            dialogs.Next = new List<FomRegistrationRequest> { new(true, fed, omt, null) };
            RegistryHarness.Execute(vm.RegisterCommand);

            Assert.Empty(dialogs.Errors);
            var entry = Assert.Single(vm.Entries);
            Assert.True(entry.IsPair);
        }, withTestData: false);
    }

    /// <summary>
    /// A re-parse that finds an undefined datatype keeps the entry and stores the warning with it.
    /// </summary>
    /// <remarks>
    /// Refusing here would leave the stored copy describing a file that no longer says that, with
    /// nothing on screen saying why. Storing the new model with its warnings keeps the entry true to
    /// its file and puts the reason next to it.
    /// </remarks>
    [Fact]
    public void AReParseThatFindsAnUndefinedDatatypeStoresTheWarningInsteadOfRefusing() {
        RegistryHarness.Run(_wpf, (vm, dialogs, work, repository) => {
            var path = ModuleFiles.Write(work, "fleet.xml", "Fleet", "Vehicle", ("Marking", "HLAASCIIstring"));

            dialogs.Next = new List<FomRegistrationRequest> { new(false, path, null, null) };
            RegistryHarness.Execute(vm.RegisterCommand);
            var registered = Assert.Single(vm.Entries);

            ModuleFiles.Write(work, "fleet.xml", "Fleet", "Vehicle", ("Marking", "FleetMarking"));
            vm.SelectedEntry = vm.Entries.First();
            RegistryHarness.Execute(vm.ReparseCommand);

            Assert.Empty(dialogs.Errors);
            var entry = Assert.Single(vm.Entries);
            Assert.Equal(registered.FilePath, entry.FilePath);

            var warning = Assert.Single(repository.LoadDocument(entry.Id).Diagnostics);
            Assert.Equal(FomDiagnosticCategory.Completeness, warning.Category);
            Assert.Equal(FomDiagnosticCodes.DataTypeNotDefined, warning.Code);
            Assert.Equal("FleetMarking", warning.Subject);
            Assert.EndsWith("Marking", Assert.Single(warning.RelatedElements), StringComparison.Ordinal);
        }, withTestData: false);
    }

    // ---------------------------------------------------------------- an HLA 1.3 pair

    /// <summary>The structure half of the pair: one class with one attribute.</summary>
    private const string HarbourFed = """
        (FED
          (Federation Harbour)
          (FEDversion v1.3)
          (objects
            (class ObjectRoot
              (attribute privilegeToDelete reliable timestamp)
              (class Vessel
                (attribute Hull reliable timestamp))))
          (interactions
            (class InteractionRoot reliable timestamp)))
        """;

    /// <summary>The meaning half, typing the attribute with a datatype the OMT never defines.</summary>
    private const string HarbourOmt = """
        (DIF HLA-OMT v1.3 (TYPE Single))
        (ObjectModel
          (Name "Harbour")
          (Type FOM)
          (Class
            (ID 1)
            (Name "Vessel")
            (PSCapabilities PS)
            (Attribute
              (Name "Hull")
              (DataType "HullCode")
              (Cardinality "1")
              (UpdateType Static)
              (TransferAccept N)
              (UpdateReflect UR)
              (DeliveryCategory reliable)
              (MessageOrdering timestamp))))
        """;
}
