using System;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace RenoDXCommander.Services;

/// <summary>
/// Opens Discord links in the Discord desktop app (<c>discord://</c>) when it is installed,
/// falling back to the original <c>https://</c> URL in the default browser otherwise.
/// </summary>
public static class DiscordLinkHelper
{
    /// <summary>
    /// Converts a Discord web URL (<c>discord.com/channels/...</c>, <c>discord.com/invite/...</c>,
    /// <c>discord.gg/...</c>) to a <c>discord://</c> app URI, or null if the URL isn't a Discord link.
    /// </summary>
    public static Uri? TryToAppUri(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;
        if (uri.Scheme is not ("https" or "http"))
            return null;

        var host = uri.Host.ToLowerInvariant();
        if (host is "discord.com" or "www.discord.com" or "ptb.discord.com" or "canary.discord.com"
                 or "discordapp.com" or "www.discordapp.com")
        {
            if (uri.AbsolutePath.StartsWith("/channels/", StringComparison.OrdinalIgnoreCase)
                || uri.AbsolutePath.StartsWith("/invite/", StringComparison.OrdinalIgnoreCase))
            {
                return new Uri("discord://-" + uri.PathAndQuery);
            }
            return null;
        }

        if (host is "discord.gg" or "www.discord.gg")
        {
            var code = uri.AbsolutePath.Trim('/');
            if (!string.IsNullOrEmpty(code))
                return new Uri($"discord://-/invite/{code}");
        }

        return null;
    }

    /// <summary>True when the Discord desktop app has registered the <c>discord://</c> URL protocol.</summary>
    public static bool IsDiscordAppInstalled()
    {
        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey(@"discord\shell\open\command");
            return key?.GetValue(null) is string cmd && !string.IsNullOrWhiteSpace(cmd);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DiscordLinkHelper.IsDiscordAppInstalled] Registry check failed — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Launches <paramref name="url"/> in the Discord desktop app if installed, otherwise in the default browser.
    /// Must be called on the UI thread.
    /// </summary>
    public static async Task OpenAsync(string url)
    {
        try
        {
            var appUri = TryToAppUri(url);
            if (appUri != null && IsDiscordAppInstalled())
            {
                if (await Windows.System.Launcher.LaunchUriAsync(appUri))
                    return;
            }
            await Windows.System.Launcher.LaunchUriAsync(new Uri(url));
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DiscordLinkHelper.OpenAsync] Failed to open '{url}' — {ex.Message}");
        }
    }
}
