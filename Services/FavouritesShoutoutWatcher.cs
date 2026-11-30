// FavouritesShoutoutWatcher.cs
// keeps one message per shoutout tagged favourite in a dedicated channel.
// strikes the message when the tag or the entry goes away, then unstrikes
// it when the name comes back so mods never chase a repost.

namespace DiscordBot.Services;
using System.Threading;
using Discord;
using Discord.WebSocket;
using DiscordBot;
using DiscordBot.Data;

public class FavouritesShoutoutWatcher : IDisposable
{
    readonly FavouritesData _data;
    readonly FavouritesShoutoutStore _store;
    readonly DiscordSocketClient _client;

    readonly FileSystemWatcher? _watcher;
    readonly SemaphoreSlim _syncLock = new(1, 1);

    readonly ulong _channelId;
    DateTime _lastFileEvent = DateTime.MinValue;
    int _resyncRequested;
    bool _channelMissingLogged;

    public FavouritesShoutoutWatcher(
        FavouritesData data,
        FavouritesShoutoutStore store,
        DiscordSocketClient client)
    {
        _data = data;
        _store = store;
        _client = client;

        string? configured = Environment.GetEnvironmentVariable("FAVOURITES_SHOUTOUT_CHANNEL_ID");
        if (!ulong.TryParse(configured, out _channelId) || _channelId == 0)
        {
            Logger.Log("[FavShoutout] Disabled: FAVOURITES_SHOUTOUT_CHANNEL_ID missing or invalid");
            return;
        }

        string path = Path.GetFullPath("Data/favourites.json");
        string? dir = Path.GetDirectoryName(path);
        if (dir == null) return;

        _watcher = new FileSystemWatcher(dir)
        {
            Filter = Path.GetFileName(path),
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
            EnableRaisingEvents = true
        };

        _watcher.Changed += OnFileChanged;
        _watcher.Created += OnFileChanged;
        _client.Ready += OnReady;
    }

    async Task OnReady() => await SyncAsync();

    void OnFileChanged(object sender, FileSystemEventArgs e) => _ = HandleFileChangeAsync();

    async Task HandleFileChangeAsync()
    {
        if (DateTime.UtcNow - _lastFileEvent < TimeSpan.FromMilliseconds(300))
        {
            Interlocked.Exchange(ref _resyncRequested, 1);
            return;
        }

        _lastFileEvent = DateTime.UtcNow;
        await ResyncAfterDelayAsync();
    }

    async Task ResyncAfterDelayAsync()
    {
        await Task.Delay(50);
        await SyncAsync();
    }

    async Task SyncAsync()
    {
        if (!_syncLock.Wait(0))
        {
            Interlocked.Exchange(ref _resyncRequested, 1);
            return;
        }

        try
        {
            if (_client.GetChannel(_channelId) is not ITextChannel channel)
            {
                if (!_channelMissingLogged)
                {
                    Logger.Log($"[FavShoutout] Channel {_channelId} not found, staying disabled until it exists");
                    _channelMissingLogged = true;
                }
                return;
            }

            _channelMissingLogged = false;
            _data.Reload();

            var desired = new Dictionary<string, FavouritesEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in _data.Entries)
            {
                if (kv.Value.HasTag(FavouriteTags.Shoutout)) desired[kv.Key] = kv.Value;
            }

            var names = new HashSet<string>(desired.Keys.Concat(_store.Records.Keys), StringComparer.OrdinalIgnoreCase);

            foreach (string name in names)
            {
                bool active = desired.TryGetValue(name, out FavouritesEntry? entry);
                string rating = active ? entry?.AgeRating ?? "" : "";

                if (_store.TryGet(name, out FavouritesShoutoutRecord record))
                {
                    rating = active ? rating : record.Rating;
                    string text = FormatLine(name, rating, active);

                    if (record.Active == active &&
                        string.Equals(record.Rating, rating, StringComparison.Ordinal) &&
                        string.Equals(record.Username, name, StringComparison.OrdinalIgnoreCase) &&
                        record.MessageId != 0)
                        continue;

                    IUserMessage? message = await channel.GetMessageAsync(record.MessageId) as IUserMessage;
                    if (message != null)
                        await message.ModifyAsync(m => m.Content = text);
                    else
                    {
                        IUserMessage posted = await channel.SendMessageAsync(text);
                        record.MessageId = posted.Id;
                    }

                    record.Username = name;
                    record.Rating = rating;
                    record.Active = active;
                    _store.Upsert(name, record);
                    continue;
                }

                if (!active) continue;

                IUserMessage newMessage = await channel.SendMessageAsync(FormatLine(name, rating, true));
                _store.Upsert(name, new FavouritesShoutoutRecord
                {
                    Username = name,
                    Rating = rating,
                    MessageId = newMessage.Id,
                    Active = true
                });
            }
        }
        catch (Exception ex)
        {
            Logger.Log($"[FavShoutout] Sync failed: {ex.Message}");
        }
        finally
        {
            _syncLock.Release();

            if (Interlocked.Exchange(ref _resyncRequested, 0) == 1)
                _ = ResyncAfterDelayAsync();
        }
    }

    static string FormatLine(string username, string rating, bool active)
    {
        string line = string.IsNullOrWhiteSpace(rating) ? username : $"{username} ({rating})";
        return active ? line : $"~~{line}~~";
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _client.Ready -= OnReady;
        _syncLock.Dispose();
    }
}
