using System.Collections.Concurrent;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using DiscordBot.Data;

namespace DiscordBot.Modules;

[Group("shoutout", "Manage favourite shoutouts")]
public class ShoutoutModule : InteractionModuleBase<SocketInteractionContext>
{
    const int MaxMenuOptions = 25;

    static readonly ConcurrentDictionary<string, PendingFavourite> Pending = new();

    readonly FavouritesData _data;

    public ShoutoutModule(FavouritesData data)
    {
        _data = data;
    }

    sealed record PendingFavourite(string Username, string? AgeRating);

    //-----SLASH COMMANDS-----
    [SlashCommand("add", "Add a favourite streamer")]
    [RequireRole("🔧 Processes")]
    public async Task Add(
        [Summary("username", "Twitch username")] string username,
        [Summary("ageRating", "Optional rating, for example 18+")] string? ageRating = null)
    {
        username = NormalizeUsername(username);
        if (string.IsNullOrWhiteSpace(username))
        {
            await RespondAsync("Give me a Twitch username.", ephemeral: true);
            return;
        }

        if (_data.Contains(username))
        {
            await RespondAsync($"`{username}` is already a favourite. Use /shoutout edit instead.", ephemeral: true);
            return;
        }

        string id = Guid.NewGuid().ToString("N");
        Pending[id] = new PendingFavourite(username, ageRating);

        await RespondAsync($"Choose tags for `{username}`:", components: TagMenu($"fav_add_tags:{id}"), ephemeral: true);
    }

    [SlashCommand("edit", "Edit an existing favourite")]
    [RequireRole("🔧 Processes")]
    public async Task Edit(
        [Summary("ageRating", "New rating, leave blank to keep the current one")] string? ageRating = null)
    {
        if (_data.Entries.Count == 0)
        {
            await RespondAsync("There are no favourites to edit.", ephemeral: true);
            return;
        }

        string id = Guid.NewGuid().ToString("N");
        Pending[id] = new PendingFavourite("", ageRating);

        await RespondAsync("Choose a streamer to edit:", components: UserMenu($"fav_edit_pick:{id}"), ephemeral: true);
    }

    [SlashCommand("remove", "Remove a favourite streamer")]
    [RequireRole("🔧 Processes")]
    public async Task Remove()
    {
        if (_data.Entries.Count == 0)
        {
            await RespondAsync("There are no favourites to remove.", ephemeral: true);
            return;
        }

        await RespondAsync("Choose a streamer to remove:", components: UserMenu("fav_remove_pick"), ephemeral: true);
    }

    //-----TAG SELECTION-----
    [ComponentInteraction("fav_add_tags:*", ignoreGroupNames: true)]
    [RequireRole("🔧 Processes")]
    public async Task AddTags(string pendingId)
    {
        IReadOnlyList<string> tags = SelectedTags();
        if (tags.Count == 0)
        {
            await RespondAsync("Pick at least one tag.", ephemeral: true);
            return;
        }

        if (!Pending.TryRemove(pendingId, out PendingFavourite? pending))
        {
            await RespondAsync("That selection expired. Run /shoutout add again.", ephemeral: true);
            return;
        }

        if (!_data.Add(pending.Username, tags, pending.AgeRating))
        {
            await RespondAsync($"`{pending.Username}` is already a favourite.", ephemeral: true);
            return;
        }

        _data.Save();
        await RespondAsync($"Added `{pending.Username}` with tags: {string.Join(", ", tags)}.", ephemeral: true);

        if (tags.Contains(FavouriteTags.Discord, StringComparer.OrdinalIgnoreCase))
            await NotifyOwnerAsync(pending.Username);
    }

    [ComponentInteraction("fav_edit_pick:*", ignoreGroupNames: true)]
    [RequireRole("🔧 Processes")]
    public async Task EditPick(string pendingId)
    {
        string username = SelectedValues().FirstOrDefault() ?? "";
        if (!_data.Entries.TryGetValue(username, out FavouritesEntry? entry))
        {
            await RespondAsync("That favourite no longer exists.", ephemeral: true);
            return;
        }

        if (!Pending.TryRemove(pendingId, out PendingFavourite? previous))
        {
            await RespondAsync("That selection expired. Run /shoutout edit again.", ephemeral: true);
            return;
        }

        string id = Guid.NewGuid().ToString("N");
        Pending[id] = new PendingFavourite(username, previous.AgeRating);

        string current = entry.Tags.Count == 0 ? "none" : string.Join(", ", entry.Tags.OrderBy(t => t));
        await RespondAsync(
            $"Editing `{username}`. Current tags: {current}. Current rating: {entry.AgeRating ?? "none"}.",
            components: TagMenu($"fav_edit_tags:{id}"),
            ephemeral: true);
    }

