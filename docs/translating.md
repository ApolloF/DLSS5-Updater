# Translating DLSS5 Updater

The app is in English and Russian. It starts in the Windows display language when that has a translation, otherwise in English. **Settings, App, Language** overrides that and is remembered; the new language applies after a restart. `DLSS5Updater.exe --lang ru` runs one session in a language without saving it.

## How the texts are stored

Every text the user sees is a key in `src/DLSSUpdater/Resources/Strings.resx` (English, the default). Each language has a file next to it named after its culture, for example `Strings.ru.resx`.

- XAML: `Text="{v:Loc Key}"` (also in `ToolTip`, `Content`, `AutomationProperties.Name` and `StringFormat={v:Loc Key}`).
- C#: `Loc.T("Key")`, or `Loc.F("Key", a, b)` when the text has `{0}`, `{1}` placeholders. `Loc.Plural("Key", n)` picks the noun form that goes with a count; its resource lists the forms as `one|few|many`.

The log lines (`Log.Info`, `Warn`, `Error`) stay in English on purpose: the log file is what you attach to a bug report.

## Adding a language

1. Copy `Strings.resx` to `Strings.<culture>.resx` (for example `Strings.de.resx`) and translate every `<value>`. Keep the `{0}` placeholders (a translation may leave one out when the sentence doesn't need it), the `|` between plural forms, and product names such as DLSS, OptiScaler, ReShade and MFG.
2. Add the language to `Loc.Languages` in `src/DLSSUpdater/Core/Loc.cs`: its culture code and how it names itself, like `("de", "Deutsch")`. The picker in Settings and the Windows-language detection both read that list.
3. Add the culture to the test in `tests/DLSSUpdater.Tests/LocalizationTests.cs` (the checks that every key has a value and that placeholders match run per language).
4. Run `dotnet build -warnaserror`, `dotnet test`, then look at every window in the new language: `DLSS5Updater.exe --demo --screenshots <folder> --lang <culture>` saves them all. Longer words can clip or wrap, so check the screenshots, not only the test.

## Adding a text

Put the English text in `Strings.resx` under a new key, add the translation to every language file, and use the key in the code or XAML. The test fails when a language lacks a key, so a new text can't be forgotten.
