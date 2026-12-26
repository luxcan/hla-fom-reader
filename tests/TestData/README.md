# Test data

Everything in this folder is **made up for the tests**. It describes Kestrel Bay, an invented
harbour: no real federation, FOM, product, organisation or person is behind any name or value.
It is the only FOM content the repository commits (see the exception in `.gitignore`); the
`samples/` folder stays the user's own and stays ignored.

Both test projects find this folder through `TestData` (`tests/Shared/TestData.cs`):
`TestData.Folder`, `TestData.PathOf(name)` and the file-name constants listed below.

Keep exactly four `.fed`/`.xml` files at the top level: some app tests register every top-level
`.fed` and `.xml` here and expect four sources. File-name conventions the tests rely on:
only `Harbour-1516-2010.xml` contains `2010.xml`; only the two 2010 files match `*1516-2010*.xml`;
only v2 contains `v2`; the 1.3 pair is the only `.fed` and `.omt`.
Files that are broken on purpose live in `broken/`, out of reach of those top-level scans.

## Files

| File | Constant | Standard | Object classes | Attributes | Interaction classes | Parameters | Datatypes |
|---|---|---|---|---|---|---|---|
| `Harbour-1516-2010.xml` | `TestData.Ieee2010` | IEEE 1516-2010 | 11 | 20 | 8 | 11 | 17 |
| `Harbour-1516-2010-v2.xml` | `TestData.Ieee2010V2` | IEEE 1516-2010 | 12 | 22 | 9 | 12 | 17 |
| `Harbour-1516-2000.xml` | `TestData.Ieee2000` | IEEE 1516-2000 | 11 | 20 | 8 | 11 | 17 |
| `Harbour-1.3.fed` | `TestData.Hla13Fed` | HLA 1.3 | 11 | 21 | 8 | 11 | 0 |
| `Harbour-1.3.omt` | `TestData.Hla13Omt` | HLA 1.3 | 11 | 21 | 8 | 11 | 2 |
| FED + OMT merged | `FomLoader.Load(fed, omt)` | HLA 1.3 | 11 | 21 | 8 | 11 | 2 |

Counts include the roots (`HLAobjectRoot`/`ObjectRoot`, `HLAinteractionRoot`/`InteractionRoot`)
and the root's delete privilege. Every file loads with `HasErrors == false`. The three XML files
and the FED load with no diagnostics at all; the OMT carries one Info (`FOM1015`, it was read as a
DIF OMT), and the merged pair carries that plus one `PairMerged` Info (`FOM4002`) and no
`PairMismatch`.

## Version 1, IEEE 1516-2010 (`Harbour-1516-2010.xml`)

Model identification: name `KestrelBayHarbour`, type `FOM`, version `1.0`.

### Object classes and attributes (declared, in file order)

| Class | Declared attributes : datatype |
|---|---|
| `HLAobjectRoot` | `HLAprivilegeToDeleteObject` : `NA` |
| `HLAobjectRoot.Vessel` | `CallSign` : `HLAASCIIstring`, `PassengerCount` : `HLAinteger16BE`, `Draught` : `DraughtMetres`, `Position` : `BerthPosition` (dimension `QuayZone`), `MainCargo` : `CargoKindEnum` |
| `HLAobjectRoot.Crew` | `CrewID` : `HLAinteger32BE`, `ShiftHours` : `HLAinteger32BE` |
| `HLAobjectRoot.Crew.Rigger` | `RigCertificate` : `HLAASCIIstring`, `YearsAtSea` : `HLAinteger16BE` |
| `HLAobjectRoot.Crew.Linesman` | `AssignedBerth` : `HLAinteger32BE`, `LinesHandled` : `HLAinteger32BE` |
| `HLAobjectRoot.Crew.Stevedore` | `ContainersMoved` : `HLAinteger32BE` |
| `HLAobjectRoot.Consignment` | `Manifest` : `ManifestVariant`, `ContainerCount` : `HLAinteger32BE`, `Remarks` : `NA` |
| `HLAobjectRoot.Berth` | `BerthNumber` : `HLAinteger32BE`, `BollardLoads` : `BollardLoadArray` |
| `HLAobjectRoot.Crane` | `LiftCapacity` : `LoadTonnes` |
| `HLAobjectRoot.Crane.GantryCrane` | `Outreach` : `HLAfloat64BE` |
| `HLAobjectRoot.Crane.MobileCrane` | none (inherits only) |

