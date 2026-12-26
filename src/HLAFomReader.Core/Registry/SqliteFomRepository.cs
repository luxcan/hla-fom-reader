using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using HLAFomReader.Core.Comparison;
using Lxn.Hla.Fom.Model;
using Microsoft.Data.Sqlite;

namespace HLAFomReader.Core.Registry;

/// <summary>
/// SQLite-backed <see cref="IFomRepository"/>. Documents are stored relationally — one table per
/// OMT table — so the registry can list, count and query FOMs without re-parsing the source files.
/// The connection is opened once and held for the lifetime of the instance.
/// </summary>
/// <remarks>
/// Threading contract: all public members are serialised on a single gate; the repository is safe
/// to share across threads but performs one operation at a time. A <see cref="SqliteConnection"/>
/// is not thread-safe, so every public entry point takes <c>_gate</c> for the whole operation —
/// including draining a reader — and delegates to a private <c>…Core</c> method that assumes the
/// gate is already held. The gate is not reentrant: inside the class, call the <c>…Core</c> method,
/// never the public wrapper.
/// </remarks>
public sealed class SqliteFomRepository : IFomRepository {
    /// <summary>Kind discriminators for <c>FomIdentificationValues</c>.</summary>
    private const string KindKeyword = "Keyword";
    private const string KindPoc = "Poc";
    private const string KindUseHistory = "UseHistory";

    /// <summary>Kind discriminators for <c>DataTypes</c>.</summary>
    private const string KindBasic = "Basic";
    private const string KindSimple = "Simple";
    private const string KindEnumerated = "Enumerated";
    private const string KindArray = "Array";
    private const string KindFixedRecord = "FixedRecord";
    private const string KindVariantRecord = "VariantRecord";

    /// <summary>Kind discriminators for <c>DataTypeMembers</c>.</summary>
    private const string KindEnumerator = "Enumerator";
    private const string KindField = "Field";
    private const string KindAlternative = "Alternative";

    /// <summary>
    /// What separates one name from the next in <c>Diagnostics.RelatedElements</c>: a newline, as for
    /// <see cref="FomRegistryEntry.ModuleSeparator"/>, since no element or file name contains one.
    /// </summary>
    private const char RelatedElementSeparator = '\n';

    /// <summary>Guards against a malformed class tree recursing forever.</summary>
    private const int MaxClassDepth = 512;

    /// <summary>
    /// Serialises every public operation. Held for the whole of an operation, so no reader is ever
    /// left open — and no lazily-evaluated sequence ever returned — outside the lock.
    /// </summary>
    private readonly object _gate = new();

    private readonly SqliteConnection _connection;
    private bool _disposed;

    /// <inheritdoc />
    public EncryptionScheme? Encryption { get; }

