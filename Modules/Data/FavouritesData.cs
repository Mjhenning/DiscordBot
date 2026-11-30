// FavouritesData.cs
// drives Data/favourites.json: the curated list of favourite streamers shared
// between the Discord bot (go-live embeds) and the Twitch bot (first-chat shoutouts).

namespace DiscordBot.Data;
using DiscordBot;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

public static class FavouriteTags
{
    public const string Discord = "discord";
    public const string Twitch = "twitch";
    public const string Shoutout = "shoutout";

    public static readonly string[] All = [Discord, Twitch, Shoutout];
}

public sealed class FavouritesEntry
{
    public string Message { get; set; } = "";
    public HashSet<string> Tags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? AgeRating { get; set; }

    public bool HasTag(string tag) => Tags.Contains(tag);
}

public class FavouritesData
{
    const string FilePath = "Data/favourites.json";

    // usernames seeded on first run, edited afterwards by hand or commands
    static readonly Dictionary<string, string> DefaultFavourites = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Siigynn",   "Fox's favourite matcha obsessed herbalist is live!! Whether it's {game} or karaoke, she's always a blast to have around! 💚" },
        { "its_livinabox", "Go catch our favourite australian goober Livy, whether it's {game} or anything else, there's always a giggle to be shared! 🩷" },
        { "InnocentOfSin", "Definitely not a cult, but brother can this owl yap! 🧡 Go checkout the amazing sin and his sussy but lovely community!" },
        { "BaxxyCH", "Go catch our lovely family from next door, the baxxidents!!! 💜 Make sure to keep up with their chaotic energy on {game}!" },
        { "LaeliaTheCat", "Fox's favourite chef star kitty is live with {game}!!! 🌟 Make sure to go pop in and say hi!!" },
        { "Juliuskat", "Our Finnish Feline from next door is live with {game}! Go show the katpack some love! 🤍" },
        { "violenciakurayami", "Fox's favourite sharkie is busy with {game}, go say hi to our bubbly family, the fishies! 🫧" },
        { "pathetic_softpaw", "You love art right?! Go check out fox's favourite vibe artist, paw paw! Maybe she's up to {game} and not art this time? 🩷" },
        { "Silbers_", "Scug?! The only one I know is Sticky! Go check out this amazing scug and her community (maybe drop a wawa in chat) whether it's {game} or something else!🩶" }
    };

    // username -> favourites entry
    public Dictionary<string, FavouritesEntry> Entries { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    public FavouritesData()
    {
        Load(migrate: true);
    }

    // reload after an external edit, without writing legacy migrations back
    public void Reload() => Load(migrate: false);

    void Load(bool migrate)
    {
        if (!File.Exists(FilePath))
        {
            Entries = new Dictionary<string, FavouritesEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in DefaultFavourites)
                Entries[kv.Key] = new FavouritesEntry { Message = kv.Value, Tags = DefaultTags() };
            Save();
            return;
        }

        string json = File.ReadAllText(FilePath);
        var raw = JsonConvert.DeserializeObject<JObject>(json);
        Entries = new Dictionary<string, FavouritesEntry>(StringComparer.OrdinalIgnoreCase);

        if (raw == null) return;

        bool needsSave = false;

        foreach (var prop in raw.Properties())
        {
            string username = prop.Name;
            var token = prop.Value;

            // old string format: treat as both twitch and discord
            if (token.Type == JTokenType.String)
            {
                Entries[username] = new FavouritesEntry
                {
                    Message = token.Value<string>() ?? "",
                    Tags = DefaultTags()
                };
                needsSave = true;
                continue;
            }

            if (token.Type != JTokenType.Object) continue;

            var obj = (JObject)token;
            string msg = obj.Value<string>("message") ?? "";
            string? ageRating = obj.Value<string>("ageRating");
            if (string.IsNullOrWhiteSpace(ageRating)) ageRating = null;

            HashSet<string> tags;
            var tagsToken = obj["tags"];

            if (tagsToken is JArray arr)
            {
                tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var tagToken in arr)
                {
                    string? rawTag = tagToken.Value<string>();
                    if (string.IsNullOrWhiteSpace(rawTag)) continue;

                    string tag = rawTag.Trim().ToLowerInvariant();
                    if (FavouriteTags.All.Contains(tag, StringComparer.OrdinalIgnoreCase))
                        tags.Add(tag);
                    else
                        Logger.Log($"[FavData] Unknown tag '{rawTag}' for {username}, ignoring");
                }
            }
            else if (obj["type"] != null)
            {
                int type = obj.Value<int?>("type") ?? 0;
                tags = type switch
                {
                    1 => new HashSet<string>([FavouriteTags.Discord], StringComparer.OrdinalIgnoreCase),
                    2 => new HashSet<string>([FavouriteTags.Twitch], StringComparer.OrdinalIgnoreCase),
                    _ => DefaultTags()
                };
                needsSave = true;
            }
            else
            {
                tags = DefaultTags();
                needsSave = true;
            }

            Entries[username] = new FavouritesEntry
            {
                Message = msg,
                Tags = tags,
                AgeRating = ageRating
            };
        }

        if (migrate && needsSave) Save();
    }

    static HashSet<string> DefaultTags() =>
        new([FavouriteTags.Twitch, FavouriteTags.Discord], StringComparer.OrdinalIgnoreCase);

    public void Save()
    {
        var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        foreach (var kv in Entries)
        {
            string[] tags = kv.Value.Tags
                .Where(t => FavouriteTags.All.Contains(t, StringComparer.OrdinalIgnoreCase))
                .Select(t => t.ToLowerInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t)
                .ToArray();

            string msg = kv.Value.Message ?? "";
            if (tags.Contains(FavouriteTags.Discord, StringComparer.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(msg))
                msg = "[missing message for discord notification]";

            dict[kv.Key] = new
            {
                message = msg,
                tags,
                ageRating = string.IsNullOrWhiteSpace(kv.Value.AgeRating) ? null : kv.Value.AgeRating.Trim()
            };
        }

        File.WriteAllText(FilePath, JsonConvert.SerializeObject(dict, Formatting.Indented));
    }

    // case-insensitive lookup, Twitch logins come through lowercase
    public bool Contains(string username) => Entries.ContainsKey(username);

    public bool Add(string username, IEnumerable<string> tags, string? ageRating)
    {
        if (Entries.ContainsKey(username)) return false;

        Entries[username] = new FavouritesEntry
        {
            Message = "",
            Tags = new HashSet<string>(
                tags.Where(t => FavouriteTags.All.Contains(t, StringComparer.OrdinalIgnoreCase))
                    .Select(t => t.ToLowerInvariant()),
                StringComparer.OrdinalIgnoreCase),
            AgeRating = string.IsNullOrWhiteSpace(ageRating) ? null : ageRating.Trim()
        };
        return true;
    }

    public bool HasTag(string username, string tag) =>
        Entries.TryGetValue(username, out FavouritesEntry? entry) && entry.HasTag(tag);

    public void SetTags(string username, IEnumerable<string> tags)
    {
        if (!Entries.TryGetValue(username, out FavouritesEntry? entry)) return;

        entry.Tags = new HashSet<string>(
            tags.Where(t => FavouriteTags.All.Contains(t, StringComparer.OrdinalIgnoreCase))
                .Select(t => t.ToLowerInvariant()),
            StringComparer.OrdinalIgnoreCase);
    }

    public void SetAgeRating(string username, string? ageRating)
    {
        if (!Entries.TryGetValue(username, out FavouritesEntry? entry)) return;
        entry.AgeRating = string.IsNullOrWhiteSpace(ageRating) ? null : ageRating.Trim();
    }

    public void SetMessage(string username, string message)
    {
        if (!Entries.TryGetValue(username, out FavouritesEntry? entry)) return;
        entry.Message = message;
    }

    public bool Remove(string username) => Entries.Remove(username);
}
