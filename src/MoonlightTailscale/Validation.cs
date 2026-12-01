using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace MoonlightTailscale;

/// <summary>
/// Strict checks for every value that reaches a command line (ssh, Moonlight) or a network packet.
/// Values are always passed as separate arguments, never through a shell; these rules also block
/// option injection (a value starting with '-') and anything outside the expected characters.
/// </summary>
public static partial class Validation
{
    [GeneratedRegex(@"^(?=.{1,253}\.?$)[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*\.?$")]
    private static partial Regex HostNameRegex();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.-]{0,31}$")]
    private static partial Regex UserRegex();

    [GeneratedRegex(@"^[0-9A-Fa-f]{2}([:-]?)[0-9A-Fa-f]{2}(\1[0-9A-Fa-f]{2}){4}$")]
    private static partial Regex MacRegex();

    public static bool IsHost(string? s) =>
        !string.IsNullOrWhiteSpace(s) && s.Length <= 253 &&
        (IPAddress.TryParse(s, out _) || HostNameRegex().IsMatch(s));

    public static bool IsUser(string? s) => s != null && UserRegex().IsMatch(s);

    public static bool IsPort(int p) => p is > 0 and <= 65535;

    public static bool IsMac(string? s) => s != null && MacRegex().IsMatch(s.Trim());

    /// <summary>"aabbccddeeff" / "aa:bb:cc:dd:ee:ff" → "AA-BB-CC-DD-EE-FF".</summary>
    public static string NormalizeMac(string mac)
    {
        var hex = new string(mac.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        return string.Join('-', Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
    }

    public static byte[] MacBytes(string mac) =>
        NormalizeMac(mac).Split('-').Select(b => System.Convert.ToByte(b, 16)).ToArray();

    /// <summary>Free text shown/passed to Moonlight: printable, no control characters, not an option.</summary>
    public static bool IsDisplayName(string? s, int max = 64) =>
        !string.IsNullOrWhiteSpace(s) && s.Length <= max && !s.StartsWith('-') && s.All(c => !char.IsControl(c));

    public static List<string> ValidateWake(WakeConfig w)
    {
        var e = new List<string>();
        if (string.IsNullOrWhiteSpace(w.Mac) && !w.HasRelay) return e; // wake not set up: allowed
        if (!IsMac(w.Mac)) e.Add("MAC address must look like AA-BB-CC-DD-EE-FF");
        if (w.HasRelay)
        {
            if (!IsHost(w.RelayHost)) e.Add("relay address must be an IP address or host name");
            if (!IsPort(w.RelayPort)) e.Add("relay port must be 1-65535");
            if (!IsUser(w.RelayUser)) e.Add("relay user must be a plain user name (letters, digits, _ . -)");
        }
        return e;
    }

    public static List<string> ValidateHost(HostConfig h)
    {
        var e = new List<string>();
        if (!IsDisplayName(h.Name)) e.Add("name is required (max 64 characters, can't start with '-')");
        if (!IsHost(h.Address)) e.Add("address must be a Tailscale IP or host name");
        if (h.Apps == null || h.Apps.Count == 0) e.Add("at least one app is required");
        else if (h.Apps.Any(a => !IsDisplayName(a, 100))) e.Add("app names can't be empty, start with '-' or contain control characters");
        e.AddRange(ValidateWake(h.Wake ?? new WakeConfig()));
        return e;
    }
}
