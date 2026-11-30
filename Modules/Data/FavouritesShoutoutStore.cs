// FavouritesShoutoutStore.cs
// persists the bot messages that mirror shoutout tagged favourites.
// inactive records stay so a removed name can be unstruck without reposting.

namespace DiscordBot.Data;
using Newtonsoft.Json;

public sealed class FavouritesShoutoutRecord
{
    public string Username { get; set; } = "";
    public string Rating { get; set; } = "";
    public ulong MessageId { get; set; }
    public bool Active { get; set; } = true;
}

public class FavouritesShoutoutStore
{
    const string FilePath = "Data/favouritesShoutoutMessages.json";

    Dictionary<string, FavouritesShoutoutRecord> _records = new(StringComparer.OrdinalIgnoreCase);

    public FavouritesShoutoutStore()
    {
        Load();
    }

    public IReadOnlyDictionary<string, FavouritesShoutoutRecord> Records => _records;

    void Load()
    {
        if (!File.Exists(FilePath))
        {
            Save();
            return;
        }

        string json = File.ReadAllText(FilePath);
        var loaded = JsonConvert.DeserializeObject<List<FavouritesShoutoutRecord>>(json)
                     ?? new List<FavouritesShoutoutRecord>();

        _records = new Dictionary<string, FavouritesShoutoutRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in loaded)
        {
            if (string.IsNullOrWhiteSpace(record.Username)) continue;
            _records[record.Username] = record;
        }
    }

    public bool TryGet(string username, out FavouritesShoutoutRecord record) =>
        _records.TryGetValue(username, out record!);

    public void Upsert(string username, FavouritesShoutoutRecord record)
    {
        _records[username] = record;
        Save();
    }

    void Save()
    {
        string json = JsonConvert.SerializeObject(_records.Values.ToList(), Formatting.Indented);
        File.WriteAllText(FilePath, json);
    }
}
