using System;
using System.Reflection;
using BepInEx.Bootstrap;

namespace Orbit.Interop;

/// <summary>
/// Reads INK's public read API (<c>INK.Api.InkTelemetry</c> in INK.dll) by reflection, without a compile reference.
/// INK is resolved only once its plugin GUID is in <see cref="Chainloader.PluginInfos"/>. Every failure to resolve the
/// API is logged once and the bridge then answers as if INK were absent. INK disables itself when SAIN is installed,
/// and its API then answers false for every bot. Main thread only, queried after boot (never from a static constructor).
/// </summary>
public static class InkBridge
{
    private const string InkGuid = "com.rootdarkarchon.ink";
    private const string TelemetryTypeName = "INK.Api.InkTelemetry";
    private const string UnassignedPersonality = "Unassigned";

    private static bool _resolved;
    private static Func<string, bool> _isInkBot;
    private static Func<string, bool> _isControlled;
    private static MethodInfo _tryGetSnapshot;
    private static PropertyInfo _personality;
    private static bool _snapshotFaulted;

    /// <summary>True when the INK plugin is loaded and its API resolved.</summary>
    public static bool Loaded
    {
        get { Resolve(); return _isInkBot != null; }
    }

    /// <summary>True when INK registered a bot with this profile id in the current raid; false when INK is absent.</summary>
    public static bool IsInkBot(string profileId)
    {
        Resolve();
        return _isInkBot != null && _isInkBot(profileId);
    }

    /// <summary>True while INK steers the bot; false when INK is absent.</summary>
    public static bool IsControlled(string profileId)
    {
        Resolve();
        return _isControlled != null && _isControlled(profileId);
    }

    /// <summary>
    /// The INK personality name of the bot (same names as SAIN's), or null while it is not known yet: INK absent, bot not
    /// registered, or personality not drawn (<c>Unassigned</c>). Allocates; for the rare squad personality resolution only.
    /// </summary>
    public static string GetPersonalityName(string profileId)
    {
        Resolve();
        if (_tryGetSnapshot == null || _snapshotFaulted || string.IsNullOrEmpty(profileId)) return null;
        try
        {
            var args = new object[] { profileId, null };
            if (!(bool)_tryGetSnapshot.Invoke(null, args)) return null;
            var name = _personality.GetValue(args[1]).ToString();
            return name == UnassignedPersonality ? null : name;
        }
        catch (Exception ex)
        {
            _snapshotFaulted = true;
            Log.Always($"INK personality read failed, personalities fall back to Average: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private static void Resolve()
    {
        if (_resolved) return;
        _resolved = true;
        if (!Chainloader.PluginInfos.TryGetValue(InkGuid, out var info)) return;
        try
        {
            var telemetry = info.Instance.GetType().Assembly.GetType(TelemetryTypeName, true);
            var isInkBot = Bind(telemetry, "IsInkBot");
            var isControlled = Bind(telemetry, "IsControlled");
            var tryGetSnapshot = telemetry.GetMethod("TryGetSnapshot", BindingFlags.Public | BindingFlags.Static)
                ?? throw new MissingMethodException(TelemetryTypeName, "TryGetSnapshot");
            var snapshotType = tryGetSnapshot.GetParameters()[1].ParameterType.GetElementType();
            var personality = snapshotType.GetProperty("Personality", BindingFlags.Public | BindingFlags.Instance)
                ?? throw new MissingMemberException(snapshotType.FullName, "Personality");
            _isInkBot = isInkBot;
            _isControlled = isControlled;
            _tryGetSnapshot = tryGetSnapshot;
            _personality = personality;
            Log.Always("INK detected - bot identification, combat layer and personality come from INK's read API");
        }
        catch (Exception ex)
        {
            Log.Always($"INK is loaded but its read API could not be resolved, treating INK as absent: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static Func<string, bool> Bind(Type telemetry, string name)
    {
        var method = telemetry.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null)
            ?? throw new MissingMethodException(TelemetryTypeName, name);
        return (Func<string, bool>)Delegate.CreateDelegate(typeof(Func<string, bool>), method);
    }
}