Effective attribute counts (own plus inherited, as the class picker counts them): root 1,
Vessel 6 (the richest class), Crew 3, Rigger 5, Linesman 5, Stevedore 4, Consignment 4, Berth 3,
Crane 2, GantryCrane 3, MobileCrane 2.

Every attribute states dataType, updateType, updateCondition, ownership, sharing, transportation,
order and semantics. Transportation/order: `HLAreliable`/`TimeStamp` on the root privilege,
`CallSign` and `Manifest`; `HLAbestEffort`/`Receive` on `Draught`, `Position` and `BollardLoads`;
`HLAreliable`/`Receive` everywhere else. Two attributes are typed `NA` (the root privilege and
`Consignment.Remarks`), which the resolver cannot resolve (`?(NA)`).

Points the tests lean on:

- `Crew` declares the attributes its subclasses inherit; `Rigger` and `Linesman` are siblings
  that each declare attributes the other lacks (`RigCertificate`/`YearsAtSea` versus
  `AssignedBerth`/`LinesHandled`).
- The substring `igg` matches exactly one class, the leaf `Rigger`, by name and by path.
  Only one class name ends with `Rigger`, one with `Crew`, and none contains `Foreman`.
- `Consignment.Manifest` is the only attribute typed with the variant record; it unfolds to the
  discriminant `Kind` and the alternatives `PackageDetail` and `ReeferDetail` at level 2, and to
  their record fields at level 3. Nothing goes deeper than level 3. `Consignment.ContainerCount`
  (basic) and `Consignment.Remarks` (`NA`) do not unfold.
- `Rigger.RigCertificate` (`HLAASCIIstring`) unfolds to its `HLAASCIIchar` element, whose
  representation `HLAoctet` sits at level 3.

### Interaction classes and parameters

| Class | Transportation / order | Parameters : datatype |
|---|---|---|
| `HLAinteractionRoot` | `HLAreliable` / `Receive` | none |
| `HLAinteractionRoot.PortMessage` | `HLAreliable` / `Receive` | `SentBy` : `HLAASCIIstring` |
| `HLAinteractionRoot.PortMessage.BerthRequest` | `HLAreliable` / `TimeStamp` | `VesselCallSign` : `HLAASCIIstring`, `RequestedBerth` : `HLAinteger32BE`, `ArrivalDelay` : `HLAfloat64BE` |
| `HLAinteractionRoot.PortMessage.IncidentReport` | `HLAreliable` / `Receive` | `Location` : `BerthPosition`, `Urgency` : `HLAinteger16BE` |
| `HLAinteractionRoot.PortMessage.IncidentReport.SpillReport` | `HLAreliable` / `Receive` | `Pollutant` : `HLAASCIIstring`, `VolumeLitres` : `HLAfloat64BE` |
| `HLAinteractionRoot.CargoEvent` (dimension `QuayZone`) | `HLAbestEffort` / `Receive` | `ConsignmentNumber` : `HLAinteger32BE` |
| `HLAinteractionRoot.CargoEvent.LoadingStarted` | `HLAbestEffort` / `Receive` | `CraneNumber` : `HLAinteger32BE` |
| `HLAinteractionRoot.CargoEvent.DischargeCompleted` | `HLAbestEffort` / `Receive` | `ContainerTotal` : `HLAinteger32BE` |

### Datatypes (17, every table used)

- Basic (4): `HLAoctet` (8, "Uninterpreted 8-bit byte", resolves to `uint:8`), `HLAinteger16BE`,
  `HLAinteger32BE`, `HLAfloat64BE`.
- Simple (4): `HLAASCIIchar` (over `HLAoctet`); `DraughtMetres` (m), `CargoTemperature` (degC)
  and `LoadTonnes` (t), all three over `HLAfloat64BE` with different units, resolution and
  accuracy, so they encode the same.
- Enumerated (3), all over `HLAinteger32BE`: `HLAboolean` (`HLAfalse` 0, `HLAtrue` 1, declared
  here because the resolver does not build it in); `CargoKindEnum` (`Container` 1, `DryBulk` 2,
  `LiquidBulk` 3, `RollOnRollOff` 4); `ManifestKindEnum` (`Packaged` 1, `Refrigerated` 2).
- Array (2): `HLAASCIIstring` (`HLAASCIIchar`, Dynamic, `HLAvariableArray`); `BollardLoadArray`
  (`LoadTonnes`, cardinality 8, `HLAfixedArray`).