    /// <summary>
    /// Opens (creating if necessary) the store and brings its schema up to date.
    /// </summary>
    /// <param name="databasePath">
    /// Path to the database file, or null for <see cref="FomDatabase.DefaultDatabasePath"/>.
    /// </param>
    /// <param name="password">
    /// Key unlocking the file. Null or empty means a plaintext store, which is the default and what
    /// every pre-encryption call site gets.
    /// </param>
    /// <param name="newFileScheme">How a store created here with a password is encrypted.</param>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">
    /// The store is encrypted and <paramref name="password"/> is wrong or missing.
    /// </exception>
    public SqliteFomRepository(string? databasePath = null, string? password = null,
        EncryptionScheme newFileScheme = FomDatabase.DefaultScheme) {
        DatabasePath = string.IsNullOrWhiteSpace(databasePath)
            ? FomDatabase.DefaultDatabasePath
            : databasePath;

        _connection = FomDatabase.Open(DatabasePath, password, newFileScheme, out var scheme);
        Encryption = scheme;
        try {
            FomDatabase.EnsureSchema(_connection);
        } catch {
            _connection.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public string DatabasePath { get; }

    // ---------------------------------------------------------------------------------------
    // Hashing
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// Lowercase hex SHA-256 of the file's bytes, or null when the file cannot be read.
    /// Used to detect that a registered FOM has changed on disk.
    /// </summary>
    /// <param name="filePath">Path of the file to hash.</param>
    public static string? ComputeFileHash(string filePath) {
        if (string.IsNullOrWhiteSpace(filePath))
            return null;

        try {
            // FileShare.ReadWrite so a FOM still open in an editor can still be hashed.
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        } catch (Exception ex) when (ex is IOException
                                        or UnauthorizedAccessException
                                        or ArgumentException
                                        or NotSupportedException
                                        or System.Security.SecurityException) {
            return null;
        }
    }

    // ---------------------------------------------------------------------------------------
    // Registry queries
    // ---------------------------------------------------------------------------------------

    /// <inheritdoc />
    public IReadOnlyList<FomRegistryEntry> ListEntries() {
        lock (_gate)
            return ListEntriesCore();
    }

    /// <summary>Body of <see cref="ListEntries"/>; the caller must already hold <c>_gate</c>.</summary>
    private IReadOnlyList<FomRegistryEntry> ListEntriesCore() {
        ThrowIfDisposed();

        var entries = new List<FomRegistryEntry>();
        Query(
            EntrySelectSql + " ORDER BY RegisteredUtc DESC, Id DESC;",
            reader => entries.Add(ReadEntry(reader)));

        // A second pass rather than a join: an entry has few dependencies and most have none, so
        // this is a handful of indexed lookups against a list already in hand.

        return entries;
    }

    /// <inheritdoc />
    public FomRegistryEntry? GetEntry(long id) {
        lock (_gate)
            return GetEntryCore(id);
    }

    /// <summary>Body of <see cref="GetEntry"/>; the caller must already hold <c>_gate</c>.</summary>
    private FomRegistryEntry? GetEntryCore(long id) {
        ThrowIfDisposed();

        FomRegistryEntry? entry = null;
        Query(
            EntrySelectSql + " WHERE Id = @id;",
            reader => entry ??= ReadEntry(reader),
            ("@id", id));

        return entry;
    }

    /// <inheritdoc />
    public FomRegistryEntry? FindByPath(string filePath) {
        lock (_gate)
            return FindByPathCore(filePath);
    }

    /// <summary>Body of <see cref="FindByPath"/>; the caller must already hold <c>_gate</c>.</summary>
    private FomRegistryEntry? FindByPathCore(string filePath) {
        ThrowIfDisposed();
        if (string.IsNullOrWhiteSpace(filePath))
            return null;

        const string sql = " WHERE FilePath = @path COLLATE NOCASE LIMIT 1;";
        var fullPath = NormalizePath(filePath);

        FomRegistryEntry? entry = null;
        Query(EntrySelectSql + sql, reader => entry ??= ReadEntry(reader), ("@path", fullPath));

        if (entry is null && !string.Equals(fullPath, filePath, StringComparison.Ordinal)) {
            // Fall back to the caller's spelling: the row may have been written from a path
            // that does not normalise to the same string (a mapped drive or UNC alias).
            Query(EntrySelectSql + sql, reader => entry ??= ReadEntry(reader), ("@path", filePath));
        }

        return entry;
    }

    /// <inheritdoc />
    public void Rename(long id, string displayName, string? shortName) {
        lock (_gate)
            RenameCore(id, displayName, shortName);
    }

    /// <summary>Body of <see cref="Rename"/>; the caller must already hold <c>_gate</c>.</summary>
    private void RenameCore(long id, string displayName, string? shortName) {
        ThrowIfDisposed();
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("A display name is required.", nameof(displayName));

        Execute("UPDATE Foms SET DisplayName = @name, ShortName = @shortName WHERE Id = @id;",
            ("@name", displayName.Trim()),
            ("@shortName", string.IsNullOrWhiteSpace(shortName) ? null : shortName.Trim()),
            ("@id", id));
    }

    /// <inheritdoc />
    public void Relocate(long id, string filePath, string? companionPath) {
        lock (_gate)
            RelocateCore(id, filePath, companionPath);
    }

    /// <summary>Body of <see cref="Relocate"/>; the caller must already hold <c>_gate</c>.</summary>
    private void RelocateCore(long id, string filePath, string? companionPath) {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var fullPath = NormalizePath(filePath);
        if (FindByPathCore(fullPath) is { } other && other.Id != id)
            throw new InvalidOperationException($"It is registered as {other.DisplayName}. Choose another file.");

        Execute("UPDATE Foms SET FilePath = @path, FileName = @name, CompanionPath = @companion WHERE Id = @id;",
            ("@path", fullPath),
            ("@name", SafeFileName(fullPath)),
            ("@companion", companionPath),
            ("@id", id));
    }

    /// <inheritdoc />
    public void Delete(long id) {
        lock (_gate)
            DeleteCore(id);
    }

    /// <summary>Body of <see cref="Delete"/>; the caller must already hold <c>_gate</c>.</summary>
    private void DeleteCore(long id) {
        ThrowIfDisposed();
        Execute("DELETE FROM Foms WHERE Id = @id;", ("@id", id));
    }

    /// <inheritdoc />
    /// <remarks>
    /// Both source files count. An HLA 1.3 entry was assembled from a <c>.fed</c> and its <c>.omt</c>
    /// together and cannot be rebuilt from either alone, so a vanished companion is reported as
    /// <see cref="FomRegistryEntry.IsMissing"/> and a changed companion as
    /// <see cref="FomRegistryEntry.IsStale"/>, exactly as for the primary file. A single-file entry
    /// has no companion and is judged on its own file only.
    /// <para>
    /// The only public member that stays outside <c>_gate</c>: it inspects the file system and the
    /// entries handed to it, and never touches the connection. Holding the gate here would block a
    /// query behind a slow disk for no benefit. Keep it that way — if this ever needs to read the
    /// database, it has to take the gate like everything else.
    /// </para>
    /// </remarks>
    public void RefreshFileState(IEnumerable<FomRegistryEntry> entries) {
        ArgumentNullException.ThrowIfNull(entries);

        foreach (var entry in entries) {
            if (entry is null)
                continue;

            var primaryExists = !string.IsNullOrWhiteSpace(entry.FilePath) && File.Exists(entry.FilePath);
            var companionExists = !entry.IsPair || File.Exists(entry.CompanionPath!);
            entry.IsMissing = !primaryExists || !companionExists;

            if (entry.IsMissing) {
                // Half a pair says nothing useful about whether the contents have drifted; the
                // entry has to be re-registered from both files regardless.
                entry.IsStale = false;
                continue;
            }

            entry.IsStale = HasChanged(entry.FilePath, entry.FileHash)
                || (entry.IsPair && HasChanged(entry.CompanionPath!, entry.CompanionHash));
        }
    }

    /// <summary>
    /// True when the file at <paramref name="path"/> no longer hashes to
    /// <paramref name="recordedHash"/>.
    /// </summary>
    /// <remarks>
    /// With no recorded hash, or no readable current one, there is nothing to compare against —
    /// report "unchanged" rather than raising a false alarm.
    /// </remarks>
    private static bool HasChanged(string path, string? recordedHash) {
        if (string.IsNullOrEmpty(recordedHash))
            return false;

        var hash = ComputeFileHash(path);
        return hash is not null && !string.Equals(hash, recordedHash, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------------------------------
    // Registration
    // ---------------------------------------------------------------------------------------

    /// <inheritdoc />
    public FomRegistryEntry Register(FomDocument document, string displayName, string filePath,
        string? companionPath = null, IReadOnlyList<string>? composedFrom = null, string? shortName = null) {
        lock (_gate)
            return RegisterCore(document, displayName, filePath, companionPath, composedFrom, shortName);
    }

    /// <summary>Body of <see cref="Register"/>; the caller must already hold <c>_gate</c>.</summary>
    private FomRegistryEntry RegisterCore(FomDocument document, string displayName, string filePath,
        string? companionPath, IReadOnlyList<string>? composedFrom, string? shortName) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("A source file path is required.", nameof(filePath));

        var fullPath = NormalizePath(filePath);
        var fileName = SafeFileName(fullPath);
        var identification = document.Identification;

        // Stored exactly as handed over — the caller picked the pair, and normalising a path that
        // may be a mapped-drive or UNC alias would only make it harder to match back to their file.
        // A blank companion is the same thing as none at all, so it collapses to null.
        var companion = string.IsNullOrWhiteSpace(companionPath) ? null : companionPath;

        var entry = new FomRegistryEntry {
            Key = Guid.NewGuid(),
            DisplayName = ResolveDisplayName(displayName, identification, fullPath, fileName),
            ShortName = string.IsNullOrWhiteSpace(shortName) ? null : shortName.Trim(),
            FilePath = fullPath,
            FileName = fileName,
            Standard = document.Standard,
            SourceNamespace = document.SourceNamespace,
            FileHash = ComputeFileHash(fullPath),
            CompanionPath = companion,

            // Null when there is no companion, and also when there is one that cannot be read right
            // now: an unhashable file is not evidence of a change, and RefreshFileState treats a
            // missing recorded hash as "nothing to compare against" rather than as staleness.
            CompanionHash = companion is null ? null : ComputeFileHash(companion),

            // Joined on a newline: see FomRegistryEntry.ModuleSeparator for why that separator.
            ComposedFrom = composedFrom is { Count: > 0 }
                ? string.Join(FomRegistryEntry.ModuleSeparator, composedFrom)
                : null,

            RegisteredUtc = DateTime.UtcNow,
            LastParsedUtc = DateTime.UtcNow,
            IdentificationName = identification.Name,
            IdentificationType = identification.Type,
            Version = identification.Version,
            Purpose = identification.Purpose,
            ApplicationDomain = identification.ApplicationDomain,
            Description = identification.Description,
            ModificationDate = identification.ModificationDate,
            SecurityClassification = identification.SecurityClassification,
            ObjectClassCount = document.AllObjectClasses().Count,
            AttributeCount = document.AttributeCount,
            InteractionClassCount = document.AllInteractionClasses().Count,
            ParameterCount = document.ParameterCount,
            DataTypeCount = document.DataTypes.AllDataTypes().Count,
            DimensionCount = document.Dimensions.Count,
        };

        ReadFileState(fullPath, entry);
        CountDiagnostics(document, entry);

        using var transaction = _connection.BeginTransaction();

        // Re-registering the same file — which is what Re-parse does — replaces the row, and a
        // replacement must not claim the FOM was first seen today. Keep the original date: it is
        // what the Registered column means, and what the list is ordered by, so resetting it moves
        // the entry to the top as though it were new.
        if (ReadFirstRegisteredUtc(transaction, fullPath) is { } original)
            entry.RegisteredUtc = original;

        // The unique index on FilePath makes replacement the only sane semantic. The previous
        // registration gives up its path here and goes once the new one is in.
        const string replaced = "";
        Execute(transaction, "UPDATE Foms SET FilePath = @replaced WHERE FilePath = @path COLLATE NOCASE;",
            ("@replaced", replaced), ("@path", fullPath));

        entry.Id = InsertWithId(transaction, "Foms",
            ("Key", entry.Key.ToString("D", CultureInfo.InvariantCulture)),
            ("DisplayName", entry.DisplayName),
            ("FilePath", entry.FilePath),
            ("FileName", entry.FileName),
            ("Standard", (int)entry.Standard),
            ("SourceNamespace", entry.SourceNamespace),
            ("FileHash", entry.FileHash),
            ("CompanionPath", entry.CompanionPath),
            ("CompanionHash", entry.CompanionHash),
            ("FileSizeBytes", entry.FileSizeBytes),
            ("FileModifiedUtc", entry.FileModifiedUtc),
            ("RegisteredUtc", entry.RegisteredUtc),
            ("LastParsedUtc", entry.LastParsedUtc),
            ("IdentName", identification.Name),
            ("IdentType", identification.Type),
            ("IdentVersion", identification.Version),
            ("IdentModificationDate", identification.ModificationDate),
            ("IdentSecurityClassification", identification.SecurityClassification),
            ("IdentReleaseRestriction", identification.ReleaseRestriction),
            ("IdentPurpose", identification.Purpose),
            ("IdentApplicationDomain", identification.ApplicationDomain),
            ("IdentDescription", identification.Description),
            ("IdentUseLimitation", identification.UseLimitation),
            ("IdentReference", ModelReferenceText.JoinReferences(identification.References)),
            ("IdentOther", identification.Other),
            ("IdentGlyph", identification.Glyph),
            ("ObjectClassCount", entry.ObjectClassCount),
            ("AttributeCount", entry.AttributeCount),
            ("InteractionClassCount", entry.InteractionClassCount),
            ("ParameterCount", entry.ParameterCount),
            ("DataTypeCount", entry.DataTypeCount),
            ("DimensionCount", entry.DimensionCount),
            ("ErrorCount", entry.ErrorCount),
            ("WarningCount", entry.WarningCount),
            ("ComposedFrom", entry.ComposedFrom),
            ("ShortName", entry.ShortName));

        // What the user confirmed belongs to the FOM, not to one reading of its file. The cascade then
        // sweeps out every other row belonging to the previous registration.
        foreach (var side in new[] { "LeftFomId", "RightFomId" }) {
            Execute(transaction,
                $"UPDATE LayoutConfirmations SET {side} = @id WHERE {side} = (SELECT Id FROM Foms WHERE FilePath = @replaced);",
                ("@id", entry.Id), ("@replaced", replaced));
        }

        Execute(transaction, "DELETE FROM Foms WHERE FilePath = @replaced;", ("@replaced", replaced));

        WriteIdentificationValues(transaction, entry.Id, identification);
        WriteObjectClasses(transaction, entry.Id, document.ObjectClasses, parentId: null, depth: 0,
            new HashSet<FomObjectClass>(ReferenceEqualityComparer.Instance));
        WriteInteractionClasses(transaction, entry.Id, document.InteractionClasses, parentId: null, depth: 0,
            new HashSet<FomInteractionClass>(ReferenceEqualityComparer.Instance));
        WriteDataTypes(transaction, entry.Id, document.DataTypes);
        WriteDimensions(transaction, entry.Id, document.Dimensions);
        WriteRoutingSpaces(transaction, entry.Id, document.RoutingSpaces);
        WriteTransportations(transaction, entry.Id, document.Transportations);
        WriteSynchronizations(transaction, entry.Id, document.Synchronizations);
        WriteUpdateRates(transaction, entry.Id, document.UpdateRates);
        WriteSwitches(transaction, entry.Id, document.Switches);
        WriteTags(transaction, entry.Id, document.Tags);
        WriteNotes(transaction, entry.Id, document.Notes);
        WriteTime(transaction, entry.Id, document.Time);
        WriteDiagnostics(transaction, entry.Id, document.Diagnostics);

        transaction.Commit();
        return entry;
    }

    /// <summary>Picks the first non-blank of: caller label, modelIdentification name, file stem, file name.</summary>
    private static string ResolveDisplayName(string? displayName, ModelIdentification identification, string fullPath, string fileName) {
        if (!string.IsNullOrWhiteSpace(displayName))
            return displayName.Trim();

        if (!string.IsNullOrWhiteSpace(identification.Name))
            return identification.Name!.Trim();

        string? stem = null;
        try {
            stem = Path.GetFileNameWithoutExtension(fullPath);
        } catch (ArgumentException) {
            // Unusable path characters — fall through to the file name.
        }

        if (!string.IsNullOrWhiteSpace(stem))
            return stem!;

        return string.IsNullOrWhiteSpace(fileName) ? "(unnamed FOM)" : fileName;
    }

    /// <summary>Records size and last-write time, tolerating a file that is gone or unreadable.</summary>
    private static void ReadFileState(string fullPath, FomRegistryEntry entry) {
        try {
            var info = new FileInfo(fullPath);
            if (info.Exists) {
                entry.FileSizeBytes = info.Length;
                entry.FileModifiedUtc = info.LastWriteTimeUtc;
            }
        } catch (Exception ex) when (ex is IOException
                                        or UnauthorizedAccessException
                                        or ArgumentException
                                        or NotSupportedException
                                        or System.Security.SecurityException) {
            entry.FileSizeBytes = 0;
            entry.FileModifiedUtc = null;
        }
    }

    /// <summary>Tallies error and warning diagnostics onto the entry.</summary>
    private static void CountDiagnostics(FomDocument document, FomRegistryEntry entry) {
        foreach (var diagnostic in document.Diagnostics) {
            if (diagnostic.Severity == DiagnosticSeverity.Error)
                entry.ErrorCount++;
            else if (diagnostic.Severity == DiagnosticSeverity.Warning)
                entry.WarningCount++;
        }
    }

    private void WriteIdentificationValues(SqliteTransaction transaction, long fomId, ModelIdentification identification) {
        WriteValueList(transaction, fomId, KindKeyword, identification.Keywords);
        WriteValueList(transaction, fomId, KindPoc, identification.PointsOfContact);
        WriteValueList(transaction, fomId, KindUseHistory, identification.UseHistory);
    }

    private void WriteValueList(SqliteTransaction transaction, long fomId, string kind, IReadOnlyList<string>? values) {
        if (values is null)
            return;

        var ordinal = 0;
        foreach (var value in values) {
            Execute(transaction,
                "INSERT INTO FomIdentificationValues (FomId, Kind, Ordinal, Value) VALUES (@fomId, @kind, @ordinal, @value);",
                ("@fomId", fomId), ("@kind", kind), ("@ordinal", ordinal++), ("@value", value));
        }
    }

    private void WriteObjectClasses(
        SqliteTransaction transaction,
        long fomId,
        IEnumerable<FomObjectClass>? classes,
        long? parentId,
        int depth,
        HashSet<FomObjectClass> visited) {
        if (classes is null || depth > MaxClassDepth)
            return;

        var ordinal = 0;
        foreach (var objectClass in classes) {
            // A parser that accidentally wires a class as its own ancestor must not hang the write.
            if (objectClass is null || !visited.Add(objectClass))
                continue;

            var classId = InsertWithId(transaction, "ObjectClasses",
                ("FomId", fomId),
                ("ParentId", parentId),
                ("Name", objectClass.Name),
                ("QualifiedName", objectClass.QualifiedName),
                ("Sharing", objectClass.Sharing),
                ("Semantics", objectClass.Semantics),
                ("NoteRefs", objectClass.Notes),
                ("Ordinal", ordinal++));

            WriteAttributes(transaction, fomId, classId, objectClass.Attributes);
            WriteObjectClasses(transaction, fomId, objectClass.Children, classId, depth + 1, visited);
        }
    }

    private void WriteAttributes(SqliteTransaction transaction, long fomId, long classId, IEnumerable<FomAttribute>? attributes) {
        if (attributes is null)
            return;

        var ordinal = 0;
        foreach (var attribute in attributes) {
            if (attribute is null)
                continue;

            var attributeId = InsertWithId(transaction, "ObjectAttributes",
                ("FomId", fomId),
                ("ObjectClassId", classId),
                ("Name", attribute.Name),
                ("QualifiedName", attribute.QualifiedName),
                ("DataType", attribute.DataType),
                ("Cardinality", attribute.Cardinality.Text),
                ("Units", attribute.Units),
                ("Resolution", attribute.Resolution),
                ("Accuracy", attribute.Accuracy),
                ("AccuracyCondition", attribute.AccuracyCondition),
                ("UpdateType", attribute.UpdateType),
                ("UpdateCondition", attribute.UpdateCondition),
                ("Ownership", attribute.Ownership),
                ("Sharing", attribute.Sharing),
                ("Transportation", attribute.Transportation),
                ("\"Order\"", attribute.Order),
                ("RoutingSpace", attribute.RoutingSpace),
                ("Semantics", attribute.Semantics),
                ("NoteRefs", attribute.Notes),
                ("Ordinal", ordinal++));

            WriteNameList(transaction,
                "INSERT INTO AttributeDimensions (AttributeId, Ordinal, DimensionName) VALUES (@ownerId, @ordinal, @name);",
                attributeId, attribute.Dimensions);
        }
    }

    private void WriteInteractionClasses(
        SqliteTransaction transaction,
        long fomId,
        IEnumerable<FomInteractionClass>? classes,
        long? parentId,
        int depth,
        HashSet<FomInteractionClass> visited) {
        if (classes is null || depth > MaxClassDepth)
            return;

        var ordinal = 0;
        foreach (var interactionClass in classes) {
            if (interactionClass is null || !visited.Add(interactionClass))
                continue;

            var classId = InsertWithId(transaction, "InteractionClasses",
                ("FomId", fomId),
                ("ParentId", parentId),
                ("Name", interactionClass.Name),
                ("QualifiedName", interactionClass.QualifiedName),
                ("Sharing", interactionClass.Sharing),
                ("Transportation", interactionClass.Transportation),
                ("\"Order\"", interactionClass.Order),
                ("RoutingSpace", interactionClass.RoutingSpace),
                ("Semantics", interactionClass.Semantics),
                ("NoteRefs", interactionClass.Notes),
                ("Ordinal", ordinal++));

            WriteNameList(transaction,
                "INSERT INTO InteractionDimensions (InteractionClassId, Ordinal, DimensionName) VALUES (@ownerId, @ordinal, @name);",
                classId, interactionClass.Dimensions);

            WriteParameters(transaction, fomId, classId, interactionClass.Parameters);
            WriteInteractionClasses(transaction, fomId, interactionClass.Children, classId, depth + 1, visited);
        }
    }

    private void WriteParameters(SqliteTransaction transaction, long fomId, long classId, IEnumerable<FomParameter>? parameters) {
        if (parameters is null)
            return;

        var ordinal = 0;
        foreach (var parameter in parameters) {
            if (parameter is null)
                continue;

            Execute(transaction,
                """
                INSERT INTO InteractionParameters
                    (FomId, InteractionClassId, Name, QualifiedName, DataType, Cardinality, Units,
                     Resolution, Accuracy, AccuracyCondition, Semantics, NoteRefs, Ordinal)
                VALUES (@fomId, @classId, @name, @qualifiedName, @dataType, @cardinality, @units,
                        @resolution, @accuracy, @accuracyCondition, @semantics, @noteRefs, @ordinal);
                """,
                ("@fomId", fomId), ("@classId", classId), ("@name", parameter.Name),
                ("@qualifiedName", parameter.QualifiedName), ("@dataType", parameter.DataType),
                ("@cardinality", parameter.Cardinality.Text), ("@units", parameter.Units),
                ("@resolution", parameter.Resolution), ("@accuracy", parameter.Accuracy),
                ("@accuracyCondition", parameter.AccuracyCondition),
                ("@semantics", parameter.Semantics), ("@noteRefs", parameter.Notes), ("@ordinal", ordinal++));
        }
    }

    private void WriteDataTypes(SqliteTransaction transaction, long fomId, FomDataTypeTables tables) {
        var ordinal = 0;
        foreach (var basic in tables.BasicDataRepresentations) {
            InsertDataType(transaction, fomId, KindBasic, basic, ordinal++,
                size: basic.Size, interpretation: basic.Interpretation, endian: basic.Endian, encoding: basic.Encoding);
        }

        ordinal = 0;
        foreach (var simple in tables.SimpleDataTypes) {
            InsertDataType(transaction, fomId, KindSimple, simple, ordinal++,
                representation: simple.Representation, units: simple.Units,
                resolution: simple.Resolution, accuracy: simple.Accuracy);
        }

        ordinal = 0;
        foreach (var enumerated in tables.EnumeratedDataTypes) {
            var id = InsertDataType(transaction, fomId, KindEnumerated, enumerated, ordinal++,
                representation: enumerated.Representation);

            var memberOrdinal = 0;
            foreach (var enumerator in enumerated.Enumerators) {
                InsertDataTypeMember(transaction, id, KindEnumerator, enumerator, memberOrdinal++,
                    memberValues: enumerator.Values, computedValues: enumerator.HasComputedValues);
            }
        }

        ordinal = 0;
        foreach (var array in tables.ArrayDataTypes) {
            InsertDataType(transaction, fomId, KindArray, array, ordinal++,
                encoding: array.Encoding, elementDataType: array.DataType, cardinality: array.Cardinality.Text);
        }

        ordinal = 0;
        foreach (var fixedRecord in tables.FixedRecordDataTypes) {
            var id = InsertDataType(transaction, fomId, KindFixedRecord, fixedRecord, ordinal++,
                encoding: fixedRecord.Encoding, includeRef: fixedRecord.Include);

            var memberOrdinal = 0;
            foreach (var field in fixedRecord.Fields) {
                InsertDataTypeMember(transaction, id, KindField, field, memberOrdinal++, dataType: field.DataType,
                    cardinality: field.Cardinality.Text, units: field.Units, resolution: field.Resolution,
                    accuracy: field.Accuracy, accuracyCondition: field.AccuracyCondition);
            }
        }

        ordinal = 0;
        foreach (var variant in tables.VariantRecordDataTypes) {
            var id = InsertDataType(transaction, fomId, KindVariantRecord, variant, ordinal++,
                encoding: variant.Encoding, discriminant: variant.Discriminant, discriminantDataType: variant.DataType);

            var memberOrdinal = 0;
            foreach (var alternative in variant.Alternatives) {
                InsertDataTypeMember(transaction, id, KindAlternative, alternative, memberOrdinal++,
                    dataType: alternative.DataType, enumerator: alternative.Enumerator);
            }
        }
    }

    /// <summary>Writes one row of the shared DataTypes table; unused columns stay null for that kind.</summary>
    private long InsertDataType(
        SqliteTransaction transaction,
        long fomId,
        string kind,
        FomNode node,
        int ordinal,
        string? size = null,
        string? interpretation = null,
        string? endian = null,
        string? encoding = null,
        string? representation = null,
        string? units = null,
        string? resolution = null,
        string? accuracy = null,
        string? elementDataType = null,
        string? cardinality = null,
        string? discriminant = null,
        string? discriminantDataType = null,
        string? includeRef = null)
        => InsertWithId(transaction, "DataTypes",
            ("FomId", fomId),
            ("Kind", kind),
            ("Name", node.Name),
            ("QualifiedName", node.QualifiedName),
            ("Size", size),
            ("Interpretation", interpretation),
            ("Endian", endian),
            ("Encoding", encoding),
            ("Representation", representation),
            ("Units", units),
            ("Resolution", resolution),
            ("Accuracy", accuracy),
            ("ElementDataType", elementDataType),
            ("Cardinality", cardinality),
            ("Discriminant", discriminant),
            ("DiscriminantDataType", discriminantDataType),
            ("IncludeRef", includeRef),
            ("Semantics", node.Semantics),
            ("NoteRefs", node.Notes),
            ("Ordinal", ordinal));

    private void InsertDataTypeMember(
        SqliteTransaction transaction,
        long dataTypeId,
        string kind,
        FomNode node,
        int ordinal,
        string? memberValues = null,
        string? dataType = null,
        string? enumerator = null,
        string? cardinality = null,
        string? units = null,
        string? resolution = null,
        string? accuracy = null,
        string? accuracyCondition = null,
        bool computedValues = false)
        => Execute(transaction,
            """
            INSERT INTO DataTypeMembers
                (DataTypeId, Kind, Name, QualifiedName, MemberValues, DataType, Enumerator, Semantics, NoteRefs, Ordinal,
                 Cardinality, Units, Resolution, Accuracy, AccuracyCondition, ComputedValues)
            VALUES (@dataTypeId, @kind, @name, @qualifiedName, @memberValues, @dataType, @enumerator, @semantics, @noteRefs, @ordinal,
                    @cardinality, @units, @resolution, @accuracy, @accuracyCondition, @computedValues);
            """,
            ("@dataTypeId", dataTypeId), ("@kind", kind), ("@name", node.Name),
            ("@qualifiedName", node.QualifiedName), ("@memberValues", memberValues), ("@dataType", dataType),
            ("@enumerator", enumerator), ("@semantics", node.Semantics), ("@noteRefs", node.Notes),
            ("@ordinal", ordinal), ("@cardinality", cardinality), ("@units", units), ("@resolution", resolution),
            ("@accuracy", accuracy), ("@accuracyCondition", accuracyCondition),
            ("@computedValues", computedValues ? 1 : null));

    private void WriteDimensions(SqliteTransaction transaction, long fomId, IEnumerable<FomDimension> dimensions) {
        var ordinal = 0;
        foreach (var dimension in dimensions) {
            Execute(transaction,
                """
                INSERT INTO Dimensions
                    (FomId, Name, QualifiedName, DataType, UpperBound, Normalization, Value, Semantics, NoteRefs, Ordinal)
                VALUES (@fomId, @name, @qualifiedName, @dataType, @upperBound, @normalization, @value, @semantics, @noteRefs, @ordinal);
                """,
                ("@fomId", fomId), ("@name", dimension.Name), ("@qualifiedName", dimension.QualifiedName),
                ("@dataType", dimension.DataType), ("@upperBound", dimension.UpperBound),
                ("@normalization", dimension.Normalization), ("@value", dimension.Value),
                ("@semantics", dimension.Semantics), ("@noteRefs", dimension.Notes), ("@ordinal", ordinal++));
        }
    }

    private void WriteRoutingSpaces(SqliteTransaction transaction, long fomId, IEnumerable<FomRoutingSpace> spaces) {
        var ordinal = 0;
        foreach (var space in spaces) {
            var spaceId = InsertWithId(transaction, "RoutingSpaces",
                ("FomId", fomId),
                ("Name", space.Name),
                ("QualifiedName", space.QualifiedName),
                ("Semantics", space.Semantics),
                ("NoteRefs", space.Notes),
                ("Ordinal", ordinal++));

            WriteNameList(transaction,
                "INSERT INTO RoutingSpaceDimensions (RoutingSpaceId, Ordinal, Name) VALUES (@ownerId, @ordinal, @name);",
                spaceId, space.Dimensions);
        }
    }

    private void WriteTransportations(SqliteTransaction transaction, long fomId, IEnumerable<FomTransportation> transportations) {
        var ordinal = 0;
        foreach (var transportation in transportations) {
            Execute(transaction,
                """
                INSERT INTO Transportations (FomId, Name, QualifiedName, Reliable, Semantics, NoteRefs, Ordinal)
                VALUES (@fomId, @name, @qualifiedName, @reliable, @semantics, @noteRefs, @ordinal);
                """,
                ("@fomId", fomId), ("@name", transportation.Name), ("@qualifiedName", transportation.QualifiedName),
                ("@reliable", transportation.Reliable), ("@semantics", transportation.Semantics),
                ("@noteRefs", transportation.Notes), ("@ordinal", ordinal++));
        }
    }

    private void WriteSynchronizations(SqliteTransaction transaction, long fomId, IEnumerable<FomSynchronization> synchronizations) {
        var ordinal = 0;
        foreach (var synchronization in synchronizations) {
            Execute(transaction,
                """
                INSERT INTO Synchronizations (FomId, Name, QualifiedName, Capability, DataType, Semantics, NoteRefs, Ordinal)
                VALUES (@fomId, @name, @qualifiedName, @capability, @dataType, @semantics, @noteRefs, @ordinal);
                """,
                ("@fomId", fomId), ("@name", synchronization.Name), ("@qualifiedName", synchronization.QualifiedName),
                ("@capability", synchronization.Capability), ("@dataType", synchronization.DataType),
                ("@semantics", synchronization.Semantics), ("@noteRefs", synchronization.Notes), ("@ordinal", ordinal++));
        }
    }

    private void WriteUpdateRates(SqliteTransaction transaction, long fomId, IEnumerable<FomUpdateRate> updateRates) {
        var ordinal = 0;
        foreach (var updateRate in updateRates) {
            Execute(transaction,
                """
                INSERT INTO UpdateRates (FomId, Name, QualifiedName, Rate, Semantics, NoteRefs, Ordinal)
                VALUES (@fomId, @name, @qualifiedName, @rate, @semantics, @noteRefs, @ordinal);
                """,
                ("@fomId", fomId), ("@name", updateRate.Name), ("@qualifiedName", updateRate.QualifiedName),
                ("@rate", updateRate.Rate), ("@semantics", updateRate.Semantics),
                ("@noteRefs", updateRate.Notes), ("@ordinal", ordinal++));
        }
    }

    private void WriteSwitches(SqliteTransaction transaction, long fomId, IEnumerable<FomSwitch> switches) {
        var ordinal = 0;
        foreach (var item in switches) {
            Execute(transaction,
                """
                INSERT INTO Switches (FomId, Name, QualifiedName, IsEnabled, ResignSwitch, Semantics, NoteRefs, Ordinal)
                VALUES (@fomId, @name, @qualifiedName, @isEnabled, @resignSwitch, @semantics, @noteRefs, @ordinal);
                """,
                ("@fomId", fomId), ("@name", item.Name), ("@qualifiedName", item.QualifiedName),
                ("@isEnabled", item.IsEnabled), ("@resignSwitch", item.ResignSwitch),
                ("@semantics", item.Semantics), ("@noteRefs", item.Notes), ("@ordinal", ordinal++));
        }
    }

    private void WriteTags(SqliteTransaction transaction, long fomId, IEnumerable<FomTag> tags) {
        var ordinal = 0;
        foreach (var tag in tags) {
            Execute(transaction,
                """
                INSERT INTO Tags (FomId, Name, QualifiedName, DataType, Semantics, NoteRefs, Ordinal)
                VALUES (@fomId, @name, @qualifiedName, @dataType, @semantics, @noteRefs, @ordinal);
                """,
                ("@fomId", fomId), ("@name", tag.Name), ("@qualifiedName", tag.QualifiedName),
                ("@dataType", tag.DataType), ("@semantics", tag.Semantics),
                ("@noteRefs", tag.Notes), ("@ordinal", ordinal++));
        }
    }

    private void WriteNotes(SqliteTransaction transaction, long fomId, IEnumerable<FomNote> notes) {
        var ordinal = 0;
        foreach (var note in notes) {
            Execute(transaction,
                """
                INSERT INTO FomNotes (FomId, Name, QualifiedName, Label, Text, Semantics, Ordinal)
                VALUES (@fomId, @name, @qualifiedName, @label, @text, @semantics, @ordinal);
                """,
                ("@fomId", fomId), ("@name", note.Name), ("@qualifiedName", note.QualifiedName),
                ("@label", note.Label), ("@text", note.Text), ("@semantics", note.Semantics), ("@ordinal", ordinal++));
        }
    }

    private void WriteTime(SqliteTransaction transaction, long fomId, FomTime? time) {
        if (time is null || time.IsEmpty)
            return;

        Execute(transaction,
            """
            INSERT INTO TimeRepresentation
                (FomId, TimeStampDataType, TimeStampSemantics, LookaheadDataType, LookaheadSemantics)
            VALUES (@fomId, @timeStampDataType, @timeStampSemantics, @lookaheadDataType, @lookaheadSemantics);
            """,
            ("@fomId", fomId), ("@timeStampDataType", time.TimeStampDataType),
            ("@timeStampSemantics", time.TimeStampSemantics), ("@lookaheadDataType", time.LookaheadDataType),
            ("@lookaheadSemantics", time.LookaheadSemantics));
    }

    private void WriteDiagnostics(SqliteTransaction transaction, long fomId, IEnumerable<FomDiagnostic> diagnostics) {
        var ordinal = 0;
        foreach (var diagnostic in diagnostics) {
            Execute(transaction,
                """
                INSERT INTO Diagnostics
                    (FomId, Severity, Message, Line, Path, Ordinal,
                     Category, Code, Subject, RelatedElements, SourceFile, "Column")
                VALUES (@fomId, @severity, @message, @line, @path, @ordinal,
                        @category, @code, @subject, @relatedElements, @sourceFile, @column);
                """,
                ("@fomId", fomId), ("@severity", (int)diagnostic.Severity),
                ("@message", diagnostic.Message), ("@line", diagnostic.Line),
                ("@path", diagnostic.Path), ("@ordinal", ordinal++),
                ("@category", diagnostic.Category.ToString()), ("@code", diagnostic.Code),
                ("@subject", diagnostic.Subject),
                ("@relatedElements", diagnostic.RelatedElements.Count == 0
                    ? null
                    : string.Join(RelatedElementSeparator, diagnostic.RelatedElements)),
                ("@sourceFile", diagnostic.SourceFile), ("@column", diagnostic.Column));
        }
    }

    /// <summary>Writes a simple ordered list of names into a two-column child table.</summary>
    private void WriteNameList(SqliteTransaction transaction, string sql, long ownerId, IReadOnlyList<string>? names) {
        if (names is null)
            return;

        var ordinal = 0;
        foreach (var name in names) {
            Execute(transaction, sql, ("@ownerId", ownerId), ("@ordinal", ordinal++), ("@name", name));
        }
    }

    // ---------------------------------------------------------------------------------------
    // Loading
    // ---------------------------------------------------------------------------------------

    /// <inheritdoc />
    public FomDocument LoadDocument(long id) {
        lock (_gate)
            return LoadDocumentCore(id);
    }

    /// <summary>
    /// Body of <see cref="LoadDocument"/>; the caller must already hold <c>_gate</c>. Every table is
    /// read into plain rows first, and the document is then assembled from those rows alone.
    /// </summary>
    private FomDocument LoadDocumentCore(long id) {
        ThrowIfDisposed();
        return AssembleDocument(ReadStoredFom(id));
    }

    // Loading, step 1: the stored rows. Nothing in this step creates a model object.

    /// <summary>Reads every stored row of one FOM, the standard first.</summary>
    /// <exception cref="KeyNotFoundException">No FOM is registered with <paramref name="fomId"/>.</exception>
    private StoredFom ReadStoredFom(long fomId) {
        var header = ReadFomHeader(fomId)
            ?? throw new KeyNotFoundException($"No FOM is registered with id {fomId}.");
        var dataTypes = ReadDataTypes(fomId);
        var routingSpaces = ReadRoutingSpaces(fomId);

        return new StoredFom {
            Header = header,
            IdentificationValues = ReadIdentificationValues(fomId),
            ObjectClasses = ReadObjectClasses(fomId),
            Attributes = ReadObjectAttributes(fomId),
            AttributeDimensions = ReadAttributeDimensions(fomId),
            InteractionClasses = ReadInteractionClasses(fomId),
            InteractionDimensions = ReadInteractionDimensions(fomId),
            Parameters = ReadInteractionParameters(fomId),
            DataTypes = dataTypes,
            // Only enumerations and records have members, so a FOM with none of them skips the query.
            DataTypeMembers = dataTypes.Any(row => row.Kind is KindEnumerated or KindFixedRecord or KindVariantRecord)
                ? ReadDataTypeMembers(fomId)
                : Array.Empty<DataTypeMemberRow>(),
            Dimensions = ReadDimensions(fomId),
            RoutingSpaces = routingSpaces,
            RoutingSpaceDimensions = routingSpaces.Count == 0
                ? Array.Empty<OwnedNameRow>()
                : ReadRoutingSpaceDimensions(fomId),
            Transportations = ReadTransportations(fomId),
            Synchronizations = ReadSynchronizations(fomId),
            UpdateRates = ReadUpdateRates(fomId),
            Switches = ReadSwitches(fomId),
            Tags = ReadTags(fomId),
            Notes = ReadNotes(fomId),
            Time = ReadTime(fomId),
            Diagnostics = ReadDiagnostics(fomId),
        };
    }

    /// <summary>The <c>Foms</c> row a document is rebuilt from, or null when there is none.</summary>
    private FomHeaderRow? ReadFomHeader(long fomId) => QueryRows(
        """
        SELECT Standard, FilePath, SourceNamespace, IdentName, IdentType, IdentVersion,
               IdentModificationDate, IdentSecurityClassification, IdentReleaseRestriction,
               IdentPurpose, IdentApplicationDomain, IdentDescription, IdentUseLimitation,
               IdentReference, IdentOther, IdentGlyph
        FROM Foms WHERE Id = @id;
        """,
        reader => new FomHeaderRow(
            Standard: ReadStandard(reader, "Standard"),
            FilePath: ReadString(reader, "FilePath"),
            SourceNamespace: ReadString(reader, "SourceNamespace"),
            Identification: new IdentificationRow(
                Name: ReadString(reader, "IdentName"),
                Type: ReadString(reader, "IdentType"),
                Version: ReadString(reader, "IdentVersion"),
                ModificationDate: ReadString(reader, "IdentModificationDate"),
                SecurityClassification: ReadString(reader, "IdentSecurityClassification"),
                ReleaseRestriction: ReadString(reader, "IdentReleaseRestriction"),
                Purpose: ReadString(reader, "IdentPurpose"),
                ApplicationDomain: ReadString(reader, "IdentApplicationDomain"),
                Description: ReadString(reader, "IdentDescription"),
                UseLimitation: ReadString(reader, "IdentUseLimitation"),
                Reference: ReadString(reader, "IdentReference"),
                Other: ReadString(reader, "IdentOther"),
                Glyph: ReadString(reader, "IdentGlyph"))),
        ("@id", fomId)).FirstOrDefault();

    private IReadOnlyList<IdentificationValueRow> ReadIdentificationValues(long fomId) => QueryRows(
        "SELECT Kind, Value FROM FomIdentificationValues WHERE FomId = @fomId ORDER BY Kind, Ordinal, Id;",
        reader => new IdentificationValueRow(ReadString(reader, "Kind"), ReadString(reader, "Value")),
        ("@fomId", fomId));

    private IReadOnlyList<ObjectClassRow> ReadObjectClasses(long fomId) => QueryRows(
        """
        SELECT Id, ParentId, Name, Sharing, Semantics, NoteRefs
        FROM ObjectClasses WHERE FomId = @fomId ORDER BY Ordinal, Id;
        """,
        reader => new ObjectClassRow(
            Id: ReadInt64(reader, "Id"),
            ParentId: ReadNullableInt64(reader, "ParentId"),
            Node: ReadNode(reader),
            Sharing: ReadString(reader, "Sharing")),
        ("@fomId", fomId));

    private IReadOnlyList<AttributeRow> ReadObjectAttributes(long fomId) => QueryRows(
        """
        SELECT Id, ObjectClassId, Name, DataType, Cardinality, Units, Resolution,
               Accuracy, AccuracyCondition, UpdateType, UpdateCondition,
               Ownership, Sharing, Transportation, "Order" AS OrderToken, RoutingSpace,
               Semantics, NoteRefs
        FROM ObjectAttributes WHERE FomId = @fomId ORDER BY ObjectClassId, Ordinal, Id;
        """,
        reader => new AttributeRow(
            Id: ReadInt64(reader, "Id"),
            ObjectClassId: ReadInt64(reader, "ObjectClassId"),
            Node: ReadNode(reader),
            DataType: ReadString(reader, "DataType"),
            Cardinality: ReadString(reader, "Cardinality"),
            Units: ReadString(reader, "Units"),
            Resolution: ReadString(reader, "Resolution"),
            Accuracy: ReadString(reader, "Accuracy"),
            AccuracyCondition: ReadString(reader, "AccuracyCondition"),
            UpdateType: ReadString(reader, "UpdateType"),
            UpdateCondition: ReadString(reader, "UpdateCondition"),
            Ownership: ReadString(reader, "Ownership"),
            Sharing: ReadString(reader, "Sharing"),
            Transportation: ReadString(reader, "Transportation"),
            Order: ReadString(reader, "OrderToken"),
            RoutingSpace: ReadString(reader, "RoutingSpace")),
        ("@fomId", fomId));

    private IReadOnlyList<OwnedNameRow> ReadAttributeDimensions(long fomId) => QueryRows(
        """
        SELECT d.AttributeId AS AttributeId, d.DimensionName AS DimensionName
        FROM AttributeDimensions d
        JOIN ObjectAttributes a ON a.Id = d.AttributeId
        WHERE a.FomId = @fomId
        ORDER BY d.AttributeId, d.Ordinal, d.Id;
        """,
        reader => new OwnedNameRow(ReadInt64(reader, "AttributeId"), ReadString(reader, "DimensionName")),
        ("@fomId", fomId));

    private IReadOnlyList<InteractionClassRow> ReadInteractionClasses(long fomId) => QueryRows(
        """
        SELECT Id, ParentId, Name, Sharing, Transportation,
               "Order" AS OrderToken, RoutingSpace, Semantics, NoteRefs
        FROM InteractionClasses WHERE FomId = @fomId ORDER BY Ordinal, Id;
        """,
        reader => new InteractionClassRow(
            Id: ReadInt64(reader, "Id"),
            ParentId: ReadNullableInt64(reader, "ParentId"),
            Node: ReadNode(reader),
            Sharing: ReadString(reader, "Sharing"),
            Transportation: ReadString(reader, "Transportation"),
            Order: ReadString(reader, "OrderToken"),
            RoutingSpace: ReadString(reader, "RoutingSpace")),
        ("@fomId", fomId));

    private IReadOnlyList<OwnedNameRow> ReadInteractionDimensions(long fomId) => QueryRows(
        """
        SELECT d.InteractionClassId AS InteractionClassId, d.DimensionName AS DimensionName
        FROM InteractionDimensions d
        JOIN InteractionClasses c ON c.Id = d.InteractionClassId
        WHERE c.FomId = @fomId
        ORDER BY d.InteractionClassId, d.Ordinal, d.Id;
        """,
        reader => new OwnedNameRow(ReadInt64(reader, "InteractionClassId"), ReadString(reader, "DimensionName")),
        ("@fomId", fomId));

    private IReadOnlyList<ParameterRow> ReadInteractionParameters(long fomId) => QueryRows(
        """
        SELECT InteractionClassId, Name, DataType, Cardinality, Units, Resolution,
               Accuracy, AccuracyCondition, Semantics, NoteRefs
        FROM InteractionParameters WHERE FomId = @fomId ORDER BY InteractionClassId, Ordinal, Id;
        """,
        reader => new ParameterRow(
            InteractionClassId: ReadInt64(reader, "InteractionClassId"),
            Node: ReadNode(reader),
            DataType: ReadString(reader, "DataType"),
            Cardinality: ReadString(reader, "Cardinality"),
            Units: ReadString(reader, "Units"),
            Resolution: ReadString(reader, "Resolution"),
            Accuracy: ReadString(reader, "Accuracy"),
            AccuracyCondition: ReadString(reader, "AccuracyCondition")),
        ("@fomId", fomId));

    private IReadOnlyList<DataTypeRow> ReadDataTypes(long fomId) => QueryRows(
        """
        SELECT Id, Kind, Name, Size, Interpretation, Endian, Encoding, Representation,
               Units, Resolution, Accuracy, ElementDataType, Cardinality, Discriminant,
               DiscriminantDataType, IncludeRef, Semantics, NoteRefs
        FROM DataTypes WHERE FomId = @fomId ORDER BY Kind, Ordinal, Id;
        """,
        reader => new DataTypeRow(
            Id: ReadInt64(reader, "Id"),
            Kind: ReadString(reader, "Kind"),
            Node: ReadNode(reader),
            Size: ReadString(reader, "Size"),
            Interpretation: ReadString(reader, "Interpretation"),
            Endian: ReadString(reader, "Endian"),
            Encoding: ReadString(reader, "Encoding"),
            Representation: ReadString(reader, "Representation"),
            Units: ReadString(reader, "Units"),
            Resolution: ReadString(reader, "Resolution"),
            Accuracy: ReadString(reader, "Accuracy"),
            ElementDataType: ReadString(reader, "ElementDataType"),
            Cardinality: ReadString(reader, "Cardinality"),
            Discriminant: ReadString(reader, "Discriminant"),
            DiscriminantDataType: ReadString(reader, "DiscriminantDataType"),
            IncludeRef: ReadString(reader, "IncludeRef")),
        ("@fomId", fomId));

    private IReadOnlyList<DataTypeMemberRow> ReadDataTypeMembers(long fomId) => QueryRows(
        """
        SELECT m.DataTypeId AS DataTypeId, m.Kind AS Kind, m.Name AS Name,
               m.MemberValues AS MemberValues,
               m.DataType AS DataType, m.Enumerator AS Enumerator,
               m.Cardinality AS Cardinality, m.Units AS Units, m.Resolution AS Resolution,
               m.Accuracy AS Accuracy, m.AccuracyCondition AS AccuracyCondition,
               m.ComputedValues AS ComputedValues,
               m.Semantics AS Semantics, m.NoteRefs AS NoteRefs
        FROM DataTypeMembers m
        JOIN DataTypes t ON t.Id = m.DataTypeId
        WHERE t.FomId = @fomId
        ORDER BY m.DataTypeId, m.Ordinal, m.Id;
        """,
        reader => new DataTypeMemberRow(
            DataTypeId: ReadInt64(reader, "DataTypeId"),
            Kind: ReadString(reader, "Kind"),
            Node: ReadNode(reader),
            MemberValues: ReadString(reader, "MemberValues"),
            DataType: ReadString(reader, "DataType"),
            Enumerator: ReadString(reader, "Enumerator"),
            Cardinality: ReadString(reader, "Cardinality"),
            Units: ReadString(reader, "Units"),
            Resolution: ReadString(reader, "Resolution"),
            Accuracy: ReadString(reader, "Accuracy"),
            AccuracyCondition: ReadString(reader, "AccuracyCondition"),
            ComputedValues: ReadNullableInt32(reader, "ComputedValues") == 1),
        ("@fomId", fomId));

    private IReadOnlyList<DimensionRow> ReadDimensions(long fomId) => QueryRows(
        """
        SELECT Name, DataType, UpperBound, Normalization, Value, Semantics, NoteRefs
        FROM Dimensions WHERE FomId = @fomId ORDER BY Ordinal, Id;
        """,
        reader => new DimensionRow(
            Node: ReadNode(reader),
            DataType: ReadString(reader, "DataType"),
            UpperBound: ReadString(reader, "UpperBound"),
            Normalization: ReadString(reader, "Normalization"),
            Value: ReadString(reader, "Value")),
        ("@fomId", fomId));

    private IReadOnlyList<RoutingSpaceRow> ReadRoutingSpaces(long fomId) => QueryRows(
        "SELECT Id, Name, Semantics, NoteRefs FROM RoutingSpaces WHERE FomId = @fomId ORDER BY Ordinal, Id;",
        reader => new RoutingSpaceRow(ReadInt64(reader, "Id"), ReadNode(reader)),
        ("@fomId", fomId));

    private IReadOnlyList<OwnedNameRow> ReadRoutingSpaceDimensions(long fomId) => QueryRows(
        """
        SELECT d.RoutingSpaceId AS RoutingSpaceId, d.Name AS Name
        FROM RoutingSpaceDimensions d
        JOIN RoutingSpaces s ON s.Id = d.RoutingSpaceId
        WHERE s.FomId = @fomId
        ORDER BY d.RoutingSpaceId, d.Ordinal, d.Id;
        """,
        reader => new OwnedNameRow(ReadInt64(reader, "RoutingSpaceId"), ReadString(reader, "Name")),
        ("@fomId", fomId));

    private IReadOnlyList<TransportationRow> ReadTransportations(long fomId) => QueryRows(
        "SELECT Name, Reliable, Semantics, NoteRefs FROM Transportations WHERE FomId = @fomId ORDER BY Ordinal, Id;",
        reader => new TransportationRow(ReadNode(reader), Reliable: ReadString(reader, "Reliable")),
        ("@fomId", fomId));

    private IReadOnlyList<SynchronizationRow> ReadSynchronizations(long fomId) => QueryRows(
        """
        SELECT Name, Capability, DataType, Semantics, NoteRefs
        FROM Synchronizations WHERE FomId = @fomId ORDER BY Ordinal, Id;
        """,
        reader => new SynchronizationRow(
            Node: ReadNode(reader),
            Capability: ReadString(reader, "Capability"),
            DataType: ReadString(reader, "DataType")),
        ("@fomId", fomId));

    private IReadOnlyList<UpdateRateRow> ReadUpdateRates(long fomId) => QueryRows(
        "SELECT Name, Rate, Semantics, NoteRefs FROM UpdateRates WHERE FomId = @fomId ORDER BY Ordinal, Id;",
        reader => new UpdateRateRow(ReadNode(reader), Rate: ReadString(reader, "Rate")),
        ("@fomId", fomId));

    private IReadOnlyList<SwitchRow> ReadSwitches(long fomId) => QueryRows(
        """
        SELECT Name, IsEnabled, ResignSwitch, Semantics, NoteRefs
        FROM Switches WHERE FomId = @fomId ORDER BY Ordinal, Id;
        """,
        reader => new SwitchRow(
            Node: ReadNode(reader),
            IsEnabled: ReadString(reader, "IsEnabled"),
            ResignSwitch: ReadString(reader, "ResignSwitch")),
        ("@fomId", fomId));

    private IReadOnlyList<TagRow> ReadTags(long fomId) => QueryRows(
        "SELECT Name, DataType, Semantics, NoteRefs FROM Tags WHERE FomId = @fomId ORDER BY Ordinal, Id;",
        reader => new TagRow(ReadNode(reader), DataType: ReadString(reader, "DataType")),
        ("@fomId", fomId));

    private IReadOnlyList<NoteRow> ReadNotes(long fomId) => QueryRows(
        "SELECT Name, Label, Text, Semantics FROM FomNotes WHERE FomId = @fomId ORDER BY Ordinal, Id;",
        // FomNotes carries no NoteRefs column — a note cannot reference itself.
        reader => new NoteRow(
            Node: new NodeRow(
                Name: ReadString(reader, "Name") ?? "",
                Semantics: ReadString(reader, "Semantics"),
                NoteRefs: null),
            Label: ReadString(reader, "Label"),
            Text: ReadString(reader, "Text")),
        ("@fomId", fomId));

    /// <summary>The time representation row, or null when none was stored; the last row wins.</summary>
    private TimeRow? ReadTime(long fomId) => QueryRows(
        """
        SELECT TimeStampDataType, TimeStampSemantics, LookaheadDataType, LookaheadSemantics
        FROM TimeRepresentation WHERE FomId = @fomId;
        """,
        reader => new TimeRow(
            TimeStampDataType: ReadString(reader, "TimeStampDataType"),
            TimeStampSemantics: ReadString(reader, "TimeStampSemantics"),
            LookaheadDataType: ReadString(reader, "LookaheadDataType"),
            LookaheadSemantics: ReadString(reader, "LookaheadSemantics")),
        ("@fomId", fomId)).LastOrDefault();

    private IReadOnlyList<DiagnosticRow> ReadDiagnostics(long fomId) => QueryRows(
        """
        SELECT Severity, Message, Line, Path, Category, Code, Subject, RelatedElements, SourceFile,
               "Column" AS ColumnNumber
        FROM Diagnostics WHERE FomId = @fomId ORDER BY Ordinal, Id;
        """,
        reader => new DiagnosticRow(
            Severity: ReadSeverity(reader, "Severity"),
            Category: ReadCategory(reader, "Category"),
            Message: ReadString(reader, "Message") ?? "",
            Code: ReadString(reader, "Code"),
            Line: ReadNullableInt32(reader, "Line"),
            Column: ReadNullableInt32(reader, "ColumnNumber"),
            Path: ReadString(reader, "Path"),
            SourceFile: ReadString(reader, "SourceFile"),
            Subject: ReadString(reader, "Subject"),
            RelatedElements: ReadString(reader, "RelatedElements")),
        ("@fomId", fomId));

    // Loading, step 2: the document, built from the rows alone. Members are built before the
    // element that owns them; a member whose owner is not among the rows is dropped. Qualified
    // names are not read back: the builder computes them from the rebuilt tree.

    /// <summary>Builds the document from the rows <see cref="ReadStoredFom"/> returned.</summary>
    private static FomDocument AssembleDocument(StoredFom stored) {
        var builder = new FomDocumentBuilder(stored.Header.Standard) {
            SourcePath = stored.Header.FilePath,
            SourceNamespace = stored.Header.SourceNamespace,
            Identification = AssembleIdentification(stored.Header.Identification, stored.IdentificationValues),
        };

        AddObjectClasses(builder, stored);
        AddInteractionClasses(builder, stored);
        AddDataTypes(builder, stored);

        foreach (var row in stored.Dimensions) {
            builder.AddDimension(new FomDimension(
                row.Node.Name, row.DataType, row.UpperBound, row.Normalization, row.Value,
                row.Node.Semantics, row.Node.NoteRefs));
        }

        var dimensionsBySpace = NamesByOwner(stored.RoutingSpaceDimensions);
        foreach (var row in stored.RoutingSpaces) {
            builder.AddRoutingSpace(new FomRoutingSpace(
                row.Node.Name, row.Node.Semantics, row.Node.NoteRefs, dimensionsBySpace[row.Id]));
        }

        foreach (var row in stored.Transportations)
            builder.AddTransportation(new FomTransportation(row.Node.Name, row.Reliable, row.Node.Semantics, row.Node.NoteRefs));

        foreach (var row in stored.Synchronizations) {
            builder.AddSynchronization(new FomSynchronization(
                row.Node.Name, row.Capability, row.DataType, row.Node.Semantics, row.Node.NoteRefs));
        }

        foreach (var row in stored.UpdateRates)
            builder.AddUpdateRate(new FomUpdateRate(row.Node.Name, row.Rate, row.Node.Semantics, row.Node.NoteRefs));

        foreach (var row in stored.Switches) {
            builder.AddSwitch(new FomSwitch(
                row.Node.Name, row.IsEnabled, row.ResignSwitch, row.Node.Semantics, row.Node.NoteRefs));
        }

        foreach (var row in stored.Tags)
            builder.AddTag(new FomTag(row.Node.Name, row.DataType, row.Node.Semantics, row.Node.NoteRefs));

        foreach (var row in stored.Notes)
            builder.AddNote(new FomNote(row.Node.Name, row.Label, row.Text, row.Node.Semantics, row.Node.NoteRefs));

        if (stored.Time is { } time) {
            builder.Time = new FomTime(
                time.TimeStampDataType, time.TimeStampSemantics, time.LookaheadDataType, time.LookaheadSemantics);
        }

        // A row stored before schema 6 has no category, and reads back as Reading (see ReadCategory).
        // A line or column below 1 is not a place in a file, so it is dropped rather than refused.
        foreach (var row in stored.Diagnostics) {
            builder.AddDiagnostic(new FomDiagnostic(
                row.Severity, row.Category, row.Message,
                code: row.Code,
                line: row.Line >= 1 ? row.Line : null,
                column: row.Column >= 1 ? row.Column : null,
                path: row.Path,
                sourceFile: row.SourceFile,
                subject: row.Subject,
                relatedElements: SplitRelatedElements(row.RelatedElements)));
        }

        return builder.Build();
    }

    private static ModelIdentification AssembleIdentification(
        IdentificationRow row, IEnumerable<IdentificationValueRow> values) {
        var identification = new ModelIdentificationBuilder {
            Name = row.Name,
            Type = row.Type,
            Version = row.Version,
            ModificationDate = row.ModificationDate,
            SecurityClassification = row.SecurityClassification,
            ReleaseRestriction = row.ReleaseRestriction,
            Purpose = row.Purpose,
            ApplicationDomain = row.ApplicationDomain,
            Description = row.Description,
            UseLimitation = row.UseLimitation,
            Other = row.Other,
            Glyph = row.Glyph,
        };

        // The references were stored as the one line they are shown as, so they come back as one
        // untyped reference holding that line.
        if (!string.IsNullOrWhiteSpace(row.Reference))
            identification.References.Add(new ModelReference(null, row.Reference));

        foreach (var (kind, value) in values) {
            if (value is null)
                continue;

            switch (kind) {
                case KindKeyword: identification.Keywords.Add(value); break;
                case KindPoc: identification.PointsOfContact.Add(value); break;
                case KindUseHistory: identification.UseHistory.Add(value); break;
            }
        }

        return identification.Build();
    }

    private static void AddObjectClasses(FomDocumentBuilder builder, StoredFom stored) {
        var attributesByClass = stored.Attributes.ToLookup(row => row.ObjectClassId);
        var dimensionsByAttribute = NamesByOwner(stored.AttributeDimensions);
        var byId = new Dictionary<long, FomObjectClass>();

        foreach (var row in stored.ObjectClasses) {
            byId[row.Id] = new FomObjectClass(
                row.Node.Name, row.Sharing, row.Node.Semantics, row.Node.NoteRefs,
                attributesByClass[row.Id].Select(attribute => AssembleAttribute(attribute, dimensionsByAttribute[attribute.Id])));
        }

        foreach (var (objectClass, parent) in LinkClassTree(stored.ObjectClasses.Select(row => (row.Id, row.ParentId)), byId))
            builder.AddObjectClass(objectClass, parent);
    }

    private static FomAttribute AssembleAttribute(AttributeRow row, IEnumerable<string> dimensions) => new(
        row.Node.Name,
        dataType: row.DataType,
        updateType: row.UpdateType,
        updateCondition: row.UpdateCondition,
        ownership: row.Ownership,
        sharing: row.Sharing,
        transportation: row.Transportation,
        order: row.Order,
        routingSpace: row.RoutingSpace,
        cardinality: row.Cardinality,
        units: row.Units,
        resolution: row.Resolution,
        accuracy: row.Accuracy,
        accuracyCondition: row.AccuracyCondition,
        semantics: row.Node.Semantics,
        notes: row.Node.NoteRefs,
        dimensions: dimensions);

    private static void AddInteractionClasses(FomDocumentBuilder builder, StoredFom stored) {
        var dimensionsByClass = NamesByOwner(stored.InteractionDimensions);
        var parametersByClass = stored.Parameters.ToLookup(row => row.InteractionClassId);
        var byId = new Dictionary<long, FomInteractionClass>();

        foreach (var row in stored.InteractionClasses) {
            byId[row.Id] = new FomInteractionClass(
                row.Node.Name, row.Sharing, row.Transportation, row.Order, row.RoutingSpace,
                row.Node.Semantics, row.Node.NoteRefs,
                parametersByClass[row.Id].Select(parameter => new FomParameter(
                    parameter.Node.Name, parameter.DataType, parameter.Cardinality, parameter.Units,
                    parameter.Resolution, parameter.Accuracy, parameter.AccuracyCondition,
                    parameter.Node.Semantics, parameter.Node.NoteRefs)),
                dimensionsByClass[row.Id]);
        }

        foreach (var (interactionClass, parent) in LinkClassTree(stored.InteractionClasses.Select(row => (row.Id, row.ParentId)), byId))
            builder.AddInteractionClass(interactionClass, parent);
    }

    /// <summary>
    /// Pairs each class with its parent, or with none when its ParentId is missing, unknown or its
    /// own Id, so it becomes a root. The rows are in ordinal order, and the builder keeps siblings in
    /// the order they are added.
    /// </summary>
    private static IEnumerable<(T Node, T? Parent)> LinkClassTree<T>(
        IEnumerable<(long Id, long? ParentId)> rows, Dictionary<long, T> byId)
        where T : class {
        foreach (var (id, parentId) in rows) {
            var node = byId[id];
            var parent = parentId is not null && byId.TryGetValue(parentId.Value, out var found) && !ReferenceEquals(found, node)
                ? found
                : null;

            yield return (node, parent);
        }
    }

    private static void AddDataTypes(FomDocumentBuilder builder, StoredFom stored) {
        var membersByType = stored.DataTypeMembers.ToLookup(row => row.DataTypeId);

        foreach (var row in stored.DataTypes) {
            if (AssembleDataType(row, membersByType[row.Id]) is { } dataType)
                builder.AddDataType(dataType);
        }
    }

    /// <summary>The datatype one row describes, or null for a row of no kind this reader writes.</summary>
    private static FomDataType? AssembleDataType(DataTypeRow row, IEnumerable<DataTypeMemberRow> members) {
        var node = row.Node;

        return row.Kind switch {
            KindBasic => new BasicDataType(
                node.Name, row.Size, row.Interpretation, row.Endian, row.Encoding, node.Semantics, node.NoteRefs),

            KindSimple => new SimpleDataType(
                node.Name, row.Representation, row.Units, row.Resolution, row.Accuracy, node.Semantics, node.NoteRefs),

            KindEnumerated => new EnumeratedDataType(
                node.Name, row.Representation, node.Semantics, node.NoteRefs,
                members
                    .Where(member => member.Kind == KindEnumerator)
                    .Select(member => new EnumeratorValue(
                        member.Node.Name, member.MemberValues, member.Node.Semantics, member.Node.NoteRefs,
                        hasComputedValues: member.ComputedValues))),

            KindArray => new ArrayDataType(
                node.Name, row.ElementDataType, row.Cardinality, row.Encoding, node.Semantics, node.NoteRefs),

            KindFixedRecord => new FixedRecordDataType(
                node.Name, row.Encoding, row.IncludeRef, node.Semantics, node.NoteRefs,
                members
                    .Where(member => member.Kind == KindField)
                    .Select(member => new RecordField(
                        member.Node.Name, member.DataType, member.Cardinality, member.Units, member.Resolution,
                        member.Accuracy, member.AccuracyCondition, member.Node.Semantics, member.Node.NoteRefs))),

            KindVariantRecord => new VariantRecordDataType(
                node.Name, row.Discriminant, row.DiscriminantDataType, row.Encoding, node.Semantics, node.NoteRefs,
                members
                    .Where(member => member.Kind == KindAlternative)
                    .Select(member => new VariantAlternative(
                        member.Node.Name, member.Enumerator, member.DataType, member.Node.Semantics, member.Node.NoteRefs))),

            _ => null,
        };
    }

    /// <summary>The related elements of a stored diagnostic, split back out in stored order.</summary>
    private static string[] SplitRelatedElements(string? joined) =>
        string.IsNullOrEmpty(joined)
            ? Array.Empty<string>()
            : joined.Split(RelatedElementSeparator, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The names of a link table grouped by owner, in stored order; null names are skipped.</summary>
    private static ILookup<long, string> NamesByOwner(IEnumerable<OwnedNameRow> rows) =>
        rows.Where(row => row.Name is not null).ToLookup(row => row.OwnerId, row => row.Name!);

    // Loading: the stored rows, one record per table (columns as stored, foreign keys as Ids).

    /// <summary>Every stored row of one FOM.</summary>
    private sealed class StoredFom {
        public required FomHeaderRow Header { get; init; }
        public required IReadOnlyList<IdentificationValueRow> IdentificationValues { get; init; }
        public required IReadOnlyList<ObjectClassRow> ObjectClasses { get; init; }
        public required IReadOnlyList<AttributeRow> Attributes { get; init; }
        public required IReadOnlyList<OwnedNameRow> AttributeDimensions { get; init; }
        public required IReadOnlyList<InteractionClassRow> InteractionClasses { get; init; }
        public required IReadOnlyList<OwnedNameRow> InteractionDimensions { get; init; }
        public required IReadOnlyList<ParameterRow> Parameters { get; init; }
        public required IReadOnlyList<DataTypeRow> DataTypes { get; init; }
        public required IReadOnlyList<DataTypeMemberRow> DataTypeMembers { get; init; }
        public required IReadOnlyList<DimensionRow> Dimensions { get; init; }
        public required IReadOnlyList<RoutingSpaceRow> RoutingSpaces { get; init; }
        public required IReadOnlyList<OwnedNameRow> RoutingSpaceDimensions { get; init; }
        public required IReadOnlyList<TransportationRow> Transportations { get; init; }
        public required IReadOnlyList<SynchronizationRow> Synchronizations { get; init; }
        public required IReadOnlyList<UpdateRateRow> UpdateRates { get; init; }
        public required IReadOnlyList<SwitchRow> Switches { get; init; }
        public required IReadOnlyList<TagRow> Tags { get; init; }
        public required IReadOnlyList<NoteRow> Notes { get; init; }
        public required TimeRow? Time { get; init; }
        public required IReadOnlyList<DiagnosticRow> Diagnostics { get; init; }
    }

    private sealed record FomHeaderRow(
        FomStandard Standard, string? FilePath, string? SourceNamespace, IdentificationRow Identification);

    private sealed record IdentificationRow(
        string? Name, string? Type, string? Version, string? ModificationDate, string? SecurityClassification,
        string? ReleaseRestriction, string? Purpose, string? ApplicationDomain, string? Description,
        string? UseLimitation, string? Reference, string? Other, string? Glyph);

    private sealed record IdentificationValueRow(string? Kind, string? Value);

    /// <summary>
    /// The columns every element table shares that loading reads back. The stored qualified name is
    /// not among them: the builder computes it from the rebuilt tree.
    /// </summary>
    private sealed record NodeRow(string Name, string? Semantics, string? NoteRefs);

    /// <summary>A name in a link table (attribute, interaction or routing space dimensions).</summary>
    private sealed record OwnedNameRow(long OwnerId, string? Name);

    private sealed record ObjectClassRow(long Id, long? ParentId, NodeRow Node, string? Sharing);

    private sealed record AttributeRow(
        long Id, long ObjectClassId, NodeRow Node, string? DataType, string? Cardinality, string? Units,
        string? Resolution, string? Accuracy, string? AccuracyCondition, string? UpdateType,
        string? UpdateCondition, string? Ownership, string? Sharing, string? Transportation, string? Order,
        string? RoutingSpace);

    private sealed record InteractionClassRow(
        long Id, long? ParentId, NodeRow Node, string? Sharing, string? Transportation, string? Order,
        string? RoutingSpace);

    private sealed record ParameterRow(
        long InteractionClassId, NodeRow Node, string? DataType, string? Cardinality, string? Units,
        string? Resolution, string? Accuracy, string? AccuracyCondition);

    /// <summary>A row of <c>DataTypes</c>, which holds all six datatype tables told apart by Kind.</summary>
    private sealed record DataTypeRow(
        long Id, string? Kind, NodeRow Node, string? Size, string? Interpretation, string? Endian,
        string? Encoding, string? Representation, string? Units, string? Resolution, string? Accuracy,
        string? ElementDataType, string? Cardinality, string? Discriminant, string? DiscriminantDataType,
        string? IncludeRef);

    /// <summary>
    /// An enumerator, record field or variant alternative, told apart by Kind. The value-description
    /// columns (cardinality to accuracy condition) belong to record fields; ComputedValues to
    /// enumerators, true when the library worked the values out rather than reading them.
    /// </summary>
    private sealed record DataTypeMemberRow(
        long DataTypeId, string? Kind, NodeRow Node, string? MemberValues, string? DataType, string? Enumerator,
        string? Cardinality, string? Units, string? Resolution, string? Accuracy, string? AccuracyCondition,
        bool ComputedValues);

    private sealed record DimensionRow(
        NodeRow Node, string? DataType, string? UpperBound, string? Normalization, string? Value);

    private sealed record RoutingSpaceRow(long Id, NodeRow Node);

    private sealed record TransportationRow(NodeRow Node, string? Reliable);

    private sealed record SynchronizationRow(NodeRow Node, string? Capability, string? DataType);

    private sealed record UpdateRateRow(NodeRow Node, string? Rate);

    private sealed record SwitchRow(NodeRow Node, string? IsEnabled, string? ResignSwitch);

    private sealed record TagRow(NodeRow Node, string? DataType);

    private sealed record NoteRow(NodeRow Node, string? Label, string? Text);

    private sealed record TimeRow(
        string? TimeStampDataType, string? TimeStampSemantics, string? LookaheadDataType, string? LookaheadSemantics);

    /// <summary>A row of <c>Diagnostics</c>; <see cref="RelatedElements"/> is the joined text as stored.</summary>
    private sealed record DiagnosticRow(
        DiagnosticSeverity Severity, FomDiagnosticCategory Category, string Message, string? Code, int? Line,
        int? Column, string? Path, string? SourceFile, string? Subject, string? RelatedElements);

    // ---------------------------------------------------------------------------------------
    // What the user confirmed
    // ---------------------------------------------------------------------------------------

    /// <inheritdoc />
    public IReadOnlyList<LayoutConfirmation> ListConfirmations(long leftId, long rightId) {
        lock (_gate)
            return ListConfirmationsCore(leftId, rightId);
    }

    /// <summary>Body of <see cref="ListConfirmations"/>; the caller must already hold <c>_gate</c>.</summary>
    private IReadOnlyList<LayoutConfirmation> ListConfirmationsCore(long leftId, long rightId) {
        ThrowIfDisposed();

        var confirmations = new List<LayoutConfirmation>();
        Query(
            """
            SELECT LeftFomId, Member, LeftType, RightType, LeftLayout, RightLayout, IsSame, ConfirmedUtc
            FROM LayoutConfirmations
            WHERE (LeftFomId = @left AND RightFomId = @right) OR (LeftFomId = @right AND RightFomId = @left)
            ORDER BY Id;
            """,
            reader => {
                var pair = new LayoutPairKey(Text("Member"), Text("LeftType"), Text("RightType"), Text("LeftLayout"), Text("RightLayout"));
                confirmations.Add(new LayoutConfirmation(
                    ReadInt64(reader, "LeftFomId") == leftId ? pair : pair.Swapped,
                    ReadInt32(reader, "IsSame") != 0,
                    ReadDateTime(reader, "ConfirmedUtc") ?? default));

                string Text(string column) => ReadString(reader, column) ?? "";
            },
            ("@left", leftId), ("@right", rightId));

        return confirmations;
    }

    /// <inheritdoc />
    public void SaveConfirmation(long leftId, long rightId, LayoutConfirmation confirmation) {
        ArgumentNullException.ThrowIfNull(confirmation);

        lock (_gate)
            SaveConfirmationCore(leftId, rightId, confirmation);
    }

    /// <summary>Body of <see cref="SaveConfirmation"/>; the caller must already hold <c>_gate</c>.</summary>
    private void SaveConfirmationCore(long leftId, long rightId, LayoutConfirmation confirmation) {
        ThrowIfDisposed();

        using var transaction = _connection.BeginTransaction();
        RemoveConfirmationCore(transaction, leftId, rightId, confirmation.Pair);

        var pair = confirmation.Pair;
        InsertWithId(transaction, "LayoutConfirmations",
            ("LeftFomId", leftId),
            ("RightFomId", rightId),
            ("Member", pair.Member),
            ("LeftType", pair.LeftType),
            ("RightType", pair.RightType),
            ("LeftLayout", pair.LeftLayout),
            ("RightLayout", pair.RightLayout),
            ("IsSame", confirmation.IsSame ? 1 : 0),
            ("ConfirmedUtc", confirmation.ConfirmedUtc));

        transaction.Commit();
    }

    /// <inheritdoc />
    public void RemoveConfirmation(long leftId, long rightId, LayoutPairKey pair) {
        ArgumentNullException.ThrowIfNull(pair);

        lock (_gate) {
            ThrowIfDisposed();

            using var transaction = _connection.BeginTransaction();
            RemoveConfirmationCore(transaction, leftId, rightId, pair);
            transaction.Commit();
        }
    }

    /// <summary>Removes the answer in whichever direction it was given; the caller must already hold <c>_gate</c>.</summary>
    private void RemoveConfirmationCore(SqliteTransaction transaction, long leftId, long rightId, LayoutPairKey pair) {
        Remove(leftId, rightId, pair);
        Remove(rightId, leftId, pair.Swapped);

        void Remove(long left, long right, LayoutPairKey key) => Execute(transaction,
            """
            DELETE FROM LayoutConfirmations
            WHERE LeftFomId = @left AND RightFomId = @right AND Member = @member COLLATE NOCASE
              AND LeftType = @leftType COLLATE NOCASE AND RightType = @rightType COLLATE NOCASE
              AND LeftLayout = @leftLayout AND RightLayout = @rightLayout;
            """,
            ("@left", left), ("@right", right), ("@member", key.Member),
            ("@leftType", key.LeftType), ("@rightType", key.RightType),
            ("@leftLayout", key.LeftLayout), ("@rightLayout", key.RightLayout));
    }

    // ---------------------------------------------------------------------------------------
    // Row mapping
    // ---------------------------------------------------------------------------------------

    /// <summary>Column list shared by every registry-entry query.</summary>
    private const string EntrySelectSql = """
        SELECT Id, Key, DisplayName, FilePath, FileName, Standard, SourceNamespace, FileHash,
               CompanionPath, CompanionHash, ComposedFrom, ShortName,
               FileSizeBytes, FileModifiedUtc, RegisteredUtc, LastParsedUtc,
               IdentName, IdentType, IdentVersion, IdentModificationDate, IdentSecurityClassification,
               IdentPurpose, IdentApplicationDomain, IdentDescription,
               ObjectClassCount, AttributeCount, InteractionClassCount, ParameterCount,
               DataTypeCount, DimensionCount, ErrorCount, WarningCount
        FROM Foms
        """;

    private static FomRegistryEntry ReadEntry(SqliteDataReader reader) => new() {
        Id = ReadInt64(reader, "Id"),
        Key = Guid.TryParse(ReadString(reader, "Key"), out var key) ? key : Guid.Empty,
        DisplayName = ReadString(reader, "DisplayName") ?? "",
        FilePath = ReadString(reader, "FilePath") ?? "",
        FileName = ReadString(reader, "FileName") ?? "",
        Standard = ReadStandard(reader, "Standard"),
        SourceNamespace = ReadString(reader, "SourceNamespace"),
        FileHash = ReadString(reader, "FileHash"),
        CompanionPath = ReadString(reader, "CompanionPath"),
        CompanionHash = ReadString(reader, "CompanionHash"),
        ComposedFrom = ReadString(reader, "ComposedFrom"),
        ShortName = ReadString(reader, "ShortName"),
        FileSizeBytes = ReadInt64(reader, "FileSizeBytes"),
        FileModifiedUtc = ReadDateTime(reader, "FileModifiedUtc"),
        RegisteredUtc = ReadDateTime(reader, "RegisteredUtc") ?? default,
        LastParsedUtc = ReadDateTime(reader, "LastParsedUtc") ?? default,
        IdentificationName = ReadString(reader, "IdentName"),
        IdentificationType = ReadString(reader, "IdentType"),
        Version = ReadString(reader, "IdentVersion"),
        ModificationDate = ReadString(reader, "IdentModificationDate"),
        SecurityClassification = ReadString(reader, "IdentSecurityClassification"),
        Purpose = ReadString(reader, "IdentPurpose"),
        ApplicationDomain = ReadString(reader, "IdentApplicationDomain"),
        Description = ReadString(reader, "IdentDescription"),
        ObjectClassCount = ReadInt32(reader, "ObjectClassCount"),
        AttributeCount = ReadInt32(reader, "AttributeCount"),
        InteractionClassCount = ReadInt32(reader, "InteractionClassCount"),
        ParameterCount = ReadInt32(reader, "ParameterCount"),
        DataTypeCount = ReadInt32(reader, "DataTypeCount"),
        DimensionCount = ReadInt32(reader, "DimensionCount"),
        ErrorCount = ReadInt32(reader, "ErrorCount"),
        WarningCount = ReadInt32(reader, "WarningCount"),
    };

    /// <summary>
    /// Reads the columns every element table shares, less the qualified name. <c>FomNotes</c> has
    /// no NoteRefs column, so notes read their own.
    /// </summary>
    private static NodeRow ReadNode(SqliteDataReader reader) => new(
        Name: ReadString(reader, "Name") ?? "",
        Semantics: ReadString(reader, "Semantics"),
        NoteRefs: ReadString(reader, "NoteRefs"));

    private static string? ReadString(SqliteDataReader reader, string column) {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static long ReadInt64(SqliteDataReader reader, string column) {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? 0L : reader.GetInt64(ordinal);
    }

    private static long? ReadNullableInt64(SqliteDataReader reader, string column) {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);
    }

    private static int ReadInt32(SqliteDataReader reader, string column) {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? 0 : reader.GetInt32(ordinal);
    }

    private static int? ReadNullableInt32(SqliteDataReader reader, string column) {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);
    }

    /// <summary>Reads a round-trip ISO-8601 timestamp back as a UTC <see cref="DateTime"/>.</summary>
    private static DateTime? ReadDateTime(SqliteDataReader reader, string column) =>
        ParseTimestamp(ReadString(reader, column));

    /// <summary>Parses a stored timestamp, treating anything without a zone as already UTC.</summary>
    private static DateTime? ParseTimestamp(string? text) {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value))
            return null;

        return value.Kind switch {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };
    }

    /// <summary>
    /// The date this file was first registered, when it already is. Null when it is new here, which
    /// is what makes re-registration keep the original date and a first registration take today's.
    /// </summary>
    private DateTime? ReadFirstRegisteredUtc(SqliteTransaction transaction, string fullPath) {
        using var command = CreateCommand(transaction,
            "SELECT RegisteredUtc FROM Foms WHERE FilePath = @path COLLATE NOCASE LIMIT 1;",
            new (string, object?)[] { ("@path", fullPath) });

        var scalar = command.ExecuteScalar();
        return scalar is null or DBNull
            ? null
            : ParseTimestamp(Convert.ToString(scalar, CultureInfo.InvariantCulture));
    }

    /// <summary>Unrecognised stored values degrade to <see cref="FomStandard.Unknown"/>.</summary>
    private static FomStandard ReadStandard(SqliteDataReader reader, string column) {
        var value = ReadInt32(reader, column);
        return Enum.IsDefined(typeof(FomStandard), value) ? (FomStandard)value : FomStandard.Unknown;
    }

    /// <summary>Unrecognised stored values degrade to <see cref="DiagnosticSeverity.Info"/>.</summary>
    private static DiagnosticSeverity ReadSeverity(SqliteDataReader reader, string column) {
        var value = ReadInt32(reader, column);
        return Enum.IsDefined(typeof(DiagnosticSeverity), value) ? (DiagnosticSeverity)value : DiagnosticSeverity.Info;
    }

    /// <summary>
    /// Reads a category stored by name. A missing or unrecognised value, including a number written
    /// before categories were stored by name, degrades to <see cref="FomDiagnosticCategory.Reading"/>,
    /// which is what every row stored before schema 6 reads back as.
    /// </summary>
    private static FomDiagnosticCategory ReadCategory(SqliteDataReader reader, string column) {
        var value = ReadString(reader, column);
        return value is not null && Enum.GetNames(typeof(FomDiagnosticCategory)).Contains(value, StringComparer.Ordinal)
            ? (FomDiagnosticCategory)Enum.Parse(typeof(FomDiagnosticCategory), value)
            : FomDiagnosticCategory.Reading;
    }

    // ---------------------------------------------------------------------------------------
    // Command plumbing
    // ---------------------------------------------------------------------------------------

    /// <summary>Runs a parameterised statement outside any explicit transaction.</summary>
    private void Execute(string sql, params (string Name, object? Value)[] parameters)
        => Execute((SqliteTransaction?)null, sql, parameters);

    /// <summary>Runs a parameterised statement, optionally enlisted in <paramref name="transaction"/>.</summary>
    private void Execute(SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] parameters) {
        using var command = CreateCommand(transaction, sql, parameters);
        command.ExecuteNonQuery();
    }

