using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DLSSUpdater.Core;

namespace DLSSUpdater.ViewModels;

/// <summary>"What's new" behind a component chip: a short summary of the latest release and a link to its notes.</summary>
public sealed partial class ReleaseNewsViewModel(Component component, string initialName, AppSettings settings) : ObservableObject
{
    /// <summary>What the chip is called in messages; the OptiScaler chip follows the selected build.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    private string _name = initialName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Available))]
    private string? _tag;

    [ObservableProperty] private string? _meta;
    [ObservableProperty] private string? _url;
    [ObservableProperty] private ReleaseSummary _summary = ReleaseSummary.Empty;
    /// <summary>Released after the last one the user looked at; shown as a dot on the chip.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    private bool _isNew;
    [ObservableProperty] private bool _isOpen;

    public bool Available => Tag is not null;

    /// <summary>What a screen reader says for the chip; the accent dot for a new release is colour-only otherwise.</summary>
    public string AutomationName => Loc.F("Release_notes_for", Name, (IsNew ? ", new release" : ""));

    public void Load(ReleaseInfo? r)
    {
        Tag = r?.Tag;
        if (r is null)
        {
            IsOpen = IsNew = false;
            return;
        }

        Url = ReleaseNotes.Url(component, r.Tag);
        Summary = ReleaseNotes.Summarize(r.Notes, r.Tag);
        Meta = string.Join(" · ", new[]
        {
            r.Prerelease ? Loc.T("Pre_release") : null,
            r.Published?.ToLocalTime().ToString(Loc.T("d_MMM_yyyy"), CultureInfo.CurrentCulture),
        }.OfType<string>());

        // Offline the newest downloaded release stands in; it can be older than what was seen online.
        var seen = settings.SeenReleases.Count;
        IsNew = !r.FromCache && ReleaseNotes.IsUnseen(settings.SeenReleases, component, r.Tag);
        var changed = settings.SeenReleases.Count != seen;
        if (IsNew && ReleaseNotes.Announce(settings.AnnouncedReleases, component, r.Tag))
        {
            changed = true;
            var what = Summary.Headline ?? (Summary.Points is [var firstPoint, ..] ? firstPoint : null);
            Log.Info($"New {Name} {r.Tag}{(what is null ? "" : ": " + what)} (click its version for what's new)");
        }
        if (changed) settings.Save();
    }

    /// <summary>Closing the popup counts as having read it.</summary>
    partial void OnIsOpenChanged(bool value)
    {
        if (value || !IsNew || Tag is null) return;
        ReleaseNotes.MarkSeen(settings.SeenReleases, component, Tag);
        settings.Save();
        IsNew = false;
    }

    [RelayCommand]
    private void OpenNotes()
    {
        if (Url is not null) MainViewModel.OpenUrl(Url);
        IsOpen = false;
    }
}
