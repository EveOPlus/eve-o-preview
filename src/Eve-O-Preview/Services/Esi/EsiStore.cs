#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EveOPreview.Configuration.Implementation;
using Microsoft.Data.Sqlite;

namespace EveOPreview.Services.Esi;

// Intentionally has no access token field. A null refresh credential marks a revoked grant.
internal sealed record SavedCharacter(long CharacterId, Guid AuthorizationId, string Name, string Owner, string[] Scopes,
    DateTimeOffset? LastRefresh, string? RefreshToken)
{
    public override string ToString() => nameof(SavedCharacter);
}

/// <summary>Machine DPAPI protects each value before it reaches SQLite, including its journal.
/// Access is controlled by the folder ACL. Keep the same portable path for trusted Windows sessions.
/// Positive keys are EVE character IDs. Key zero is the selection for future sign-ins.</summary>
internal sealed class EsiStore
{
    private readonly string _path;

    public EsiStore(ApplicationPreferences preferences)
        : this(Path.Combine(Path.GetDirectoryName(preferences.FilePath)!, "Esi.sqlite")) { }

    internal EsiStore(string path) => _path = path;
    internal DateTime LastWrite => File.GetLastWriteTimeUtc(_path);

    // Coordinate across Windows sessions without holding a SQLite write transaction across HTTP.
    // Closing the handle (including process exit) releases this character's byte-range lock.
    public async Task<IDisposable> LockAsync(long id, CancellationToken cancellation)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var handle = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
        try
        {
            for (int i = 0; ; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                try { handle.Lock(id, 1); return handle; }
                catch (IOException ex) when ((ex.HResult & 0xffff) == 33) // ERROR_LOCK_VIOLATION
                {
                    if (i >= 300) throw new EsiException("This character is busy in another session. Try again shortly.");
                    await Task.Delay(100, cancellation).ConfigureAwait(false);
                }
            }
        }
        catch { handle.Dispose(); throw; }
    }

    public (List<SavedCharacter> Characters, string[]? PreferredScopes) Load(long? only = null)
    {
        List<SavedCharacter> characters = [];
        string[]? preferred = null;
        if (!File.Exists(_path)) return (characters, preferred);

        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT id, protected FROM authorizations" + (only == null ? "" : " WHERE id = $id");
        if (only != null) command.Parameters.AddWithValue("$id", only.Value);
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            long id = rows.GetInt64(0);
            try
            {
                if (id == 0)
                {
                    preferred = Unprotect<string[]>(0, (byte[])rows[1]).Intersect(EsiScopes.All).ToArray();
                    continue;
                }

                var character = Unprotect<SavedCharacter>(id, (byte[])rows[1]);
                if (character.CharacterId != id || character.Scopes == null || string.IsNullOrWhiteSpace(character.Name))
                    throw new InvalidDataException();
                characters.Add(character);
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException or InvalidDataException or InvalidCastException)
            {
                // Copying the portable folder to another machine must not erase other rows.
                if (id > 0) characters.Add(new(id, Guid.Empty, "#" + id.ToString(CultureInfo.InvariantCulture), "", [], null, null));
                else preferred = []; // A damaged selection must never silently grant a different set of permissions.
            }
        }
        return (characters, preferred);
    }

    public void Save(SavedCharacter character, string[]? preferredScopes = null)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        Upsert(character.CharacterId, Protect(character.CharacterId, character));
        if (preferredScopes != null) Upsert(0, Protect(0, preferredScopes));
        transaction.Commit();

        void Upsert(long id, byte[] ciphertext)
        {
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT OR REPLACE INTO authorizations (id, protected) VALUES ($id, $data)";
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$data", ciphertext);
            command.ExecuteNonQuery();
        }
    }

    public void Remove(long characterId)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM authorizations WHERE id = $id";
        command.Parameters.AddWithValue("$id", characterId);
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = _path, Pooling = false, DefaultTimeout = 2 }.ToString());
        try
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                PRAGMA trusted_schema = OFF;
                PRAGMA secure_delete = ON;
                CREATE TABLE IF NOT EXISTS authorizations (
                    id INTEGER PRIMARY KEY CHECK (id >= 0), protected BLOB NOT NULL
                );
                """;
            command.ExecuteNonQuery();
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    private static byte[] Context(long id) => Encoding.UTF8.GetBytes(
        FormattableString.Invariant($"Eve-O Preview Plus/{EveSso.ClientId}/v1/{id}"));

    private static byte[] Protect<T>(long id, T data)
    {
        byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(data);
        try { return ProtectedData.Protect(plaintext, Context(id), DataProtectionScope.LocalMachine); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    private static T Unprotect<T>(long id, byte[] ciphertext)
    {
        byte[] plaintext = ProtectedData.Unprotect(ciphertext, Context(id), DataProtectionScope.LocalMachine);
        try { return JsonSerializer.Deserialize<T>(plaintext) ?? throw new InvalidDataException(); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }
}
