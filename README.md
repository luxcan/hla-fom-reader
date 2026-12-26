# HLA FOM Reader

A Windows app for registering, exploring and comparing HLA FOMs.

- **Registry.** Each FOM is parsed once into a local database, so you can browse its classes,
  attributes, parameters and datatypes without going back to the file.
- **Compare.** Any two registered FOMs, class by class and attribute by attribute. When your
  simulation has to integrate with another simulation system that uses a different FOM, it shows
  which attributes need work at the boundary: those whose encoding differs and must be translated,
  and those that exist in only one FOM and have no counterpart to map to. An attribute whose
  datatype has a different name but the same encoding needs no translation. Where a file does not say
  enough to decide, the app says so instead of guessing.

It reads HLA 1.3 (`.fed` with its `.omt`/`.omd`) and IEEE 1516-2000, 1516-2010 and 1516-2025 XML,
including module sets, and compares across the two generations.

Two principles run through the comparison:

1. **Encoding, not names.** Datatypes are resolved to what they put on the wire; a renamed type with
   the same encoding is not a change.
2. **Full inherited attribute sets.** A class is compared on everything it carries, not only what it
   declares.

---

## Getting started

1. Download `HLAFomReader.exe` from the
   [releases page](https://github.com/luxcan/hla-fom-reader/releases) and run it. Nothing to
   install, and no .NET needed. The app isn't code-signed, so Windows SmartScreen may warn you the
   first time you run it.
2. The first launch asks where your registry file should go. Choose **Create** to keep it beside the
   exe as `hlafomreader.db`, or **Save Elsewhere**. You can protect it with a password.
3. Click **Register FOM**, add your file, and press **Register**.
4. Double-click anything in the list to explore it.
5. Switch to **Compare** and pick two FOMs at the top.

The menu on the left switches between the three screens. On a laptop it eats width the tables
could use, so it can shrink to a strip of icons: point at the menu and click the arrow on its right
edge, or press **Ctrl+B**. That gives 144 pixels back to the data. Every row keeps its icon, so the
strip is the same list seen narrower rather than somewhere new; hover one to see what it is. It stays
however you leave it, next launch included.

The bottom of the window names the registry file that is open and the version of the app. Short notices,
such as "Path copied", appear above it and go by themselves.

**Light or dark** is chosen on the **Settings** screen, and the window repaints at once. **Same as
Windows**, the choice until you make another, follows the Windows app theme even while the app is open.

---

## The screens

### Registry — your FOMs

**Register FOM** asks which standard your model follows *first*, because the answer decides which
files it needs:

- **IEEE 1516** — one `.xml`, or the modules of one. **Add Files** puts what you pick
  on a list; press it again to add more, from a different folder if that is where they live. Files
  come back off the list with the **✕** on their row or the Delete key, and **↑**/**↓** set the order
  they are joined in. Nothing is read until you press **Register**, so the list is yours to rearrange first.
- **HLA 1.3** — the `.fed` and its `.omt` (or `.omd`). Pick the FED and a matching OMT in the same
  folder is filled in for you. The pair becomes **one** entry: structure from the FED, datatypes and
  the rest of the attribute table from the OMT. Where they disagree, the FED wins.

A FED can be registered on its own, with a warning: the entry has no datatypes, so a comparison cannot
confirm that the layout of the data matches.

Where the two files have drifted apart, the app says so rather than quietly picking one — an OMT
that documents classes the FED never declares, or a FED carrying classes the OMT never mentions,
shows up under **Problems**.

Both readers are forgiving. An unterminated string in a 1.3 file throws off bracket counting for the
rest of the file; the reader notices, falls back to finding individually balanced `(Class`,
`(Interaction` and datatype blocks, and recovers the model, reporting the damage under **Problems**. The
XML reader matches elements by local name, so any 1516 namespace (or none, or a prefix) works, and
reads each value from either an XML attribute or a child element, since tools write the DIF both
ways.

Several 1516 files on the list are the **modules of one FOM**, never one entry each. They are
merged in the order shown, bases first, and you are asked where to save the result. That saved file
is what gets registered, so reading the entry again re-reads the whole model. Avoid registering a lone
module: compared against a complete FOM, the other modules' attributes show up as deletions.
Register unrelated FOMs one at a time.

The entry remembers the module **file names** it was joined from, not their paths — paths stop
being true the moment somebody moves the files. Two modules from different folders that share a name
are allowed, and the dialog says so, but the entry will not be able to tell you which was which.

Everything the reader understood goes into the database — not as one lump, but as proper rows, one
table per part of the model. The list shows each FOM's **Name**, **Standard**, how many **Object
Classes** and **Interactions** it holds, when it was **Registered**, and its **Status**: whether the file
is missing or has changed, or how many errors or warnings reading it gave. Click a column heading to sort.

The panel on the right describes the FOM you choose: its files, its version, how many of each thing it
holds, and the modules it was joined from. When reading it gave any warnings or errors, a **Problems**
choice appears beside **About**, with their number in amber, or in red when any is an error. It gathers
them by kind and says what each kind means, with the file and line where they are known. A FOM without
problems shows no such choice.

The buttons at the bottom are **Read Again** (read the file again and update the registry), **Rename**
(change its name and short name), **Open Folder**, **Copy Path** and **Unregister** (which removes the
entry, never the file).

When a FOM cannot be registered, the app says why and what to do next. If a module is missing, or the
modules disagree, you can go straight back to the files you chose and change them.

**Double-click any FOM** to explore it. Four buttons at the top choose what to list: **Object Classes**,
**Interactions**, **Data Types** and **Other**, which has the smaller tables such as dimensions, tags and
notes. **Find any name** searches all four at once, inside classes and types too, and the number on each
button says how many matches it has.

Select a class and its attributes fill the middle: the ones it declares first, then those it inherits,
under the name of the class they come from. The panel on the right describes the attribute you select:
what the FOM says it is for, its type with the fields inside it, how it is sent, who can own it, and the
rest of what the file states.

A type's name in blue opens that type: its fields, choices or values with their sizes, what it is stored
as, its range and byte order, and what uses it. Follow types as deep as you like; **Back** retraces every
step. A type the file does not define says whether the HLA standard defines it or nothing does.

**Export** opens a window first, then writes an `.xlsx` workbook. You always get two sheets, *Object Class
Hierarchy* and *Interaction Class Hierarchy*. Each lays the tree out as a staircase: a class's name sits
in the column matching its depth, so `HLAobjectRoot` is in **Level 1**, `Crew` in **Level 2** and `Rigger`
in **Level 3**. The writer is hand-rolled against the SpreadsheetML schema, so the app takes no Office
dependency.

**Sheet Layout** shapes those two sheets, with a preview of the first rows:

- **Start At** — the shallowest level shown. Classes above it are left out, with their columns.
- **Full Name**, **Level Number**, **Sharing**, and **Attribute Counts** (**Parameter Counts** for
  interactions: declared, inherited and total) — each column can be left off.
- **Rows for Parent Classes** — cleared, a class with subclasses gets no row of its own; its name stays
  in its level column, merged down beside its subclasses.

None of these changes a number: the level stays the class's depth in the FOM, and the inherited counts
still include what a left-out ancestor contributes.

**Also List the Attributes of These Classes** adds a sheet with one row per attribute of each class you
tick (or per parameter, for interactions): the class, the attribute, the class that declared it, whether
it was inherited, and every column of the OMT. Nothing is merged there, so it sorts and filters. Ticking a
class also ticks the classes under it; after that each stands alone. While you search, **Tick Matches**
and **Untick Matches** act on what the search found. The line at the bottom says how many sheets you
will get.

The status says **File changed** when the file on disk no longer matches the one you registered, and
**File missing** when it is not there. Either way you can still explore and compare the FOM, because the
app works from its own copy rather than re-reading the file. To bring a changed file up to date, choose
**Read Again**. If the file has moved, choose **Find the File** and show where it is now; the second file of
an HLA 1.3 pair is found too when it moved to the same folder.

### Compare — what differs

Pick two registered FOMs at the top. The comparison follows your choices, so there is nothing to
press; the button between the two swaps them.

The two are called **A** and **B** from here on, as labelled at the top. Sentences use the **short names** you
gave the FOMs when registering them, or their full names if you gave none.

**The list on the left** has every object class of either FOM, or every interaction. Classes with the
same full name are matched for you. Beside each is the number of attributes **To Check**: those whose layout
differs or could not be confirmed, and those only one FOM has. A class only one FOM has says which. Search
the list, narrow it with the drop-down, or select **To Check** to put the most work first.

**The class you select** opens beside its match, with one row per attribute, inherited ones included, and
what needs work at the top. The **Difference** column says what is not the same:

| Difference | What it means for you |
| --- | --- |
| **Layout** | The bytes differ, and both types are marked. **Plan a conversion.** |
| **Could Not Confirm** | A type, size or count is missing or unclear in one of the files, so the app cannot tell. Check it yourself. |
| **Only in A** or **Only in B** | Data with nowhere to go, or nothing to fill it. |
| Ownership, Delivery and the like | The same bytes under other rules: who may own it, or how and when it is sent. |
| Same | Nothing to do, even where the type name changed. |

The buttons above the rows narrow the list. **Difference** has every attribute whose layout or other details
differ, so one that could not be confirmed can be there too. A button with nothing to show is left out.

**Select a row** and the panel on the right says in words what differs, and shows both types with the
differing fields highlighted. Select a type to look inside it, and **Back** to return. For an attribute
only one FOM has, the panel says when the other FOM carries a field of that name inside another
attribute, such as `Orientation` inside `Spatial`.

**When you know what the files do not say**, select the attribute and choose **Mark as Same** or **Mark as
Different**. The answer covers every attribute and parameter that uses the same two types with the same
count, or only that attribute when a file gives it no type. It reads
**Confirmed Same** or **Confirmed Different** so it is never taken for something the files state. It is kept in
the registry file, for that pair of FOMs, until you choose **Undo**. If either type is later defined
differently, the app asks again. Unregistering a FOM drops its answers.

**A class with no match**, or one matched to the wrong class, can be compared with any other: select
the button beside its name and choose. When a new version of a FOM reworks its class hierarchy, which
new class your old one becomes is a judgement only you can make.

HLA 1.3 never states the size of an enumeration, so against an IEEE 1516 FOM those attributes read
**Could Not Confirm**. So does everything in a `.fed` registered without its `.omt`, which has no
datatypes at all.

**Export** writes the rows on screen to Excel, side by side. Each FOM gets its own
staircase — a name sits in the column matching its depth, so the attribute is in **Level 1**, its
record's fields in **Level 2** and the fields inside those in **Level 3**, exactly as the class
hierarchy sheet lays out a class tree. The datatype and its resolved encoding follow each staircase,
and two empty columns separate FOM A's half from FOM B's. With version 1 and version 2 of the test
harbour FOM (see [Test data](#test-data)) and `Vessel` picked on both sides:

```
FOM A · Harbour v1 · HLAobjectRoot.Vessel             FOM B · Harbour v2 · HLAobjectRoot.Vessel
Level 1         Level 2    DataType        Encoding   Level 1         Level 2    DataType        Encoding
PassengerCount             HLAinteger16BE  int:16     PassengerCount             HLAinteger32BE  int:32
Position                   BerthPosition   record(…)  Position                   BerthPosition   record(…)
                Latitude   HLAfloat64BE    float:64                   Latitude   HLAfloat64BE    float:64
```

The two halves share their rows, so the fold down the middle of the sheet *is* the comparison: read
across a row to see whether the same bytes arrive on the other side, and down a level to see where
inside a record they stop agreeing. Where one side has an attribute the other does not, that side's
**Level 1** cell reads `Attribute not found` and the rest of its half stays blank. With a class
chosen on only one side nothing is marked missing at all — nothing was looked for.

Nested fields are lined up **by name first**, then — for record fields only — **by position**, because
field order is what places the bytes. A pairing inferred from position always says so in the **Note**
column, so you can tell what the FOM asserts from what the sheet worked out. A version step that
renames `X`/`Y`/`Z` to `East`/`North`/`Up` still lines up, and still tells you it guessed. The Note
column also carries the reason wherever the walk stopped early, and says when a result was marked by hand.

Enumerator values and a simple type's representation are left out: the attribute's own Encoding
column already *is* the representation, and a single enumeration can declare hundreds of values.

<details>
<summary><b>Why it compares bytes instead of names</b></summary>

Datatype names are looked up in each FOM's own datatype tables and boiled down to what they actually
are — `uint:32`, `array(char:8,n)`, `record(float:64,float:64,float:64)` — and *those* are what get
compared.

Names alone are misleading across a 1.3 → 1516 move, which renames nearly everything:
`short`→`HLAinteger16BE`, `long`→`HLAinteger32BE`, `double`→`DraughtMetres` are all the same bits.
Units, resolution, accuracy and field *names* are left out of the resolved form; field **order**,
array **length**, structure and signedness stay in.

- **Enumerations resolve to their representation.** The enumerator list says which values are legal,
  not how wide they are, so a 1.3 `boolean` retyped to a one-octet 1516 enumeration is not a change.
- **The 1.3 `boolean` is `uint:8`.** The MIM's `HLAboolean` (over `HLAinteger32BE`) still comes out
  as 32 bits.
- **The MIM datatypes are built in**, so 1516 types derived from them resolve even though the FOM
  doesn't declare them.
- **HLA 1.3 counts are read.** A record field written as `octet` with a count of `11` is eleven bytes,
  the same as a 1516 array of eleven.
- **The same fields in another order are a difference**, even when they are the same size: a longitude
  would be read as a latitude. A field that was only renamed is not.
- **Variant alternatives are matched by the value that chooses them**, not by the order they are listed in.
- **Named encodings count.** `HLAfixedArray` against `HLAvariableArray` differs. An encoding with a name
  of the FOM's own cannot be confirmed against another.
- **Attributes are the full inherited set**, which is what a federate publishing the class deals
  with.

</details>

#### Comparing HLA 1.3 with IEEE 1516

The two standards write the same things differently, so these are treated as equal:

- **Root names** — `ObjectRoot` and `HLAobjectRoot`, `InteractionRoot` and `HLAinteractionRoot`,
  `privilegeToDelete` and `HLAprivilegeToDeleteObject`, `Manager` and `HLAmanager`
- **Delivery and order** — `reliable` and `HLAreliable`, `timestamp` and `TimeStamp`, and so on
- **Sharing and ownership** — `IR` and `PublishSubscribe`, `TA` and `DivestAcquire`, and so on

A detail that only one of the files states is not reported as a difference.

### Settings — the app rather than the FOMs

- **Registry File.** The file that is open, how many FOMs it holds and its folder. **Open Another File**
  switches to a different one, and **Create New File** starts an empty one.
- **Password.** Whether the file has a password and how it is encrypted, with **Set Password**,
  **Change Password** and **Remove Password** (see [Passwords](#passwords)).
- **Appearance.** **Same as Windows**, **Light** or **Dark**.
- **About.** The version and the date it was built. New versions are published on GitHub: **Open Releases
  Page** opens it in your browser, and **Copy Link** copies its address. The app never checks for updates
  or connects to the internet by itself.

---

## Where your data lives

### The registry file

Everything you register goes into a single database file. The app asks which one to use rather than
assuming, and remembers your answer in `config.json` beside the exe — along with the files you
used before it, whether you left the sidebar collapsed, and which theme you chose.

| Situation | What happens |
| --- | --- |
| First run | You are asked where it should go: **Create** makes `hlafomreader.db` beside the exe, **Save Elsewhere** lets you choose, and **Open Existing File** uses one you have. |
| A file is remembered | It opens straight away. |
| Remembered but the file is gone | You are told, and can open another or create one. It never quietly creates a replacement, because a missing file usually means a disconnected drive rather than a fresh start. |
| Started with `--db <path>` | That file is used, ignoring the config, and is remembered afterwards. |

**Create New File** over a file that already exists asks first, in the save dialog. If you confirm, the
old file goes to the Recycle Bin, together with its `-wal` and `-shm` files, so it can still be
restored.

`config.json` has to live outside the database because it is read *before* any database is open — it
is what names the database to open. Switch files at any time with **Open Another File** on
the **Settings** screen.

### Those `-wal` and `-shm` files

You will see `hlafomreader.db-wal` and `hlafomreader.db-shm` appear beside your database. They are
normal: they are the database's working files, not something the app leaves behind. Writes land in
the `-wal` file first and are folded back into the main file at checkpoints; the `-shm` file is the
index that lets readers find their way around it. This is what stops a read from blocking while a
write is in flight.

Two practical consequences:

- **When you copy or back up a registry file, take all three files** — unless the app is closed. The `-wal`
  can hold recent registrations that have not reached the `.db` yet.
- They usually disappear on their own when the app closes cleanly. After a crash they linger, and
  are sorted out the next time the file is opened. Do not delete them by hand unless the app shut
  down properly, or you may throw away real data.

### Passwords

A registry file can be encrypted with one of two schemes:

- **AEGIS-256** — the default, and the recommended one. Each password guess costs real memory as
  well as time.
- **SQLCipher** — what earlier builds wrote, and what other SQLCipher tools can open.

An encrypted file asks for its password when it opens, until you get it right, open another file or
exit. From **Settings**:

- **Set Password** encrypts the file. **Encryption Type**, folded away in the window, lets you choose the
  scheme.
- **Change Password** changes the password, the encryption type, or both. Leave the new password blank to
  keep the current one.
- **Remove Password** stops encrypting the file.

Changing and removing ask for the current password first, and a wrong one is caught in the window before
anything changes. Setting or removing a password, and changing the encryption type, write a converted copy
and replace the original only once that copy opens correctly; the swap is a single step, and no backup copy
is left beside the file. Changing only the password re-encrypts the file in place.

Because of the `-wal` file above, each of these folds it back into the main file and clears both
working files first — otherwise the database would be left holding working files written under the
old password, which it could not read.

---

## For developers

### How the model is stored

The schema is versioned (currently version 8), foreign keys are on, and the database runs in WAL
mode. A file from an older build is upgraded in place when it opens; one written by a newer build
is refused with a message asking for the newer app. Parsed content is spread across `Foms`,
`FomIdentificationValues`, `ObjectClasses`, `ObjectAttributes`, `AttributeDimensions`,
`InteractionClasses`, `InteractionParameters`, `InteractionDimensions`, `DataTypes`,
`DataTypeMembers`, `Dimensions`, `RoutingSpaces`, `RoutingSpaceDimensions`, `Transportations`,
`Synchronizations`, `UpdateRates`, `Switches`, `Tags`, `FomNotes`, `TimeRepresentation` and
`Diagnostics`, with `Ordinal` columns preserving document order so a reload reproduces the file
faithfully. Diagnostics are stored with their category by name, so a reordering of the library's
category enum cannot change what a stored row means. `LayoutConfirmations` holds what the user
marked by hand, and moves with an entry when its file is read again. `SchemaVersion` completes the
schema, with a `Comparisons` table that earlier builds wrote to and this one leaves alone. A test asserts the round trip is diff-clean — a FOM read back out of SQLite must compare
identical to the one that went in.

Encryption comes from SQLite3 Multiple Ciphers: Core references `Microsoft.Data.Sqlite.Core` plus
`SQLite3MC.PCLRaw.bundle` rather than the all-in-one `Microsoft.Data.Sqlite` package, and calls
`Batteries_V2.Init()` before the first connection. Never add a second SQLitePCLRaw bundle (such as
`bundle_e_sqlite3` or `bundle_e_sqlcipher`): two bundles fight over which native library is loaded.

- **AEGIS-256** is keyed through Argon2id and is the default scheme for new passwords.
- **SQLCipher** is pinned to SQLCipher 4's defaults (`cipher = 'sqlcipher'`, `legacy = 4`), so files
  stay readable by SQLCipher 4 tools and by earlier builds.
- An existing encrypted file is tried with AEGIS-256 first, then SQLCipher.
- The scheme and key are given with `PRAGMA cipher` / `PRAGMA key` (and `PRAGMA rekey`), not the
  connection string's `Password`, which would key the file with the library's default scheme.
- Connection pooling is switched **off**: a pooled connection returns to the pool with its key still
  applied.

### Project layout

The FOM object model, the parsers for both standards, FED/OMT and module merging, the completeness
check and the standard datatype tables live in the shared library `Lxn.Hla.Fom` (see
[Build and run](#build-and-run)). Core reads FOMs through the library's `FomLoader` and keeps only
what is specific to this app.

```
HLAFomReader.slnx
├─ src/HLAFomReader.Core          net10.0 class library, no WPF dependency; references Lxn.Hla.Fom
│  ├─ Comparison/               comparing two FOMs: datatype resolution, matching classes and
│  │                            attributes, and telling layouts apart
│  ├─ Registry/                 the database: schema and upgrades, encryption, storing and reading FOMs
│  ├─ Reporting/                the Excel exports and the hand-rolled .xlsx writer
│  └─ Serialization/            writes a compiled (merged) FOM back out as IEEE 1516 XML
├─ src/HLAFomReader.App           net10.0-windows WPF app
│  ├─ Themes/                   the light and dark palettes and the control styles
│  ├─ Views/                    windows, screens and dialogs
│  ├─ ViewModels/               one view model per screen or dialog
│  ├─ Infrastructure/           hand-rolled MVVM, dialogs, theme switching, build information
│  └─ Converters/               XAML value converters
├─ tests/HLAFomReader.Core.Tests  xunit — readers, comparison, the database, exports
├─ tests/HLAFomReader.App.Tests   xunit — builds the shell and every screen on an STA thread and
│                               fails on any WPF binding or missing-resource error
├─ tests/Shared/                  TestData.cs, which both test projects use to find the test FOMs
└─ tests/TestData/                the made-up FOMs the tests read (see Test data below)
```

### Build and run

The build references the shared FOM library `Lxn.Hla.Fom` and compiles it from source, from a sibling
folder `../hla-fom-lib` beside this repository. Clone both side by side:

```bash
git clone https://github.com/luxcan/hla-fom-reader.git
git clone https://github.com/luxcan/hla-fom-lib.git
cd hla-fom-reader
```

With the library cloned elsewhere, point the build at it with
`-p:LxnHlaFomRoot=<absolute-path-to-hla-fom-lib>` (a relative path is resolved from
`src/HLAFomReader.Core/`, not from the current directory). Without it the build stops with
"Lxn.Hla.Fom not found at '<path checked>'". The library is still changing, so its latest `main` can
run ahead of this repository. Do not build the two repositories at the same moment: they share the
library's `artifacts/` output folder.

```bash
dotnet build HLAFomReader.slnx
```

```bash
dotnet run --project src/HLAFomReader.App
```

```bash
dotnet test
```

### Publishing a standalone exe

Produces a single `publish/win-x64/HLAFomReader.exe` (roughly 60–70 MB with compression) that runs
on any 64-bit Windows machine with **no .NET installed** — copy it anywhere and double-click it.

```bash
dotnet publish src/HLAFomReader.App/HLAFomReader.App.csproj -p:PublishProfile=win-x64
```

> **Do not delete `publish/` before republishing.** The app keeps `config.json` and its database
> *beside the executable*, so if you run the exe straight out of `publish/win-x64/` then wiping that
> folder destroys your registry file. Publishing over the top replaces the exe and leaves the data alone;
> just close the app first so the file is not locked.
>
> Better still, copy `HLAFomReader.exe` somewhere stable — `C:\Tools\HLAFomReader\` — and run it
> there. Then the build output and your data are never the same folder.

If the target machines already have the **.NET 10 Desktop Runtime**, this builds a ~3 MB exe in
`publish/win-x64-fd/` instead:

```bash
dotnet publish src/HLAFomReader.App/HLAFomReader.App.csproj -p:PublishProfile=win-x64-framework-dependent
```

Both profiles live in `src/HLAFomReader.App/Properties/PublishProfiles/`. Three things there are
deliberate and should not be "fixed":

- **`PublishTrimmed` is not set.** WPF does not support trimming; enabling it yields a binary that
  builds fine and then dies at runtime on XAML type resolution. That is why the self-contained
  output is large; `EnableCompressionInSingleFile` is on to bring it down, at the cost of a slightly
  slower first start.
- **`IncludeNativeLibrariesForSelfExtract` is on.** The SQLite bundle ships a native
  `sqlite3mc.dll`; without this it is left loose beside the exe instead of being bundled inside it.
- **`IncludeAllContentForSelfExtract` is not set.** It would make the exe unpack itself to a
  temporary folder and run from there, which is where `config.json` and the default database would
  then be written and lost.

`ReadyToRun` is enabled for faster startup, and both the app and Core build with embedded PDBs, so
the publish output is exactly one file. The version shown on the exe's Details tab in Explorer comes
from the `Version` / `FileVersion` properties in `HLAFomReader.App.csproj` — bump them there before
handing a build to anyone, so two copies can be told apart.

Publishing occasionally fails with `MC2000: Access to the path ...obj\Release\...\HLAFomReader.dll is
denied`, and leaves the **old exe in place without saying so**. A leftover MSBuild process is holding
the markup compiler's temporary assembly. Run `dotnet build-server shutdown`, delete the 0-byte DLL
it named, and publish again — then check the exe's timestamp before believing it worked.

### Theme

The palettes, control metrics and per-state colour mapping come from the *Precision* design handoff.
`Themes/Precision.Light.xaml` and `Themes/Precision.Dark.xaml` are the handoff's two dictionaries
plus a handful of app-specific keys — the diff vocabulary (`StatusChanged`, `StatusRemoved`,
`StatusAdded`, `StatusNeutral`, their on-surface text variants) and the `Scrim` behind a modal.
`Themes/Controls.xaml` recreates the handoff's per-control state tables as WPF `Style` /
`ControlTemplate`. The theme is chosen on the Settings screen,
and set in exactly one place: a second switch elsewhere, such as on the sidebar, would be one more
control to keep in step with the first.

Four rules keep the pair working, and each of them fails silently rather than at build time:

- **Both dictionaries expose an identical key set.** A style is written once against the key names,
  so a key added to one direction and not the other is a control that renders in one theme and
  disappears in the other. `ThemeTests.TheTwoDirectionsExposeTheSameKeys` is what catches that.
- **Every themed brush is referenced with `{DynamicResource}`.** `ThemeManager.Apply` swaps the
  merged dictionary; a `{StaticResource}` was resolved once at load and keeps painting whichever
  theme happened to be merged at startup. Only the metrics — corner radius, control height, font
  sizes — are `{StaticResource}`, because they are the same in both.
- **The brushes are never recoloured in place.** That shortcut looks tempting and throws: WPF
  freezes a `Freezable` used as a `Setter` value when the style is sealed.
- **Exactly one theme dictionary stays merged.** WPF searches merged dictionaries in reverse order,
  so a stale one left behind sits *after* the new theme and quietly outvotes it — the app writes the
  new setting to disk and does not change colour. `ThemeManager` appends the new dictionary and
  removes every other one, recognising them by a marker key rather than by file name, and
  `ThemeTests` counts what is left.

A colour that works as a chip fill is not automatically a colour that works as text. In the dark
theme one value does both jobs; in the light theme the fills stay bright and carry near-black
labels, and the text variants are darkened to hold contrast on white.

There is no `MessageBox` anywhere in the app, and adding one would undo a good deal of this. A Win32
message box is drawn by the shell rather than by the application, so it cannot follow the theme at
all — it was the single surface that still looked like a different program. `Views/MessageWindow`
replaces it with the same chrome as every other dialog, and `MessageWindow.Show` falls back to a
real `MessageBox` only when the themed window cannot be built, which is the fatal-error path where
delivering the message matters more than how it looks.

`ThemeManager` reads the Windows preference
(`HKCU\…\Themes\Personalize\AppsUseLightTheme`) until the user chooses Light or Dark, which
`config.json` then remembers, and applies it in `OnStartup` before any window exists — including the
first-run window and the password prompt, which can both be the first thing anyone sees.

### Test data

The tests read small, **made-up** FOMs kept in `tests/TestData`: Kestrel Bay, an invented harbour,
written as an HLA 1.3 FED with its OMT, as IEEE 1516-2000 and as IEEE 1516-2010, plus a version 2 of
the 2010 file with twelve deliberate changes. No real federation, product or organisation is behind
any of it, so the files are committed and the tests need no private FOM files of your own.
`tests/TestData/README.md` lists every class, attribute and datatype in them, and every difference
between the two versions, so a test can assert exact values.

Real object models are never committed: they can be vendor-supplied, customer-specific or
export-controlled. `.gitignore` excludes `.fed`, `.omt`, `.omd`, `.fdd`, `.xml`, `.fom` and `.db`
files (and the database's `-wal`/`-shm` files) everywhere except `tests/TestData`. A `samples/`
folder is for your own local files and stays ignored.

A few extra tests read real FOMs as well, but only when the `HLAFOMREADER_REAL_FOMS` environment
variable points at a folder of them; they search that folder by extension or file name. With the
variable unset, or pointing at a folder that does not exist, those tests say so in the test log and
pass.

To try the app on the test data, register the four FOMs in `tests/TestData` (the `.fed` with its
`.omt`), then compare:

- `Harbour-1516-2010.xml` vs `Harbour-1516-2010-v2.xml` — same standard, one version apart, twelve
  deliberate changes
- `Harbour-1.3.fed` vs `Harbour-1516-2010.xml` — the cross-generation case
- `Harbour-1516-2000.xml` vs `Harbour-1516-2010.xml` — 1516-2000 against Evolved

---

## Known gaps

What is not right yet. Worth reading before trusting a clean result.

**HLA 1.3 enumerations carry no declared width.** A 1.3 OMT lists the allowed values but never says
how big the enumeration is, so its enumerations come out as unknown. The width could sometimes be
guessed from a name suffix such as `Enum32`, but that is a naming habit rather than anything the
standard promises, so it is deliberately not guessed.
