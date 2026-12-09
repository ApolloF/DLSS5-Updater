using System.Globalization;
using System.Resources;

namespace DLSSUpdater.Core;

/// <summary>
/// Looks up every text the UI shows in <c>Resources/Strings.resx</c> (English, the default) or the satellite of the chosen language.
/// The language is set once at start (<see cref="Apply"/>), so static tables like the help topics can read it whenever they are built.
/// </summary>
public static class Loc
{
    /// <summary>Languages with a translation: the culture name and how the language names itself in the picker.</summary>
    public static readonly (string Code, string Name)[] Languages = [("en", "English"), ("ru", "Русский")];

    /// <summary>The <c>Language</c> setting value that follows the Windows display language.</summary>
    public const string Auto = "";

    private static readonly ResourceManager Manager = new("DLSSUpdater.Resources.Strings", typeof(Loc).Assembly);

    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en");

    /// <summary>The Windows display language of this session, kept before <see cref="Use"/> replaces the thread's.</summary>
    public static CultureInfo Windows { get; } = CultureInfo.CurrentUICulture;

    /// <summary>The supported language for a setting value ("" or unknown = the Windows display language, English when that has no translation).</summary>
    public static CultureInfo Resolve(string? setting, CultureInfo windows)
    {
        var code = string.IsNullOrEmpty(setting) ? windows.TwoLetterISOLanguageName : setting;
        foreach (var (c, _) in Languages)
            if (string.Equals(c, code, StringComparison.OrdinalIgnoreCase)) return CultureInfo.GetCultureInfo(c);
        return CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Picks the UI language: the saved choice, or the Windows display language when none was made.</summary>
    public static void Apply(string? setting) => Use(Resolve(setting, Windows));

    internal static void Use(CultureInfo culture)
    {
        Culture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    /// <summary>The text for <paramref name="key"/>; the key itself when it is missing (a test checks that none is).</summary>
    public static string T(string key) => Manager.GetString(key, Culture) ?? key;

    /// <summary>The text for <paramref name="key"/> with its <c>{0}</c> placeholders filled in.</summary>
    public static string F(string key, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(key), args);

    /// <summary>The noun form that goes with a count. The text of <paramref name="key"/> lists the forms separated by '|': one, few, many (English: one and many).</summary>
    public static string Plural(string key, int n)
    {
        var forms = T(key).Split('|');
        return forms[PluralIndex(Culture, n, forms.Length)];
    }

    internal static int PluralIndex(CultureInfo culture, int n, int forms)
    {
        if (forms == 1) return 0;
        if (culture.TwoLetterISOLanguageName != "ru") return n == 1 ? 0 : forms - 1;
        n = Math.Abs(n);
        var last = n % 10;
        var lastTwo = n % 100;
        if (last == 1 && lastTwo != 11) return 0;
        if (last is >= 2 and <= 4 && lastTwo is not (>= 12 and <= 14)) return 1;
        return forms - 1;
    }

    /// <summary>Every key of the English resources; the translation test walks these.</summary>
    internal static IEnumerable<string> Keys()
    {
        var set = Manager.GetResourceSet(CultureInfo.InvariantCulture, true, true)!;
        foreach (System.Collections.DictionaryEntry e in set) yield return (string)e.Key;
    }

    internal static IEnumerable<string> OwnKeys(CultureInfo culture)
    {
        var set = Manager.GetResourceSet(culture, true, false);
        if (set is null) yield break;
        foreach (System.Collections.DictionaryEntry e in set) yield return (string)e.Key;
    }

    /// <summary>The value a culture's own resource file gives <paramref name="key"/>, without falling back to English.</summary>
    internal static string? Own(string key, CultureInfo culture) =>
        Manager.GetResourceSet(culture, true, false)?.GetString(key);
}
