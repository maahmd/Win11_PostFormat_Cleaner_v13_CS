using System.IO;
using System.Windows;

namespace Win11Cleaner.Core;

/// <summary>
/// Central Arabic / English localization helper for zero-restart live switching.
/// </summary>
public static class L
{
    public static string CurrentLang { get; private set; } = "ar";
    public static bool IsEn => CurrentLang == "en";

    public static string T(string ar, string en) => IsEn ? en : ar;

    public static string Normalize(string? lang) =>
        string.Equals(lang?.Trim(), "en", StringComparison.OrdinalIgnoreCase) ? "en" : "ar";

    public static string ResolveInitialLanguage(string? savedLang)
    {
        if (!string.IsNullOrWhiteSpace(savedLang))
            return Normalize(savedLang);

        try
        {
            string handoffPath = Path.Combine(RuntimePaths.DataDir, "installer_lang.txt");
            if (File.Exists(handoffPath))
            {
                string raw = File.ReadAllText(handoffPath).Trim();
                if (!string.IsNullOrWhiteSpace(raw))
                    return Normalize(raw);
            }
        }
        catch { }

        return "ar";
    }

    public static void SetLanguage(string? lang, bool updateWpfResources = true)
    {
        CurrentLang = Normalize(lang);

        if (!updateWpfResources || Application.Current == null)
            return;

        try
        {
            var merged = Application.Current.Resources.MergedDictionaries;
            for (int i = merged.Count - 1; i >= 0; i--)
            {
                string? src = merged[i].Source?.OriginalString;
                if (src != null && src.Contains("Localization/Strings.", StringComparison.OrdinalIgnoreCase))
                    merged.RemoveAt(i);
            }

            merged.Add(new ResourceDictionary
            {
                Source = new Uri($"Localization/Strings.{CurrentLang}.xaml", UriKind.Relative)
            });
        }
        catch { }
    }
}
