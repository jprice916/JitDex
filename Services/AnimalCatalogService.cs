using System.Data;
using System.Text;
using Microsoft.Data.SqlClient;

namespace JitDexServer.Services;

public sealed record AnimalRecord(Guid Id, string SpeciesKey, string Name, string ScientificName, string Description, int PhotoCount);

public sealed class AnimalCatalogService(IConfiguration configuration, PhotoStore photos)
{
    public static string SpeciesKey(string? scientificName, string? commonName)
    {
        var value = string.IsNullOrWhiteSpace(scientificName) ? commonName : scientificName;
        if (string.IsNullOrWhiteSpace(value) || value.Equals("Unidentified Jit", StringComparison.OrdinalIgnoreCase)) return "";
        var normalized = value.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var builder = new StringBuilder(normalized.Length);
        var spacing = false;
        foreach (var character in normalized)
        {
            if (char.IsLetterOrDigit(character)) { builder.Append(character); spacing = false; }
            else if (!spacing && builder.Length > 0) { builder.Append(' '); spacing = true; }
        }
        var key = builder.ToString().Trim();
        if (string.IsNullOrWhiteSpace(scientificName) && key.EndsWith(" jit", StringComparison.Ordinal)) key = key[..^4];
        return key.Length == 0 ? "" : (string.IsNullOrWhiteSpace(scientificName) ? "name:" : "species:") + key;
    }

    public async Task<AnimalRecord?> FindMatchAsync(Guid owner, AnimalIdentification identification, CancellationToken token)
    {
        var key = SpeciesKey(identification.ScientificName, identification.Name);
        if (key.Length == 0) return null;
        await using var db = await OpenAsync(token);
        await EnsureSchemaAsync(db, token);
        await using (var command = db.CreateCommand())
        {
            command.CommandText = "SELECT TOP (1) id, species_key, common_name, scientific_name, description FROM dbo.jitdex_animals WHERE owner_id = @owner AND (species_key = @key OR common_name = @name) ORDER BY CASE WHEN species_key = @key THEN 0 ELSE 1 END, created_at DESC";
            command.Parameters.Add("@owner", SqlDbType.UniqueIdentifier).Value = owner;
            command.Parameters.Add("@key", SqlDbType.NVarChar, 200).Value = key;
            command.Parameters.Add("@name", SqlDbType.NVarChar, 100).Value = identification.Name;
            await using var reader = await command.ExecuteReaderAsync(token);
            if (await reader.ReadAsync(token))
            {
                var result = new AnimalRecord(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), 0);
                await reader.DisposeAsync();
                var all = await photos.ListAsync(owner, token);
                return result with { PhotoCount = all.Count(s => s.AnimalId == result.Id) };
            }
        }

        // Older sightings predate the catalog. Match their saved names and attach them on first use.
        var commonNameKey = SpeciesKey(null, identification.Name);
        var prior = (await photos.ListAsync(owner, token)).Where(s =>
            SpeciesKey(s.ScientificName, s.Name) == key ||
            SpeciesKey(null, s.Name) == commonNameKey).ToList();
        if (prior.Count == 0) return null;
        var id = prior.Select(s => s.AnimalId).FirstOrDefault(value => value.HasValue) ?? Guid.NewGuid();
        var name = prior.Select(s => s.Name).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? identification.Name;
        var scientificName = prior.Select(s => s.ScientificName).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? identification.ScientificName;
        var description = prior.Select(s => s.Description).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? identification.Description;
        await InsertAsync(db, owner, id, key, name, scientificName, description, token);
        foreach (var sighting in prior.Where(s => s.AnimalId != id))
            await photos.SetAnimalIdAsync(owner, Guid.Parse(sighting.Id), id, token);
        return new(id, key, name, scientificName, description, prior.Count);
    }

    public async Task<AnimalRecord> CreateAsync(Guid owner, Guid id, AnimalIdentification identification, CancellationToken token)
    {
        var key = SpeciesKey(identification.ScientificName, identification.Name);
        if (key.Length == 0) key = "sighting:" + id.ToString("N");
        await using var db = await OpenAsync(token);
        await EnsureSchemaAsync(db, token);
        await InsertAsync(db, owner, id, key, identification.Name, identification.ScientificName, identification.Description, token);
        return new(id, key, identification.Name, identification.ScientificName, identification.Description, 0);
    }

    public async Task<AnimalRecord?> GetAsync(Guid owner, Guid id, CancellationToken token)
    {
        await using var db = await OpenAsync(token);
        await EnsureSchemaAsync(db, token);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT species_key, common_name, scientific_name, description FROM dbo.jitdex_animals WHERE owner_id = @owner AND id = @id";
        command.Parameters.Add("@owner", SqlDbType.UniqueIdentifier).Value = owner;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) return null;
        return new(id, reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), 0);
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken token)
    {
        var connectionString = ConfigurationKeys.Read(configuration, ConfigurationKeys.UserDatabase);
        if (string.IsNullOrWhiteSpace(connectionString)) throw new InvalidOperationException("Animal lookup requires the account database connection.");
        var db = new SqlConnection(connectionString);
        await db.OpenAsync(token);
        return db;
    }

    private static async Task EnsureSchemaAsync(SqlConnection db, CancellationToken token)
    {
        await using var command = db.CreateCommand();
        command.CommandText = """
            IF OBJECT_ID(N'dbo.jitdex_animals', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.jitdex_animals (
                    id uniqueidentifier NOT NULL PRIMARY KEY,
                    owner_id uniqueidentifier NOT NULL,
                    species_key nvarchar(200) NOT NULL,
                    common_name nvarchar(100) NOT NULL,
                    scientific_name nvarchar(160) NOT NULL,
                    description nvarchar(1000) NOT NULL,
                    created_at datetimeoffset NOT NULL DEFAULT SYSDATETIMEOFFSET()
                );
                CREATE INDEX IX_jitdex_animals_owner_species ON dbo.jitdex_animals(owner_id, species_key);
            END;
            """;
        await command.ExecuteNonQueryAsync(token);
    }

    private static async Task InsertAsync(SqlConnection db, Guid owner, Guid id, string key, string name, string scientificName, string description, CancellationToken token)
    {
        await using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO dbo.jitdex_animals (id, owner_id, species_key, common_name, scientific_name, description) VALUES (@id, @owner, @key, @name, @scientific, @description)";
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        command.Parameters.Add("@owner", SqlDbType.UniqueIdentifier).Value = owner;
        command.Parameters.Add("@key", SqlDbType.NVarChar, 200).Value = key.Length <= 200 ? key : key[..200];
        command.Parameters.Add("@name", SqlDbType.NVarChar, 100).Value = name.Length <= 100 ? name : name[..100];
        command.Parameters.Add("@scientific", SqlDbType.NVarChar, 160).Value = scientificName.Length <= 160 ? scientificName : scientificName[..160];
        command.Parameters.Add("@description", SqlDbType.NVarChar, 1000).Value = description.Length <= 1000 ? description : description[..1000];
        await command.ExecuteNonQueryAsync(token);
    }
}