    [ComponentInteraction("fav_edit_tags:*", ignoreGroupNames: true)]
    [RequireRole("🔧 Processes")]
    public async Task EditTags(string pendingId)
    {
        IReadOnlyList<string> tags = SelectedTags();
        if (tags.Count == 0)
        {
            await RespondAsync("Pick at least one tag.", ephemeral: true);
            return;
        }

        if (!Pending.TryRemove(pendingId, out PendingFavourite? pending))
        {
            await RespondAsync("That selection expired. Run /shoutout edit again.", ephemeral: true);
            return;
        }

        if (!_data.Entries.TryGetValue(pending.Username, out FavouritesEntry? entry))
        {
            await RespondAsync("That favourite no longer exists.", ephemeral: true);
            return;
        }

        bool hadDiscord = entry.HasTag(FavouriteTags.Discord);

        _data.SetTags(pending.Username, tags);
        if (!string.IsNullOrWhiteSpace(pending.AgeRating))
            _data.SetAgeRating(pending.Username, pending.AgeRating);
        _data.Save();

        await RespondAsync($"Updated `{pending.Username}` with tags: {string.Join(", ", tags)}.", ephemeral: true);

        if (!hadDiscord && tags.Contains(FavouriteTags.Discord, StringComparer.OrdinalIgnoreCase))
            await NotifyOwnerAsync(pending.Username);
    }

    [ComponentInteraction("fav_remove_pick", ignoreGroupNames: true)]
    [RequireRole("🔧 Processes")]
    public async Task RemovePick()
    {
        string username = SelectedValues().FirstOrDefault() ?? "";
        if (!_data.Remove(username))
        {
            await RespondAsync("That favourite no longer exists.", ephemeral: true);
            return;
        }

        _data.Save();
        await RespondAsync($"Removed `{username}` from favourites.", ephemeral: true);
    }

    //-----OWNER MESSAGE-----
    [ComponentInteraction("fav_owner_message:*", ignoreGroupNames: true)]
    public async Task OwnerMessage(string username)
    {
        if (Context.User.Id != Config.BotOwnerId)
        {
            await RespondAsync("Only the bot owner can write this message.", ephemeral: true);
            return;
        }

        await RespondWithModalAsync<FavouriteMessageModal>(
            $"fav_owner_modal:{username}",
            modifyModal: m => m.WithTitle($"Go live message for {username}"));
    }

    [ModalInteraction("fav_owner_modal:*", ignoreGroupNames: true)]
    public async Task OwnerMessageSubmitted(string username, FavouriteMessageModal modal)
    {
        if (Context.User.Id != Config.BotOwnerId)
        {
            await RespondAsync("Only the bot owner can write this message.", ephemeral: true);
            return;
        }

        if (!_data.Contains(username))
        {
            await RespondAsync($"`{username}` is no longer a favourite.", ephemeral: true);
            return;
        }

        if (string.IsNullOrWhiteSpace(modal.Message))
        {
            await RespondAsync("The message cannot be empty.", ephemeral: true);
            return;
        }

        _data.SetMessage(username, modal.Message.Trim());
        _data.Save();
        await RespondAsync($"Saved the go live message for `{username}`.", ephemeral: true);
    }

    //-----HELPERS-----
    static string NormalizeUsername(string username) => username.Trim().TrimStart('@');

    IReadOnlyList<string> SelectedValues()
    {
        if (Context.Interaction is not SocketMessageComponent component) return Array.Empty<string>();
        return component.Data.Values?.ToList() ?? new List<string>();
    }

    IReadOnlyList<string> SelectedTags() => SelectedValues()
        .Where(v => FavouriteTags.All.Contains(v, StringComparer.OrdinalIgnoreCase))
        .Select(v => v.ToLowerInvariant())
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    static MessageComponent TagMenu(string customId)
    {
        SelectMenuBuilder menu = new SelectMenuBuilder()
            .WithCustomId(customId)
            .WithPlaceholder("Choose tags")
            .WithOptions(FavouriteTags.All
                .Select(t => new SelectMenuOptionBuilder().WithLabel(t).WithValue(t))
                .ToList())
            .WithMinValues(1)
            .WithMaxValues(FavouriteTags.All.Length);

        return new ComponentBuilder().WithSelectMenu(menu).Build();
    }

    MessageComponent UserMenu(string customId)
    {
        List<SelectMenuOptionBuilder> options = _data.Entries.Keys
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .Take(MaxMenuOptions)
            .Select(u => new SelectMenuOptionBuilder().WithLabel(u).WithValue(u))
            .ToList();

        SelectMenuBuilder menu = new SelectMenuBuilder()
            .WithCustomId(customId)
            .WithPlaceholder("Choose a streamer")
            .WithOptions(options)
            .WithMinValues(1)
            .WithMaxValues(1);

        return new ComponentBuilder().WithSelectMenu(menu).Build();
    }

    async Task NotifyOwnerAsync(string username)
    {
        if (Config.BotOwnerId == 0)
        {
            Logger.Log("[Shoutout] BOT_OWNER_ID missing, skipping message request");
            return;
        }

        try
        {
            IUser owner = await Context.Client.GetUserAsync(Config.BotOwnerId);
            IDMChannel dm = await owner.CreateDMChannelAsync();

            MessageComponent components = new ComponentBuilder()
                .WithButton("Write message", $"fav_owner_message:{username}", ButtonStyle.Primary)
                .Build();

            await dm.SendMessageAsync(
                $"`{username}` now has the discord tag. Add the custom go live message.",
                components: components);
        }
        catch (Exception ex)
        {
            Logger.Log($"[Shoutout] Could not DM the owner: {ex.Message}");
        }
    }
}

public class FavouriteMessageModal : IModal
{
    public string Title => "Go live message";

    [InputLabel("Message")]
    [ModalTextInput("fav_message", TextInputStyle.Paragraph,
        placeholder: "Write the go live notification...", maxLength: 1000)]
    public string Message { get; set; } = "";
}
