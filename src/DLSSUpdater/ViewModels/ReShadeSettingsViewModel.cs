using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DLSSUpdater.Core;
using Microsoft.Win32;

namespace DLSSUpdater.ViewModels;

/// <summary>
/// Settings → ReShade add-ons → ReShade: the default build or channel, the library of builds (import, older versions, name,
/// remove), the ReShade.ini template and the Vulkan layer. Logic lives in <see cref="ComponentStore"/>, <see cref="ReShadeIniTemplate"/>
/// and <see cref="VulkanLayer"/>; this only asks and shows.
/// </summary>
public sealed partial class ReShadeSettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly Func<Task> _changed;
    private readonly IVulkanLayerHost _layerHost = new WindowsVulkanLayerHost();
    private bool _reloading;

    public ReShadeSettingsViewModel(MainViewModel main, Func<Task> changed)
    {
        _main = main;
        _changed = changed;
        Reload();
    }

    private AppSettings Settings => _main.S.Settings;
    private ComponentStore Store => _main.S.Store;

    public ObservableCollection<DlssChoice> DefaultChoices { get; } = [];
    public ObservableCollection<DlssChoice> BuildChoices { get; } = [];
    public ObservableCollection<string> LegacyVersions { get; } = [];

    [ObservableProperty] private DlssChoice? _defaultChoice;
    [ObservableProperty] private DlssChoice? _selectedBuildChoice;
    [ObservableProperty] private string _labelText = "";
    [ObservableProperty] private string? _selectedLegacy;
    [ObservableProperty] private string _layerText = "";
    [ObservableProperty] private bool _layerInstalled;
    [ObservableProperty] private bool _layerRemovable;

    public bool AutoDownload
    {
        get => Settings.AutoDownloadReShade;
        set
        {
            if (value == Settings.AutoDownloadReShade) return;
            Settings.AutoDownloadReShade = value;
            Settings.Save();
            OnPropertyChanged();
            _ = _changed();
        }
    }

    public bool HasBuilds => Store.ReShadeBuilds.Count > 0;

    private ReShadeBuild? SelectedBuild => Store.ReShadeBuilds.FirstOrDefault(b => b.Id == SelectedBuildChoice?.Tag);

    /// <summary>What the default stands for now, and what the selected build was checked against.</summary>
    public string Info
    {
        get
        {
            var lines = new List<string>();
            var follows = Store.DefaultReShadeBuild();
            lines.Add(follows is null
                ? (Settings.AutoDownloadReShade ? Loc.T("Nothing_downloaded_yet_the_newest_Stable") : Loc.T("Nothing_imported_and_automatic_download_is"))
                : Loc.F("Default_6", follows.Label, Bits(follows)));
            if (SelectedBuild is { } b)
                lines.Add($"{b.Label} · {Bits(b)} · {b.VerificationText}");
            return string.Join(Environment.NewLine, lines);
        }
    }

    private static string Bits(ReShadeBuild b) => b.Has64 && b.Has32 ? Loc.T("64_bit_and_32_bit") : b.Has64 ? Loc.T("64_bit_only") : Loc.T("32_bit_only");

    public void Reload()
    {
        _reloading = true;
        var pin = Settings.ReShadeId;
        DefaultChoices.Clear();
        DefaultChoices.Add(new DlssChoice(null, Loc.T("Newest_Stable_add_on_build")));
        foreach (var c in new[] { ReShadeChannel.StableNoAddons, ReShadeChannel.Nightly })
            DefaultChoices.Add(new DlssChoice(ReShadePick.ForChannel(c), Loc.T("Newest_6") + ReShadeBuild.ChannelLabel(c).ToLowerInvariant() + (c == ReShadeChannel.Nightly ? Loc.T("CI_build") : "")));
        foreach (var b in Store.ReShadeBuilds) DefaultChoices.Add(new DlssChoice(b.Id, b.Label));
        if (pin is not null && DefaultChoices.All(c => c.Tag != pin)) DefaultChoices.Add(new DlssChoice(pin, Loc.T("Missing_ReShade_build_import_again")));
        DefaultChoice = DefaultChoices.FirstOrDefault(c => c.Tag == pin) ?? DefaultChoices[0];

        var selected = SelectedBuildChoice?.Tag;
        BuildChoices.Clear();
        foreach (var b in Store.ReShadeBuilds) BuildChoices.Add(new DlssChoice(b.Id, b.Label));
        SelectedBuildChoice = BuildChoices.FirstOrDefault(c => c.Tag == selected) ?? BuildChoices.FirstOrDefault();
        LabelText = SelectedBuild?.UserLabel ?? "";
        _reloading = false;
        OnPropertyChanged(nameof(HasBuilds));
        OnPropertyChanged(nameof(Info));
        OnPropertyChanged(nameof(AutoDownload));
        RefreshLayer();
    }

    partial void OnDefaultChoiceChanged(DlssChoice? value)
    {
        if (_reloading || value is null) return;
        Settings.ReShadeId = value.Tag;
        Settings.Save();
        OnPropertyChanged(nameof(Info));
        _ = _changed();
    }

    partial void OnSelectedBuildChoiceChanged(DlssChoice? value)
    {
        if (_reloading) return;
        LabelText = SelectedBuild?.UserLabel ?? "";
        OnPropertyChanged(nameof(Info));
    }

    // ---------- library ----------

    [RelayCommand]
    private async Task Import()
    {
        var dlg = new OpenFileDialog { Filter = Loc.T("ReShade_ReShade64_dll_ReShade32_dll_ReShade"), Title = Loc.T("Select_ReShade64_dll_ReShade32_dll_a") };
        if (dlg.ShowDialog() == true) await ImportFrom(dlg.FileName);
    }

    [RelayCommand]
    private async Task ImportFolder()
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("Select_the_folder_with_ReShade64_dll") };
        if (dlg.ShowDialog() == true) await ImportFrom(dlg.FolderName);
    }

    private async Task ImportFrom(string source)
    {
        try
        {
            var build = await Task.Run(() => Store.ImportReShade(source));
            SelectedBuildChoice = null;
            await _changed();
            SelectedBuildChoice = BuildChoices.FirstOrDefault(c => c.Tag == build.Id);
            await _main.AutoCleanUpAfterImportAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { Log.Error("Import of ReShade failed", ex); Views.Dialog.Show(Loc.T("Import_failed"), UserErrors.Message(ex)); }
    }

    [RelayCommand]
    private async Task Rename()
    {
        if (SelectedBuild is not { } build) return;
        try
        {
            Store.RenameReShade(build.Id, LabelText);
            await _changed();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
        { Log.Error("Could not rename the ReShade build", ex); Views.Dialog.Show(Loc.T("Rename_failed"), UserErrors.Message(ex)); }
    }

    [RelayCommand]
    private async Task Remove()
    {
        if (SelectedBuild is not { } build) return;
        if (!Views.Dialog.Confirm(Loc.T("Remove_from_library"), Loc.F("Remove_ReShade_from_the_library_Games", build.Label), Loc.T("Remove"), danger: true)) return;
        try
        {
            Store.RemoveReShade(build.Id);
            if (Settings.ReShadeId == build.Id) Settings.ReShadeId = null;
            foreach (var g in Settings.Games.Values.Where(g => g.ReShadeId == build.Id)) g.ReShadeId = null;
            Settings.Save();
            Log.Info($"Removed ReShade {build.Label} from the library");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Log.Error("Could not remove the ReShade build", ex); }
        await _changed();
    }

    [RelayCommand]
    private async Task ListOlderVersions()
    {
        var versions = await Store.ReShadeLegacyVersionsAsync(default);
        LegacyVersions.Clear();
        foreach (var v in versions) LegacyVersions.Add(v);
        SelectedLegacy = LegacyVersions.FirstOrDefault();
        if (versions.Count == 0) Views.Dialog.Show(Loc.T("Older_ReShade_versions"), Loc.T("The_list_of_versions_couldn_t"));
    }

    [RelayCommand]
    private async Task DownloadLegacy()
    {
        if (SelectedLegacy is not { } version) return;
        await _main.RunJob(Loc.F("Downloading_ReShade", version), async ct =>
        {
            await Store.DownloadReShadeLegacyAsync(version, _main.TransferProgress(), ct);
            await _changed();
        });
    }

    // ---------- template ----------

    [SuppressMessage("Performance", "CA1822", Justification = "bound from XAML through the view model instance; WPF bindings cannot target static members")]
    public string TemplatePath => AppPaths.ReShadeTemplate;

    [RelayCommand]
    [SuppressMessage("Performance", "CA1822", Justification = "bound from XAML as a command; the generated command needs an instance member")]
    private void EditTemplate()
    {
        try { Process.Start(new ProcessStartInfo(ReShadeIniTemplate.EnsureFile()) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { Log.Error("Could not open the ReShade.ini template", ex); Views.Dialog.Show(Loc.T("Template"), Loc.F("Could_not_open", AppPaths.ReShadeTemplate, UserErrors.Message(ex))); }
    }

    [RelayCommand]
    [SuppressMessage("Performance", "CA1822", Justification = "bound from XAML as a command; the generated command needs an instance member")]
    private void ResetTemplate()
    {
        if (!Views.Dialog.Confirm(Loc.T("Reset_template"), Loc.T("Put_the_shipped_ReShade_ini_template"), Loc.T("Reset"), danger: true)) return;
        try { ReShadeIniTemplate.Reset(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Log.Error("Could not reset the ReShade.ini template", ex); }
    }

    // ---------- Vulkan layer ----------

    public void RefreshLayer()
    {
        var status = VulkanLayer.Status(_layerHost);
        LayerText = status.Text;
        LayerInstalled = status.IsInstalled;
        LayerRemovable = status.State is VulkanLayerState.Installed or VulkanLayerState.Incomplete;
    }

    [RelayCommand]
    private async Task InstallLayer()
    {
        if (!Views.Dialog.Confirm(Loc.T("Install_the_Vulkan_layer"),
                Loc.T("ReShade_reaches_Vulkan_games_through_a"), Loc.T("Install"))) return;
        await _main.RunJob(Loc.T("Installing_the_ReShade_Vulkan_layer"), async ct =>
        {
            var file = await Store.EnsureReShadeAsync(null, 64, _main.TransferProgress(), ct);
            try { await Store.EnsureReShadeAsync(file.Build.Id, 32, _main.TransferProgress(), ct); }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or HttpRequestException)
            { Log.Info($"Vulkan layer: no 32-bit ReShade for this build ({ex.Message}); 64-bit games only"); }
            var build = Store.ReShadeBuilds.First(b => b.Id == file.Build.Id);
            if (VulkanLayer.WhyNotLayer(build) is { } why)
            {
                Views.Dialog.Show(Loc.T("Vulkan_layer_2"), why);
                return;
            }
            await RunElevated(VulkanLayerCommand.InstallArguments(ComponentStore.ReShadeBuildDir(build), build), "installed");
        });
    }

    [RelayCommand]
    private async Task RemoveLayer()
    {
        if (!Views.Dialog.Confirm(Loc.T("Remove_the_Vulkan_layer"), Loc.T("Vulkan_games_stop_loading_ReShade_until"), Loc.T("Remove"), danger: true)) return;
        await _main.RunJob(Loc.T("Removing_the_ReShade_Vulkan_layer"), _ => RunElevated(VulkanLayerCommand.RemoveArguments, "removed"));
    }

    private async Task RunElevated(IReadOnlyList<string> arguments, string done)
    {
        try
        {
            await Task.Run(() => VulkanLayerCommand.RunElevated(arguments));
            Log.Info($"ReShade Vulkan layer {done}");
        }
        catch (OperationCanceledException) { Log.Info("Vulkan layer: the administrator prompt was declined, nothing changed"); }
        catch (VulkanLayerException ex) { Log.Error("Vulkan layer", ex); Views.Dialog.Show(Loc.T("Vulkan_layer_2"), ex.Message); }
        RefreshLayer();
    }
}