    /// <summary>Runs a parameterised query, handing every row to <paramref name="handler"/>.</summary>
    private void Query(string sql, Action<SqliteDataReader> handler, params (string Name, object? Value)[] parameters) {
        using var command = CreateCommand(null, sql, parameters);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            handler(reader);
    }

    /// <summary>Runs a parameterised query and returns one item per row, in row order.</summary>
    private List<T> QueryRows<T>(string sql, Func<SqliteDataReader, T> readRow, params (string Name, object? Value)[] parameters) {
        var rows = new List<T>();
        Query(sql, reader => rows.Add(readRow(reader)), parameters);
        return rows;
    }

    /// <summary>
    /// Inserts one row and returns its generated Id. Column names are compile-time literals;
    /// only values are ever parameterised.
    /// </summary>
    private long InsertWithId(SqliteTransaction transaction, string table, params (string Column, object? Value)[] columns) {
        var names = new StringBuilder();
        var placeholders = new StringBuilder();
        var parameters = new (string Name, object? Value)[columns.Length];

        for (var i = 0; i < columns.Length; i++) {
            if (i > 0) {
                names.Append(", ");
                placeholders.Append(", ");
            }

            var placeholder = "@p" + i.ToString(CultureInfo.InvariantCulture);
            names.Append(columns[i].Column);
            placeholders.Append(placeholder);
            parameters[i] = (placeholder, columns[i].Value);
        }

        var sql = $"INSERT INTO {table} ({names}) VALUES ({placeholders}); SELECT last_insert_rowid();";
        using var command = CreateCommand(transaction, sql, parameters);
        var scalar = command.ExecuteScalar();
        return scalar is null || scalar is DBNull ? 0L : Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
    }

