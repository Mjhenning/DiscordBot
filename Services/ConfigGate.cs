// ConfigGate.cs
// reports optional ids that were left blank. each missing id only disables
// the feature that needs it, so a fresh clone can boot with a partial .env.

namespace DiscordBot.Services;
using DiscordBot;

public static class ConfigGate
{
    static readonly (string Env, string Feature)[] OptionalIds =
    [
        ("DISCORD_GUILD_ID", "slash command registration"),
        ("AUTO_ROLE_ID", "auto role on join"),
        ("WELCOME_CHANNEL_ID", "welcome messages"),
        ("TODO_CAPTURE_CHANNEL_ID", "todo capture"),
        ("SUGGESTION_CHANNEL_ID", "suggestion redeem output"),
        ("SUGGEST_REWARD_ID", "suggestion redeem"),
        ("QUOTE_REWARD_ID", "quote redeem"),
        ("FAVOURITES_NOTIFY_CHANNEL_ID", "favourite go live embeds"),
        ("FAVOURITES_SHOUTOUT_CHANNEL_ID", "favourite shoutout list"),
        ("TWITCH_NOTIFY_CHANNEL_ID", "twitch go live embeds"),
        ("TWITCH_NOTIFY_ROLE_ID", "twitch notify role mention"),
        ("SCHEDULE_NOTI_ROLE_ID", "schedule role mention"),
        ("LIVE_GUEST_ROLE_ID", "live guest role"),
        ("MOD_LOG_CHANNEL_ID", "moderation logs"),
        ("BOT_OWNER_ID", "owner message requests"),
        ("TWITCH_USER_ID", "twitch api subscriptions")
    ];

    public static void LogDisabled()
    {
        foreach (var (env, feature) in OptionalIds)
        {
            string? value = Environment.GetEnvironmentVariable(env);
            if (string.IsNullOrWhiteSpace(value))
                Logger.Log($"[Config] DISABLED: {feature} ({env} missing)");
        }
    }
}
