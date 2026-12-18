using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DLSSUpdater.Core;

namespace DLSSUpdater.ViewModels;

/// <summary>One line of the "Works in this game" panel. A warning the panel already shows above the list (<paramref name="PanelCaution"/>) isn't repeated on the line.</summary>
public sealed partial class MethodRow(MethodOption option, bool isTop, string? panelCaution = null) : ObservableObject
{
    public MethodOption Option { get; } = option;
    public bool IsTop { get; } = isTop;
    public string? PanelCaution { get; } = panelCaution;
    public string Title => Option.Title;
    public string Summary => Option.Summary;
    public string Reason => Option.Reason;
    public bool IsAddOn => Option.IsAddOn;
    /// <summary>The row is the method the component table installs (<see cref="MethodMatch.Picked"/>). An add-on row is picked while its components are on.</summary>
    [ObservableProperty] private bool _isPicked;
    /// <summary>"Turns on: ..." with the names of the component table's rows, and the install mode the card sets.</summary>
    [ObservableProperty] private string _turnsOn = "";
    /// <summary>On the picked card: the rows on in the table that this card and the add-ons don't bring; null when there are none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAlsoOn))]
    private string? _alsoOn;
    public bool HasAlsoOn => AlsoOn is not null;
    /// <summary>The long reason is open below the row.</summary>
    [ObservableProperty] private bool _isExpanded;
    public string DetailsLabel => IsExpanded ? Loc.T("Hide_details") : Loc.T("Details");
    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(DetailsLabel));

    [RelayCommand]
    private void ToggleDetails() => IsExpanded = !IsExpanded;

    public bool HasWarning => Warning is not null;
    public string? Warning => Option.Warning == PanelCaution ? null : Option.Warning;
    public string StateText => IsAdviceOnly ? Loc.T("Own_section_below") : Option.Availability switch
    {
        Availability.Available => Loc.T("Available"),
        Availability.NeedsSetup => Loc.T("Needs_setup"),
        Availability.Coming => Loc.T("Not_in_the_app_yet"),
        _ => Loc.T("Not_possible_here"),
    };
    public bool HasNeeds => Option.Needs.Count > 0;
    public string NeedsText => Loc.T("Needs") + string.Join("; ", Option.Needs);
    public bool IsSelectable => Option.Selectable;
    /// <summary>A usable method with no components (RenoDX HDR, Luma, DXVK): it is installed from its own section further down the page, so the card only opens its details.</summary>
    public bool IsAdviceOnly => Option.Availability is Availability.Available or Availability.NeedsSetup && Option.Components.Count == 0;
    /// <summary>Dim and disabled cards are the ones that can neither be picked nor opened.</summary>
    public bool IsClickable => IsSelectable || IsAdviceOnly;
    /// <summary>Methods that can't be used are shown dimmed, with the reason they can't.</summary>
    public bool IsDim => Option.Availability is Availability.NotPossible or Availability.Coming;
    public bool IsUnavailable => Option.Availability == Availability.NotPossible;
}

/// <summary>The per-game method advisor: which ways of improving this game the app knows (<see cref="MethodAdvisor"/>); clicking one selects its components.</summary>
public sealed partial class GameViewModel
{
    public ObservableCollection<MethodRow> Methods { get; } = [];
    /// <summary>Add-ons shown under the methods (MFG Unlock): each goes on or off by itself, whichever method is picked.</summary>
    public ObservableCollection<MethodRow> AddOns { get; } = [];

    [ObservableProperty] private string? _adviceBlocked;
    [ObservableProperty] private string? _adviceCaution;
    [ObservableProperty] private string _adviceFooter = "";
    /// <summary>Set when the table matches no card: the rows that are on, so the panel never shows a card the table doesn't install.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomSelection))]
    private string? _customSelection;
    public bool HasCustomSelection => CustomSelection is not null;

    public bool HasAdviceBlocked => AdviceBlocked is not null;
    /// <summary>
    /// The caution shows only when no banner already says it: not under a block, and not when it is just the anti-cheat
    /// warning the page's anti-cheat banner shows above the tabs (a Store-install caution still shows).
    /// </summary>
    public bool HasAdviceCaution => AdviceCaution is not null && AdviceBlocked is null
        && !(Info.AntiCheat is { } ac && AdviceCaution == MethodAdvisor.AntiCheatCaution(ac));
    public bool HasMethods => Methods.Count > 0;
    public bool HasAddOns => AddOns.Count > 0;

    partial void OnAdviceBlockedChanged(string? value)
    {
        OnPropertyChanged(nameof(HasAdviceBlocked));
        OnPropertyChanged(nameof(HasAdviceCaution));
    }
    partial void OnAdviceCautionChanged(string? value) => OnPropertyChanged(nameof(HasAdviceCaution));

