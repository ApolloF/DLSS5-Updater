using System.Globalization;
using System.Text.RegularExpressions;
using System.Collections.ObjectModel;
using DLSSUpdater.Core;
using DLSSUpdater.ViewModels;

namespace DLSSUpdater.Tests;

/// <summary>Every text the UI shows has a key in Strings.resx and a translation in each language; see docs/translating.md.</summary>
[Collection(CultureCollection.Name)]
public sealed partial class LocalizationTests
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru");

    [GeneratedRegex(@"\{(\d+)(?:[:,][^}]*)?\}")]
    private static partial Regex Placeholder();

    private static HashSet<string> Placeholders(string text) => Placeholder().Matches(text).Select(m => m.Groups[1].Value).ToHashSet();

    [Fact]
    public void Every_key_has_a_Russian_value()
    {
        var missing = Loc.Keys().Where(k => string.IsNullOrEmpty(Loc.Own(k, Russian))).Order().ToList();
        Assert.True(missing.Count == 0, "No Russian value for: " + string.Join(", ", missing));
    }

    [Fact]
    public void Russian_has_no_keys_the_English_lacks()
    {
        var english = Loc.Keys().ToHashSet();
        var stale = Loc.OwnKeys(Russian).Where(k => !english.Contains(k)).Order().ToList();
        Assert.True(stale.Count == 0, "Russian keys without an English one: " + string.Join(", ", stale));
    }

    [Fact]
    public void Russian_only_uses_placeholders_the_English_has()
    {
        var bad = Loc.Keys().Where(k => Loc.Own(k, Russian) is { } ru && !Placeholders(ru).IsSubsetOf(Placeholders(Loc.Own(k, CultureInfo.InvariantCulture)!))).Order().ToList();
        Assert.True(bad.Count == 0, "Placeholders that don't exist in the English text: " + string.Join(", ", bad));
    }

    [Fact]
    public void Plural_forms_are_listed_in_every_language()
    {
        foreach (var key in Loc.Keys().Where(k => k.StartsWith("Count_", StringComparison.Ordinal)))
        {
            Assert.Equal(3, Loc.Own(key, CultureInfo.InvariantCulture)!.Split('|').Length);
            Assert.Equal(3, Loc.Own(key, Russian)!.Split('|').Length);
        }
    }

    [Fact]
    public void Every_key_used_by_the_app_exists()
    {
        var src = SourceFolder();
        var known = Loc.Keys().ToHashSet();
        var used = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal))
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .SelectMany(f => UsedKeys().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value + m.Groups[2].Value))
            .Distinct().Order().ToList();
        var missing = used.Where(k => !known.Contains(k)).ToList();
        Assert.True(missing.Count == 0, "Used but not in Strings.resx: " + string.Join(", ", missing));
        Assert.NotEmpty(used);
    }

    [GeneratedRegex(@"(?:Loc\.(?:T|F|Plural)\(""|\{v:Loc )([A-Za-z0-9_]+)()")]
    private static partial Regex UsedKeys();

    private static string SourceFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "DLSSUpdater");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("src/DLSSUpdater not found above " + AppContext.BaseDirectory);
    }

    [Theory]
    [InlineData("", "ru", "ru")]
    [InlineData("", "ru-RU", "ru")]
    [InlineData("", "de-DE", "en")]
    [InlineData("", "en-US", "en")]
    [InlineData("en", "ru", "en")]
    [InlineData("ru", "de", "ru")]
    [InlineData("xx", "ru", "en")]
    [InlineData(null, "ru", "ru")]
    public void The_language_follows_the_setting_then_Windows(string? setting, string windows, string expected) =>
        Assert.Equal(expected, Loc.Resolve(setting, CultureInfo.GetCultureInfo(windows)).Name);

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    [InlineData(5, 2)]
    [InlineData(11, 2)]
    [InlineData(12, 2)]
    [InlineData(21, 0)]
    [InlineData(22, 1)]
    [InlineData(25, 2)]
    [InlineData(0, 2)]
    public void Russian_plural_forms(int n, int index) => Assert.Equal(index, Loc.PluralIndex(Russian, n, 3));

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 2)]
    [InlineData(0, 2)]
    public void English_has_one_and_many(int n, int index) => Assert.Equal(index, Loc.PluralIndex(CultureInfo.GetCultureInfo("en"), n, 3));

    [Fact]
    public void The_language_setting_defaults_to_the_Windows_language() => Assert.Equal(Loc.Auto, new AppSettings().Language);

    [Fact]
    public void Ini_sections_keys_and_values_do_not_change_with_the_language()
    {
        static List<string> Describe()
        {
            static ObservableCollection<IniOverride> L() => new();
            IniOptionViewModel[][] all = [SettingsOptions.ReShade(L()), SettingsOptions.Mfg(L()), SettingsOptions.RenoDx(L()), SettingsOptions.Lecram(L()),
                SettingsOptions.Nr(L()), SettingsOptions.Tonemap(L()), SettingsOptions.HdrOutput(L()), SettingsOptions.Uplift(L())];
            return all.SelectMany(a => a).Select(o => $"[{o.Section}] {o.Key} = {string.Join("|", o.Choices.Select(c => c.Value ?? "-"))}").ToList();
        }
        var english = Describe();
        var before = Loc.Culture;
        List<string> russian;
        try
        {
            Loc.Use(Russian);
            russian = Describe();
        }
        finally { Loc.Use(before); }
        Assert.Equal(english, russian);
    }
}

/// <summary>Tests that switch the UI language run alone, so no other test sees a changed culture.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CultureCollection
{
    public const string Name = "Culture";
}
