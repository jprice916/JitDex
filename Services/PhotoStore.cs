using System.Security.Claims;
using System.Text;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace JitDexServer.Services;

public sealed class PhotoStore(IConfiguration configuration)
{
    public const int MaxBytes = 15 * 1024 * 1024;
    private BlobContainerClient Container(Guid owner) =>
        new(ConfigurationKeys.Read(configuration, ConfigurationKeys.ImageStorage)
            ?? throw new InvalidOperationException("Image storage is not configured."),
            $"jitdex-{owner:N}");

    public static Guid? Owner(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public async Task SaveAsync(Guid owner, Guid id, string fileName, byte[] bytes, CancellationToken token, AnimalIdentification? identification = null,
        SightingLocation? location = null, Guid? animalId = null, DateTimeOffset? capturedAt = null)
    {
        var mime = bytes.Length >= 12 ? bytes switch
        {
            [0xff, 0xd8, 0xff, ..] => "image/jpeg",
            [137, 80, 78, 71, 13, 10, 26, 10, ..] => "image/png",
            [82, 73, 70, 70, _, _, _, _, 87, 69, 66, 80, ..] => "image/webp",
            _ => null
        } : null;
        if (mime is null || bytes.Length > MaxBytes) throw new InvalidDataException();
        var container = Container(owner);
        await container.CreateIfNotExistsAsync(cancellationToken: token);
        var blob = container.GetBlobClient(id.ToString("N"));
        var options = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = mime },
            Metadata = new Dictionary<string, string> { ["filename"] = Encode(Path.GetFileName(fileName)) },
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All }
        };
        if (identification is not null)
        {
            options.Metadata["name"] = Encode(identification.Name);
            options.Metadata["scientificname"] = Encode(identification.ScientificName);
            options.Metadata["description"] = Encode(identification.Description);
        }
        if (animalId is Guid groupId) options.Metadata["animalid"] = groupId.ToString("N");
        if (capturedAt is DateTimeOffset recordedAt) options.Metadata["capturedat"] = recordedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        if (location is not null && location.Latitude is >= -90 and <= 90 && location.Longitude is >= -180 and <= 180)
        {
            options.Metadata["locationlabel"] = Encode(location.Label);
            options.Metadata["latitude"] = location.Latitude.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            options.Metadata["longitude"] = location.Longitude.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        }
        try { await blob.UploadAsync(BinaryData.FromBytes(bytes), options, token); }
        catch (RequestFailedException ex) when (ex.ErrorCode == "BlobAlreadyExists" || ex.Status == 412) { }
    }

    public async Task RemoveAsync(Guid owner, Guid id) =>
        await Container(owner).GetBlobClient(id.ToString("N")).DeleteIfExistsAsync();

    public async Task<int> CountAsync(Guid owner, CancellationToken token)
    {
        var count = 0;
        try
        {
            await foreach (var blob in Container(owner).GetBlobsAsync(cancellationToken: token))
            {
                if (Guid.TryParseExact(blob.Name, "N", out _)) count++;
            }
        }
        catch (RequestFailedException ex) when (ex.ErrorCode == "ContainerNotFound")
        {
            // A user's container is created when they save their first Jit.
            return 0;
        }
        return count;
    }

    public async Task<List<Sighting>> ListAsync(Guid owner, CancellationToken token = default)
    {
        var container = Container(owner);
        var items = new List<Sighting>();
        if (!await container.ExistsAsync(token)) return items;
        await foreach (var blob in container.GetBlobsAsync(new GetBlobsOptions { Traits = BlobTraits.Metadata }, cancellationToken: token))
        {
            if (!Guid.TryParseExact(blob.Name, "N", out _)) continue;
            var name = Decode(blob.Metadata, "name");
            var scientificName = Decode(blob.Metadata, "scientificname");
            double? latitude = blob.Metadata.TryGetValue("latitude", out var latitudeText) && double.TryParse(latitudeText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lat) ? lat : null;
            double? longitude = blob.Metadata.TryGetValue("longitude", out var longitudeText) && double.TryParse(longitudeText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lon) ? lon : null;
            var capturedAt = blob.Metadata.TryGetValue("capturedat", out var capturedAtText) && DateTimeOffset.TryParse(capturedAtText, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var parsedAt)
                ? parsedAt : blob.Properties.CreatedOn.GetValueOrDefault();
            Guid? animalId = blob.Metadata.TryGetValue("animalid", out var animalIdText) && Guid.TryParseExact(animalIdText, "N", out var parsedAnimalId) ? parsedAnimalId : null;
            items.Add(new(blob.Name, name.Length == 0 ? "Unidentified Jit" : name, scientificName, $"/photos/{blob.Name}",
                Decode(blob.Metadata, "description"), capturedAt,
                false, Decode(blob.Metadata, "filename"), name.Length == 0 && blob.Metadata.ContainsKey("description"),
                Decode(blob.Metadata, "locationlabel") is { Length: > 0 } label ? label : null, latitude, longitude, animalId));
        }
        return items.OrderByDescending(s => s.CapturedAt).ToList();
    }

    public async Task<AnimalIdentification> SetDescriptionAsync(Guid owner, Guid id, AnimalIdentification description, CancellationToken token)
    {
        var blob = Container(owner).GetBlobClient(id.ToString("N"));
        var properties = (await blob.GetPropertiesAsync(cancellationToken: token)).Value;
        var metadata = properties.Metadata;
        if (metadata.ContainsKey("name")) return ReadIdentification(metadata);
        metadata["name"] = Encode(description.Name);
        metadata["scientificname"] = Encode(description.ScientificName);
        metadata["description"] = Encode(description.Description);
        try { await blob.SetMetadataAsync(metadata, new BlobRequestConditions { IfMatch = properties.ETag }, token); }
        catch (RequestFailedException ex) when (ex.Status == 412)
        {
            return ReadIdentification((await blob.GetPropertiesAsync(cancellationToken: token)).Value.Metadata);
        }
        return description;
    }

    public async Task SetAnimalIdAsync(Guid owner, Guid id, Guid animalId, CancellationToken token)
    {
        var blob = Container(owner).GetBlobClient(id.ToString("N"));
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var properties = (await blob.GetPropertiesAsync(cancellationToken: token)).Value;
            var metadata = properties.Metadata;
            metadata["animalid"] = animalId.ToString("N");
            try
            {
                await blob.SetMetadataAsync(metadata, new BlobRequestConditions { IfMatch = properties.ETag }, token);
                return;
            }
            catch (RequestFailedException ex) when (ex.Status == 412 && attempt < 2) { }
        }
        throw new InvalidOperationException("The Jit metadata changed while it was being grouped.");
    }

    public async Task<IResult> ReadAsync(Guid id, HttpContext context)
    {
        if (Owner(context.User) is not Guid owner) return Results.Unauthorized();
        return await ReadAsync(owner, id, context);
    }

    public async Task<IResult> ReadAsync(Guid owner, Guid id, HttpContext context)
    {
        try
        {
            var data = (await Container(owner).GetBlobClient(id.ToString("N"))
                .DownloadStreamingAsync(cancellationToken: context.RequestAborted)).Value;
            context.Response.Headers.CacheControl = "private, no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.ContentSecurityPolicy = "sandbox";
            return Results.Stream(data.Content, data.Details.ContentType);
        }
        catch (RequestFailedException ex) when (ex.Status == 404) { return Results.NotFound(); }
    }

    private static AnimalIdentification ReadIdentification(IDictionary<string, string> metadata) =>
        new(Decode(metadata, "name"), Decode(metadata, "description"));

    private static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
    private static string Decode(IDictionary<string, string> metadata, string key) =>
        metadata.TryGetValue(key, out var value) ? Encoding.UTF8.GetString(Convert.FromBase64String(value)) : "";
}





