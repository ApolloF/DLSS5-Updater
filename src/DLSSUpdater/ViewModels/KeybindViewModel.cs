using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DLSSUpdater.Core;

namespace DLSSUpdater.ViewModels;

public sealed record KeybindDef(string Label, bool ReShade, string Section, string Key, int DefaultVk)
{
    public static readonly KeybindDef[] Opti =
    [
        new(Loc.T("OptiScaler_menu"), false, "Menu", "ShortcutKey", 0x2D),
        new(Loc.T("FPS_overlay"), false, "Menu", "FpsShortcutKey", 0x21),
        new(Loc.T("FPS_overlay_type"), false, "Menu", "FpsCycleShortcutKey", 0x22),
        new(Loc.T("Frame_generation_on_off"), false, "Menu", "FGShortcutKey", 0x23),
        new(Loc.T("NR_on_off"), false, "DlssNr", "ToggleKey", 0),
    ];

    public static readonly KeybindDef[] ReShadeKeys =
    [
        new(Loc.T("ReShade_overlay"), true, "INPUT", "KeyOverlay", 0x24),
        new(Loc.T("Effects_on_off"), true, "INPUT", "KeyEffects", 0),
        new(Loc.T("Screenshot"), true, "INPUT", "KeyScreenshot", 0x2C),
        new(Loc.T("Reload_effects"), true, "INPUT", "KeyReload", 0),
    ];
}

/// <summary>One hotkey row in settings; reads and writes the matching entry of an ini override list.</summary>
public sealed partial class KeybindViewModel(KeybindDef def, ObservableCollection<IniOverride> list) : ObservableObject
{
    public KeybindDef Def { get; } = def;
    public string Label => Def.Label;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    private bool _capturing;

    private IniOverride? Entry => list.FirstOrDefault(o =>
        o.Section.Equals(Def.Section, StringComparison.OrdinalIgnoreCase) && o.Key.Equals(Def.Key, StringComparison.OrdinalIgnoreCase));

    public Hotkey? Current => Entry is { } e ? (Def.ReShade ? Hotkey.ParseReShade(e.Value) : Hotkey.ParseOpti(e.Value)) : null;

    public bool IsDefault => Current is null;

    public string ButtonText => Capturing ? Loc.T("Press_a_key")
        : Current is { } k ? k.Display()
        : Def.DefaultVk > 0 ? Loc.F("Default_3", Hotkey.KeyName(Def.DefaultVk)) : Loc.T("Default");

    public void Set(Hotkey? key)
    {
        var e = Entry;
        if (key is null)
        {
            if (e is not null) list.Remove(e);
        }
        else
        {
            var value = Def.ReShade ? key.Value.ToReShade() : key.Value.ToOpti();
            if (e is null) list.Add(new IniOverride(Def.Section, Def.Key, value));
            else
            {
                // Replace the object so the overrides grid refreshes too.
                list[list.IndexOf(e)] = new IniOverride(Def.Section, Def.Key, value);
            }
        }
        Capturing = false;
        Refresh();
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(ButtonText));
        OnPropertyChanged(nameof(IsDefault));
    }
}
