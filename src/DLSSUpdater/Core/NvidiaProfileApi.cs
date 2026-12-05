namespace DLSSUpdater.Core;

/// <summary>
/// The driver-settings calls the app makes, as an interface so everything above <see cref="NvDrs"/> can be tested against a fake
/// and tests never touch a real NVIDIA profile. Profiles are opaque handles of the session that returned them.
/// </summary>
public interface IDrsSession : IDisposable
{
    IntPtr BaseProfile();
    /// <summary>The profile the driver applies to this exe, or null.</summary>
    IntPtr? FindProfileForExe(string exePath);
    IntPtr GetOrCreateProfileForExe(string exePath, string name);
    string ProfileName(IntPtr profile);
    /// <summary>The setting as seen from this profile, or null when no profile holds a value and the driver gives no default for it.</summary>
    NvDrs.Setting? Read(IntPtr profile, uint id);
    /// <summary>
    /// The driver's default for a setting it lists, or null when it doesn't list it: a hidden setting, or an id this driver lacks.
    /// Since driver 621.47 a setting with no value in any profile reads as not found, so this is how the app knows it exists.
    /// </summary>
    uint? DriverDefault(uint id);
    /// <summary>True when the driver has the extended entry points that reach hidden settings (Smooth Motion, RTX HDR, ...).</summary>
    bool HiddenSettings { get; }
    /// <summary>The value this profile itself holds (not NVIDIA's shipped one), or null.</summary>
    uint? Get(IntPtr profile, uint id);
    void Set(IntPtr profile, uint id, uint value);
    /// <summary>Removes the profile's own value; deleting a value that isn't there is fine.</summary>
    void Delete(IntPtr profile, uint id);
    void Save();
}

/// <summary>Opens driver-settings sessions; <see cref="NvDrsProvider"/> is the real one.</summary>
public interface IDrsProvider
{
    bool Available { get; }
    IDrsSession Open();
}

public sealed class NvDrsProvider : IDrsProvider
{
    public bool Available => NvDrs.Available;
    public IDrsSession Open() => NvDrs.Open();
}