    /// <summary>What the advisor needs to know about this game right now.</summary>
    public AdvisorInput AdviceInput()
    {
        var target = SelectedTarget?.Dir ?? Root;
        var store = _s.Store;
        var imported = new HashSet<string>();
        if (File.Exists(ComponentStore.DlssNrFor(EffectiveNrId))) imported.Add(ComponentRegistry.DlssNr);
        if (store.AddonBuilds(AddonKind.RenoDx).Count > 0) imported.Add(ComponentRegistry.RenoDx);
        if (store.AddonBuilds(AddonKind.Lecram).Count > 0) imported.Add(ComponentRegistry.Lecram);
        if (HsfLibrary.Newest() is not null) imported.Add(ComponentRegistry.Hsf);
        var catalog = AdvisorCatalog.For(_s.Catalog?.Document);
        var protectedInstall = MethodAdvisor.IsProtectedStoreInstall(Info);
        return new AdvisorInput(Info, _s.Gpu)
        {
            NativeDlss = Installer.HasNativeDlss(Info, Manifest, target),
            ProtectedInstall = protectedInstall,
            StoreInstall = !protectedInstall && MethodAdvisor.IsStoreInstall(Info),
            OptiCompat = catalog.OptiCompat.Find(Info.Name),
            HudfixIncompatible = catalog.OptiCompat.IsHudfixIncompatible(Info.Name),
            RenoDxMod = catalog.RenoDx?.Match(Info).Mod,
            Luma = _s.Catalog?.LumaPicker?.Pick(Info),
            Imported = imported,
            Lecram = store.LecramBuildFor(EffectiveLecramId) is { } lecram ? LecramBuildInfo.Of(lecram) : null,
            InstalledRoutes = NrAddons.PresentIn(target, Manifest),
        };
    }

    /// <summary>
    /// Recomputes the panel from the game, the GPU, the catalog and the library, never from the rows ticked in the table, so ticking rows
    /// never changes which cards are listed. Called after a load, an install, a library change and when the GPU or the catalog arrive.
    /// </summary>
    public void RefreshAdvice()
    {
        MethodAdvice advice;
        try
        {
            advice = MethodAdvisor.Advise(AdviceInput());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UnsafeManifestException)
        {
            Log.Info($"{Name}: method advice not computed ({ex.Message})");
            advice = new MethodAdvice([], [], null);
        }
        ShowAdvice(advice);
    }

    private void ShowAdvice(MethodAdvice advice)
    {
        var top = advice.Top;
        var keep = Methods.FirstOrDefault(m => m.IsPicked)?.Option;
        var open = Methods.Concat(AddOns).Where(m => m.IsExpanded).Select(m => m.Option).ToList();
        MethodRow Row(MethodOption m, bool isTop) =>
            new(m, isTop, advice.Caution) { IsExpanded = open.Any(o => MethodMatch.SameCard(o, m)) };
        var rows = advice.Choices.Select(m => Row(m, ReferenceEquals(m, top))).ToList();
        var addOns = advice.AddOns.Select(m => Row(m, false)).ToList();
        Methods.Clear();
        foreach (var r in rows) Methods.Add(r);
        AddOns.Clear();
        foreach (var r in addOns) AddOns.Add(r);
        SyncPick(keep);
        AdviceBlocked = advice.Blocked;
        AdviceCaution = advice.Caution;
        AdviceFooter = advice.Methods.Any(m => m.Method is Method.NeuralAddon or Method.OptiScalerNr)
            ? Loc.F("Neural_rendering_runs_a_DLSS_5", _s.Gpu.Label)
            : _s.Gpu.IsKnown ? _s.Gpu.Label : "";
        OnPropertyChanged(nameof(HasMethods));
        OnPropertyChanged(nameof(HasAddOns));
    }

    /// <summary>
    /// Applies a method: its components go on, the install mode follows and the previous card's extras go off (see
    /// <see cref="SelectMethod"/>). Cards without components only open their details; an add-on card switches its components
    /// on or off and leaves the method alone.
    /// </summary>
    [RelayCommand]
    private void PickMethod(MethodRow? row)
    {
        if (row is null) return;
        if (row.IsAddOn)
        {
            ToggleAddOn(row);
            return;
        }
        if (row.IsAdviceOnly)
        {
            row.IsExpanded = !row.IsExpanded;
            return;
        }
        if (!row.IsSelectable) return;
        SelectMethod(row, Methods.FirstOrDefault(m => m.IsPicked));
        SyncPick(row.Option);
    }

