namespace JitDex.Services;

// UI prototype state only: no account, database, AI call or persistent storage.
public sealed class JournalState
{
    private readonly List<Sighting> _sightings = [];
    public IReadOnlyList<Sighting> Sightings => _sightings;
    public bool LargeText { get; set; }
    public bool HighContrast { get; set; }
    public int SpeechRate { get; set; } = 100;
    public event Action? Changed;
    public void NotifyChanged() => Changed?.Invoke();

    public Sighting Keep(string imageUrl, string fileName)
    {
        var sighting = new Sighting(Guid.NewGuid().ToString("N"), "Unidentified sighting", "", imageUrl,
            "Your photo is ready. Animal identification will be available when the AI service is connected.",
            DateTimeOffset.Now, false, fileName);
        _sightings.Insert(0, sighting);
        return sighting;
    }

    public Sighting? Find(string? id) => _sightings.Concat(Examples).FirstOrDefault(s => s.Id == id);

    public static IReadOnlyList<Sighting> Examples { get; } =
    [
        new("demo-fox", "Red fox", "Vulpes vulpes", "images/fox.svg",
            "A resourceful mammal with a russet coat, pointed ears and a bushy tail. Red foxes live in varied habitats, from woodland edges to urban green spaces.",
            new DateTimeOffset(2026, 10, 18, 9, 40, 0, TimeSpan.Zero), true, "red-fox.svg"),
        new("demo-heron", "Great blue heron", "Ardea herodias", "images/heron.svg",
            "A tall wading bird with a long neck and blue-gray feathers. It often stands motionless in shallow water before striking quickly for fish.",
            new DateTimeOffset(2026, 10, 16, 8, 15, 0, TimeSpan.Zero), true, "great-blue-heron.svg"),
        new("demo-owl", "Barn owl", "Tyto alba", "images/owl.svg",
            "Recognizable by its pale, heart-shaped face, this nocturnal owl hunts over open ground. Soft feathers help it move quietly as it searches for small mammals.",
            new DateTimeOffset(2026, 10, 12, 18, 20, 0, TimeSpan.Zero), true, "barn-owl.svg")
    ];
}

public sealed record Sighting(string Id, string Name, string ScientificName, string ImageUrl,
    string Description, DateTimeOffset CapturedAt, bool IsExample, string FileName);