    private SqliteCommand CreateCommand(SqliteTransaction? transaction, string sql, (string Name, object? Value)[] parameters) {
        var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, ToDbValue(value));
        return command;
    }

    /// <summary>
    /// Normalises a CLR value for SQLite: nulls become <see cref="DBNull"/>, timestamps become
    /// round-trip ISO-8601 UTC strings, enums and booleans become integers.
    /// </summary>
    private static object ToDbValue(object? value) => value switch {
        null => DBNull.Value,
        DateTime timestamp => FormatUtc(timestamp),
        Enum enumeration => Convert.ToInt64(enumeration, CultureInfo.InvariantCulture),
        bool flag => flag ? 1L : 0L,
        _ => value,
    };

    /// <summary>Formats a timestamp as round-trippable UTC; unspecified kinds are taken to be UTC already.</summary>
    private static string FormatUtc(DateTime value) {
        var utc = value.Kind switch {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };

        return utc.ToString("O", CultureInfo.InvariantCulture);
    }

    // ---------------------------------------------------------------------------------------
    // Paths and lifetime
    // ---------------------------------------------------------------------------------------

    /// <summary>Absolute, comparable form of a source path; returns the input when it cannot be rooted.</summary>
    private static string NormalizePath(string path) {
        try {
            return Path.GetFullPath(path);
        } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException) {
            return path;
        }
    }

    /// <summary>File name component of a path, or the whole path when it has no separator.</summary>
    private static string SafeFileName(string path) {
        try {
            var name = Path.GetFileName(path);
            return string.IsNullOrEmpty(name) ? path : name;
        } catch (ArgumentException) {
            return path;
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <inheritdoc />
    /// <remarks>
    /// Safe to call while another thread is mid-operation: the gate makes this wait for that
    /// operation to finish, and every later call sees <see cref="_disposed"/> and throws
    /// <see cref="ObjectDisposedException"/> from <see cref="ThrowIfDisposed"/> rather than running
    /// against a closed connection.
    /// </remarks>
    public void Dispose() {
        lock (_gate) {
            if (_disposed)
                return;

            _disposed = true;
            _connection.Dispose();
        }
    }
}
