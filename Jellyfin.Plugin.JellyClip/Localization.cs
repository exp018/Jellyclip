using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace Jellyfin.Plugin.JellyClip;

/// <summary>
/// An error meant for the user. The message is in English; the code is the key of the translated text
/// in Web/lang, so each client can show it in its own language.
/// </summary>
public sealed class ClipException : InvalidOperationException
{
    public ClipException(string code, params object[] args)
        : base(Localization.Text("en", code, args))
    {
        Code = code;
        Args = args.Select(a => Convert.ToString(a, CultureInfo.InvariantCulture) ?? string.Empty).ToArray();
    }

    public string Code { get; }

    public string[] Args { get; }
}

/// <summary>Texts embedded from Web/lang (one JSON file per language).</summary>
public static class Localization
{
    private const string Prefix = "Jellyfin.Plugin.JellyClip.Web.lang.";
    private static readonly Lazy<Dictionary<string, Dictionary<string, string>>> Languages = new(Load);
    private static readonly Lazy<string> AllJson = new(() => JsonSerializer.Serialize(Languages.Value));

    /// <summary>All languages as one JSON object, for the client scripts.</summary>
    public static string Json => AllJson.Value;

    /// <summary>Text in the given language, falling back to English.</summary>
    public static string Text(string language, string key, params object[] args)
    {
        var all = Languages.Value;
        if (!(all.TryGetValue(language, out var dict) && dict.TryGetValue(key, out var text))
            && !(all.TryGetValue("en", out var en) && en.TryGetValue(key, out text)))
        {
            return key;
        }

        // Not string.Format: arguments and texts may contain braces (e.g. ffmpeg output).
        for (var i = 0; i < args.Length; i++)
        {
            text = text!.Replace("{" + i.ToString(CultureInfo.InvariantCulture) + "}", Convert.ToString(args[i], CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }

        return text!;
    }

    /// <summary>First supported language of an Accept-Language header (for plain pages without a script).</summary>
    public static string FromAcceptLanguage(string? header)
    {
        foreach (var part in (header ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var language = part.Split(';')[0].Trim().Split('-')[0].ToLowerInvariant();
            var match = Languages.Value.Keys.FirstOrDefault(k => string.Equals(k.Split('-')[0], language, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return "en";
    }

    private static Dictionary<string, Dictionary<string, string>> Load()
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            result[name[Prefix.Length..^".json".Length]] = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new Dictionary<string, string>();
        }

        return result;
    }
}