- Fixed record (3), in this order: `BerthPosition` (`Latitude` : `HLAfloat64BE`, `Longitude` :
  `HLAfloat64BE`, `ZoneIndex` : `HLAinteger32BE`) is the first record in the file;
  `PackageDetailRecord` (`PackageCount` : `HLAinteger32BE`, `Hazardous` : `HLAboolean`);
  `ReeferDetailRecord` (`PowerConnected` : `HLAboolean`, `SetPoint` : `CargoTemperature`).
- Variant record (1): `ManifestVariant`, discriminant `Kind` of type `ManifestKindEnum`,
  alternatives `Packaged` -> `PackageDetail` : `PackageDetailRecord` and `Refrigerated` ->
  `ReeferDetail` : `ReeferDetailRecord`, encoding `HLAvariantRecord`.

No type is called `NA`, `N/A`, `SomethingNobodyDefined` or `NoSuchTypeAnywhere`.

### Other tables

One dimension `QuayZone` (`HLAinteger32BE`, upper bound 16); time stamp and lookahead
(`HLAfloat64BE`); transportations `HLAreliable` and `HLAbestEffort`; one update rate
`EveryTenSeconds`; one note `KB1`; 11 switches, all `isEnabled="false"` (including
`conveyProducingFederate`) plus `automaticResignAction`. Every XML element names itself with a
`<name>` child, so `InMemoryFoms.Named`/`Child` can edit it.

## Version 2 (`Harbour-1516-2010-v2.xml`): the twelve authored changes

