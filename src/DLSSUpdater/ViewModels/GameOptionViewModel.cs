using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DLSSUpdater.Core;

namespace DLSSUpdater.ViewModels;

/// <summary>
/// The per-game editor of one ini key. It shares the definition (label, choices, help) of the Settings option and
/// reads and writes the game's layer: "Inherit · …" removes the key from the layer, a value overrides the base, and a
/// choice without a value ("Off", "Game setting") unsets a key the base sets.
/// </summary>
public sealed partial class GameOptionViewModel : ObservableObject
{
    /// <summary>
    /// The option tables of Settings, built once and shared by every game: only their label, choices and help are
    /// read here, never their (empty) override lists.
    /// </summary>
    public static class Definitions
    {
        public static readonly IReadOnlyList<IniOptionViewModel> ReShade = SettingsOptions.ReShade([]);
        public static readonly IReadOnlyList<IniOptionViewModel> Mfg = SettingsOptions.Mfg([]);
        public static readonly IReadOnlyList<IniOptionViewModel> RenoDx = SettingsOptions.RenoDx([]);
        public static readonly IReadOnlyList<IniOptionViewModel> Lecram = SettingsOptions.Lecram([]);
        public static readonly IReadOnlyList<IniOptionViewModel> Uplift = SettingsOptions.Uplift([]);
        public static readonly IReadOnlyList<IniOptionViewModel> Nr = SettingsOptions.Nr([]);
        public static readonly IReadOnlyList<IniOptionViewModel> Picture = SettingsOptions.Picture([]);
        public static readonly IReadOnlyList<IniOptionViewModel> Overlay = SettingsOptions.Overlay([]);
        public static readonly IReadOnlyList<IniOptionViewModel> Present = SettingsOptions.Present([]);
        public static readonly IReadOnlyList<IniOptionViewModel> Tonemap = SettingsOptions.Tonemap([]);
        public static readonly IReadOnlyList<IniOptionViewModel> HdrOutput = SettingsOptions.HdrOutput([]);
    }

    private readonly IniOptionViewModel _def;
    private readonly bool _reShade;
    private readonly AppSettings _s;
    private readonly string _gameId;
    private readonly Func<AddonBuild?>? _lecram;
    private readonly Func<(OptiSource Source, string? Tag)>? _opti;
    private readonly Func<bool>? _shown;
    private OptionChoice _inherit = null!;

    /// <param name="lecram">For Lecram's options: the build this game uses, whose generation and label decide availability, hint and choices.</param>
    /// <param name="opti">For OptiScaler's options: the build this game installs, which decides availability, hint and choices.</param>
    /// <param name="shown">For an option shown in one of two groups (MFG Unlock's early load): whether this copy is the one shown now.</param>
    public GameOptionViewModel(IniOptionViewModel definition, bool reShade, AppSettings settings, string gameId, Func<AddonBuild?>? lecram = null,
        Func<(OptiSource Source, string? Tag)>? opti = null, Func<bool>? shown = null)
    {
        _shown = shown;
        _lecram = lecram;
        _opti = opti;
        _def = definition;
        _reShade = reShade;
        _s = settings;
        _gameId = gameId;
        _def.PropertyChanged += (_, e) =>
        {
            if (_lecram is not null) return;
            // The Settings' default build moved: a game that follows the default re-reads its own view.
            if (_opti is not null)
            {
                if (e.PropertyName is nameof(IniOptionViewModel.IsAvailable) or nameof(IniOptionViewModel.Hint) or nameof(IniOptionViewModel.Choices)) Refresh();
                return;
            }
            if (e.PropertyName == nameof(IniOptionViewModel.IsAvailable)) OnPropertyChanged(nameof(IsAvailable));
            else if (e.PropertyName == nameof(IniOptionViewModel.Hint)) OnPropertyChanged(nameof(Hint));
            else if (e.PropertyName == nameof(IniOptionViewModel.Choices)) Refresh();
        };
        Rebuild();
    }

    public bool IsAvailable => (_shown?.Invoke() ?? true) && (OwnView?.IsAvailable ?? _def.IsAvailable);

    public string Label => _def.Label;
    public string Hint => OwnView?.Hint ?? _def.Hint;
    private OptionChoice[] Choices => OwnView?.Choices ?? _def.Choices;
    /// <summary>The view of the game's own Lecram or OptiScaler build; null follows the Settings' default build.</summary>
    private (bool IsAvailable, string Hint, OptionChoice[] Choices)? OwnView
    {
        get
        {
            if (_lecram is not null)
            {
                var build = _lecram();
                return _def.ViewFor(build?.Generation, build?.DetectedLabel);
            }
            if (_opti is null) return null;
            var (source, tag) = _opti();
            return _def.ViewFor(source, tag);
        }
    }
    public string? Topic => _def.Topic;
    public string Tip => _def.Tip;

    public IReadOnlyList<OptionChoice> DisplayChoices { get; private set; } = [];

    private IReadOnlyList<IniOverride> Base => _reShade ? GameConfig.BaseReShade(_s, _gameId) : GameConfig.BaseOpti(_s, _gameId);
    private IniOverride? LayerEntry => GameConfig.LayerEntry(_s.Games.GetValueOrDefault(_gameId), _reShade, _def.Section, _def.Key);

    /// <summary>The key is set for this game (marker and reset button).</summary>
    public bool IsOverridden => LayerEntry is not null;

    private OptionChoice Match(string? value) =>
        Choices.FirstOrDefault(c => IniOptionViewModel.Same(c.Value, value))
        ?? (value is null ? Choices[0] : new OptionChoice(Loc.F("custom_2", value), value, Loc.T("Set_in_the_Advanced_tab")));

    private string BaseLabel => Match(GameConfig.BaseEntry(Base, _def.Section, _def.Key)?.Value).Label;

    public OptionChoice Selected
    {
        get
        {
            if (LayerEntry is not { } e) return _inherit;
            return Match(e.Unset ? null : e.Value);
        }
        set
        {
            if (value is null) return;
            var g = _s.For(_gameId);
            if (ReferenceEquals(value, _inherit)) GameConfig.ClearLayer(g, _reShade, _def.Section, _def.Key);
            else GameConfig.SetLayer(g, _reShade, _def.Section, _def.Key, value.Value,
                GameConfig.BaseEntry(Base, _def.Section, _def.Key) is not null);
            _s.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsOverridden));
        }
    }

    [RelayCommand]
    private void Reset() => Selected = _inherit;

    /// <summary>Re-reads the base (preset or settings changed) and the layer.</summary>
    public void Refresh()
    {
        Rebuild();
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(DisplayChoices));
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(IsOverridden));
    }

    private void Rebuild()
    {
        _inherit = new OptionChoice(Loc.F("Inherit", BaseLabel), null, Loc.T("Follows_the_base_the_preset_or"));
        var choices = new List<OptionChoice> { _inherit };
        choices.AddRange(Choices);
        if (LayerEntry is { Unset: false } e && Choices.All(c => !IniOptionViewModel.Same(c.Value, e.Value)))
            choices.Add(Match(e.Value));
        DisplayChoices = choices;
    }
}
