using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Resources;

namespace ArchVision.Application.Localization;

public static class Texts
{
    private static readonly ResourceManager Resources =
        new("ArchVision.Application.Localization.Strings", typeof(Texts).Assembly);

    public static CultureInfo Culture { get; set; } = CultureInfo.GetCultureInfo("ru-RU");

    public static string Get(string key, params object?[] args)
    {
        var value = Resources.GetString(key, Culture) ?? throw new MissingManifestResourceException(key);
        return args.Length == 0 ? value : string.Format(Culture, value, args);
    }

    // Use the neutral catalog for keys so a missing translation falls back to Russian.
    public static IEnumerable<KeyValuePair<string, string>> UiStrings()
    {
        foreach (DictionaryEntry item in Resources.GetResourceSet(CultureInfo.InvariantCulture, true, true)!)
            if (item.Key is string key && key.StartsWith("Ui.", StringComparison.Ordinal))
                yield return new(key, Get(key));
    }
}