    /// <summary>
    /// Marks the card the component table installs (<see cref="MethodMatch.Picked"/>; the card clicked last only breaks a tie), fills
    /// each card's "Turns on" line and the picked card's "Also on" line, or the custom-selection line when no card matches. Runs
    /// after a refresh and whenever the user changes the mode or a component by hand. It never changes which cards are listed.
    /// </summary>
    private void SyncPick(MethodOption? clicked)
    {
        var table = Table();
        var picked = MethodMatch.Picked(Methods.Select(m => m.Option), table, Mode, clicked);
        var outside = MethodMatch.Outside(picked, AddOns.Where(AddOnOn).Select(a => a.Option), table);
        var also = outside.Count > 0 ? MethodMatch.Names(outside, RowName) : null;
        foreach (var m in Methods)
        {
            m.IsPicked = ReferenceEquals(m.Option, picked);
            m.AlsoOn = m.IsPicked ? also : null;
            m.TurnsOn = MethodMatch.TurnsOnText(m.Option, Mode, RowName, CardsMayDropReShade);
        }
        foreach (var a in AddOns)
        {
            a.IsPicked = AddOnOn(a);
            a.TurnsOn = MethodMatch.TurnsOnText(a.Option, Mode, RowName, CardsMayDropReShade);
        }
        CustomSelection = picked is null ? also : null;
    }

    private void SyncPick() => SyncPick(Methods.FirstOrDefault(m => m.IsPicked)?.Option);

    /// <summary>
    /// The cards treat MFG Unlock as able to run without ReShade only while no ReShade of ours is in the game: switching cards never takes an
    /// installed ReShade (and what the user added to it) out for the standalone; only unticking the ReShade row does.
    /// </summary>
    private bool CardsMayDropReShade => MfgStandaloneOk && Manifest?.ReShade != true;

    private Dictionary<string, TableRow> Table()
    {
        var table = new Dictionary<string, TableRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in ComponentTable.Rows)
            if (TableRowOf(r.Id) is { } c) table[r.Id] = new TableRow(c.Visible, c.Enabled);
        return table;
    }

    private ComponentRow? TableRowOf(string id) => ComponentTable.KeyOf(id) is { } key ? Components.FirstOrDefault(c => c.Key == key) : null;

    /// <summary>The name the table shows for a component (the OptiScaler row is named after its build).</summary>
    private string RowName(string id) => TableRowOf(id)?.Name ?? ComponentTable.NameOf(id);

    /// <summary>
    /// Turns on the rows of the method (and the install mode it needs, which ticks or unticks the OptiScaler row), and turns off what
    /// <see cref="MethodMatch.TurnsOff"/> says: the rows only the <paramref name="previous"/> card used (so switching from OptiScaler NR to
    /// OptiScaler leaves the NR runtime off) and the other NR add-ons, keeping what the add-ons that are on need. Nothing is installed
    /// until the user presses Install.
    /// </summary>
    private void SelectMethod(MethodRow row, MethodRow? previous)
    {
        if (!row.IsSelectable) return;
        var off = MethodMatch.TurnsOff(row.Option, ReferenceEquals(previous, row) ? null : previous?.Option, AddOns.Where(AddOnOn).Select(a => a.Option), Mode, CardsMayDropReShade);
        if (row.Option.Mode is { } mode && mode != Mode) Mode = mode;
        foreach (var id in row.Option.Components)
            if (EditableRow(id) is { } component) component.Enabled = true;
        foreach (var id in off)
            if (EditableRow(id) is { } component) component.Enabled = false;
        RefreshStatus();
        OnPropertyChanged(nameof(AnyEnabled));
    }

    /// <summary>An add-on is on while all of its components the page can change are on; it needs no install mode of its own.</summary>
    private bool AddOnOn(MethodRow row)
    {
        var rows = row.Option.Components.Select(EditableRow).Where(c => c is not null).ToList();
        return row.IsSelectable && rows.Count > 0 && rows.All(c => c!.Enabled);
    }

    /// <summary>
    /// Switches an add-on's components on or off; the rows they need follow (<see cref="ComponentTable.Follow"/>: ReShade for MFG Unlock
    /// next to OptiScaler). Turning it off leaves those rows as they are. The picked method, its mode and its components stay as they are.
    /// </summary>
    private void ToggleAddOn(MethodRow row)
    {
        if (!row.IsSelectable) return;
        var on = !AddOnOn(row);
        foreach (var id in row.Option.Components)
            if (EditableRow(id) is { } component) component.Enabled = on;
        SyncPick();
        RefreshStatus();
        OnPropertyChanged(nameof(AnyEnabled));
    }

    private ComponentRow? EditableRow(string id) => TableRowOf(id) is { Visible: true, Editable: true } component ? component : null;
}
