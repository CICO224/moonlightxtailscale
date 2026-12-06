using System;
using Microsoft.Toolkit.Uwp.Notifications;

namespace MoonlightTailscale;

/// <summary>Windows toast notifications with optional "Stream now" action button.</summary>
public static class Notifications
{
    public const string ActionKey = "action";
    public const string StreamAction = "stream";
    public const string HostKey = "host";

    private static bool _initialized;

    /// <summary>Subscribes to Windows toast activation callbacks once per process.</summary>
    public static void Init(Action<string> onStreamHost, Action onOpen)
    {
        if (_initialized) return;
        _initialized = true;
        try
        {
            ToastNotificationManagerCompat.OnActivated += args =>
            {
                if (TryParseStreamHost(args.Argument, out var host)) onStreamHost(host);
                else onOpen();
            };
        }
        catch { }
    }

    /// <summary>Shows a Windows toast notification; returns false if toasts are unavailable so the caller can fall back.</summary>
    public static bool TryShow(string title, string message, string? streamHost = null)
    {
        try
        {
            var builder = new ToastContentBuilder()
                .AddText(title)
                .AddText(message);
            if (!string.IsNullOrWhiteSpace(streamHost))
            {
                builder.AddButton(new ToastButton()
                    .SetContent("Stream now")
                    .AddArgument(ActionKey, StreamAction)
                    .AddArgument(HostKey, streamHost));
            }
            builder.Show();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Extracts the target host name from a "Stream now" toast activation argument string.</summary>
    internal static bool TryParseStreamHost(string? argument, out string hostName)
    {
        hostName = "";
        if (string.IsNullOrWhiteSpace(argument)) return false;
        try
        {
            var parsed = ToastArguments.Parse(argument);
            if (parsed.TryGetValue(ActionKey, out var action) &&
                string.Equals(action, StreamAction, StringComparison.OrdinalIgnoreCase) &&
                parsed.TryGetValue(HostKey, out var host) &&
                !string.IsNullOrWhiteSpace(host))
            {
                hostName = host;
                return true;
            }
        }
        catch { }
        return false;
    }
}