| # | Change | Kind of difference |
|---|---|---|
| 1 | Model identification version `1.0` -> `2.0` | modified (identification) |
| 2 | `Vessel.PassengerCount` dataType `HLAinteger16BE` -> `HLAinteger32BE` (new name, new encoding) | modified (attribute) |
| 3 | `Vessel.VisitCount` : `HLAinteger32BE` added as the last attribute of `Vessel` | added (attribute) |
| 4 | `Crew.Rigger.YearsAtSea` removed (it was Rigger's last attribute) | removed (attribute) |
| 5 | `Crew.Linesman.LinesHandled` transportation `HLAreliable` -> `HLAbestEffort` | modified (attribute) |
| 6 | `Crew.Stevedore.ContainersMoved` order `Receive` -> `TimeStamp` | modified (attribute) |
| 7 | New class `HLAobjectRoot.Crew.Foreman`, the last child of `Crew`, declaring `GangsSupervised` and `RadioChannel` (both `HLAinteger16BE`) | added (class + 2 attributes) |
| 8 | `PortMessage.IncidentReport.Urgency` removed (its last parameter) | removed (parameter) |
| 9 | New interaction `HLAinteractionRoot.PortMessage.TugAssignment`, the last child of `PortMessage`, with `TugName` and `AssistedVessel` (both `HLAASCIIstring`) | added (interaction + 2 parameters) |
| 10 | Switch `conveyProducingFederate` `false` -> `true` | modified (switch) |
| 11 | `CargoKindEnum` gains the enumerator `Livestock` (5); representation unchanged | added (datatype member) |
| 12 | `BollardLoadArray` cardinality 8 -> 12; element type and encoding unchanged | modified (datatype) |

Nothing else differs: no datatype is added or removed, no dimension or note changes, `Crew`
itself is untouched, and every other column of every attribute (including semantics and the
order of attributes within their classes) is identical.

Measured with `FomComparer` (left v1, right v2):

| Options | Added | Removed | Modified | Total |
|---|---|---|---|---|
| `Depth = Full` | 8 | 2 | 6 | 16 |
| `Depth = Full, IgnoreDataTypes = true` | 7 | 2 | 5 | 14 |
| `Depth = DataTypes` (the default) | 8 | 2 | 2 | 12 |
| `Depth = Structure` | 8 | 2 | 0 | 10 |

At `DataTypes` depth the two modified rows are `PassengerCount`'s DataType and
`BollardLoadArray`'s cardinality; the transportation, order, version and switch changes are
recorded but not counted. Difference paths include
`objects/HLAobjectRoot.Crew.Foreman`, `objects/HLAobjectRoot.Vessel/VisitCount`,
`objects/HLAobjectRoot.Crew.Rigger/YearsAtSea`,
`objects/HLAobjectRoot.Crew.Linesman/LinesHandled`,
`interactions/HLAinteractionRoot.PortMessage.TugAssignment`,
`interactions/HLAinteractionRoot.PortMessage.IncidentReport/Urgency`,
`switches/conveyProducingFederate`, `datatypes/enumerated/CargoKindEnum/Livestock` and
`datatypes/array/BollardLoadArray`. `objects/HLAobjectRoot.Crew` is Modified with no change of its
own.

The stored `ObjectAttributes` rows of v1 against v2 show 3 added (`Vessel.VisitCount`,
`Crew.Foreman.GangsSupervised`, `Crew.Foreman.RadioChannel`), 1 removed
(`Crew.Rigger.YearsAtSea`) and 3 changed (`PassengerCount` DataType, `LinesHandled`
Transportation, `ContainersMoved` Order).

## IEEE 1516-2000 (`Harbour-1516-2000.xml`)

Version 1 of the model in the 1516-2000 layout (properties as XML attributes, namespace
`http://standards.ieee.org/IEEE1516-2000`): the same object and interaction classes,
attributes, parameters and 17 datatypes as v1, with no dimensions, switches or other tables.
Its name and version sit on the root element, which the library does not read, so its
identification is empty. Against v1 at Full depth nothing is added or removed under `objects`
or `interactions` (overall +25 ~10 = 35, all in the version-specific tables and identification).

## HLA 1.3 FED (`Harbour-1.3.fed`)

Federation `KestrelBayHarbour`, FEDversion `v1.3`. One routing space `QuaySpace` with dimension
`QuayZone`, used by `Vessel.Position` and by the interaction `CargoEvent`. The class trees, the
attributes, the parameters and their transportation and order match v1 under the 1.3 root names
(`ObjectRoot` with `privilegeToDelete`, `InteractionRoot`), with one deliberate quirk:
`Crew.Stevedore` redeclares `ShiftHours`, which it already inherits from `Crew` (so it has 21
attributes, and the effective set of Stevedore still counts `ShiftHours` once). No datatypes,
no dimensions.

Measured against v1 (FED left):

| Options | Added | Removed | Modified | Total | Format-gap properties |
|---|---|---|---|---|---|
| `Depth = Full` (strict) | 56 | 2 | 58 | 116 | 279 |
| `Depth = DataTypes` | 56 | 2 | 31 | 89 | 279 |
| `Depth = Full, IgnoreInexpressibleProperties = true` | 0 | 1 | 2 | 3 | 180 hidden |
| `Depth = DataTypes, IgnoreInexpressibleProperties = true` | 0 | 1 | 0 | 1 | 180 hidden |

The three authored differences left after filtering: identification type `FED` -> `FOM`,
identification version `v1.3` -> `1.0`, and the redeclared `Crew.Stevedore/ShiftHours`
(present only in the FED, so "Removed" with the FED on the left).

## HLA 1.3 OMT (`Harbour-1.3.omt`)

The FED's companion. It writes `ObjectRoot` (with `privilegeToDelete`, typed `N/A`) and
`InteractionRoot` as classes of their own, describes every class, attribute (including the
redeclared `Stevedore.ShiftHours`), interaction and parameter of the FED and nothing else, and
types every attribute and parameter: 1.3 primitives (`string`, `short`, `long`, `double`) plus
two datatypes of its own, the complex type `BerthPosition` (`Latitude`, `Longitude` : `double`,
`ZoneIndex` : `long`) and the enumerated type `CargoKindEnum` (`Container`, `DryBulk`,
`LiquidBulk`, `RollOnRollOff`). `BollardLoads` is `double` with cardinality 8. It has no routing
spaces, and it deliberately disagrees with the FED on one attribute: it gives
`Crew.Linesman.LinesHandled` `best_effort` delivery where the FED says `reliable` (the merge keeps
the FED's). Loaded alone it compares against v1 with real datatypes on both sides.

## Broken on purpose (`broken/`)

`broken/Harbour-1.3-unterminated.omt` is a small DIF OMT whose header value
`(POCOrgName "Kestrel Bay Port Authority)` is missing its closing quote, so the file cannot be read
as a whole and is recovered block by block. It holds 5 object classes (`ObjectRoot`, `Vessel`,
`Vessel.Tug`, `Crane`, `Crane.GantryCrane`) with 6 attributes and 4 interaction classes
(`InteractionRoot`, `PortMessage`, `PortMessage.BerthRequest`, `CargoEvent`) with 3 parameters, all
of which recovery brings back, with Warnings `FOM3001`, `FOM3009` and `FOM3010` (the last naming
`(POCOrgName …)`).
