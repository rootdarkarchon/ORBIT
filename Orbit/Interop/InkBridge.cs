using System;
using System.Reflection;
#if !SPT5
using BepInEx.Bootstrap;
#endif
using Orbit.Entities;
using UnityEngine;

namespace Orbit.Interop;

/// <summary>
/// Reads INK's public read API (<c>INK.Api.InkTelemetry</c> in INK.dll) by reflection, without a compile reference, and
/// tells INK the goal of a bot (<c>INK.Api.InkErrands</c>).
/// INK is resolved only once its plugin GUID is in <see cref="Chainloader.PluginInfos"/>. Every failure to resolve the
/// API is logged once and the bridge then answers as if INK were absent. INK disables itself when SAIN is installed,
/// and its API then answers false for every bot. Main thread only, queried after boot (never from a static constructor).
/// </summary>
public static class InkBridge
{
    private const string InkGuid = "com.rootdarkarchon.ink";
    private const string TelemetryTypeName = "INK.Api.InkTelemetry";
    private const string UnassignedPersonality = "Unassigned";
    private const string ErrandsTypeName = "INK.Api.InkErrands";
    private const int ErrandKinds = 4;

    private delegate bool InkPush<TKind>(string profileId, TKind kind, float x, float y, float z, float radius, float weight,
        bool extractionRunning, bool alone);
    private delegate bool ErrandPush(string profileId, byte kind, float x, float y, float z, float radius, float weight,
        bool extractionRunning, bool alone);
    private delegate bool SnapshotRead<TSnapshot>(string profileId, out TSnapshot snapshot);
    private delegate string SnapshotText<TSnapshot>(ref TSnapshot snapshot);

    private static bool _resolved;
    private static Func<string, bool> _isInkBot;
    private static Func<string, bool> _isControlled;
    private static MethodInfo _tryGetSnapshot;
    private static PropertyInfo _personality;
    private static bool _snapshotFaulted;
    private static Func<string, float[], int> _copyAvoidAreas;
    private static int _avoidAreaStride;
    private static ErrandPush _pushErrand;
    private static Func<string, string> _buddyOf;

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

    /// <summary>True when the member is alive and INK steers it (INK's combat layer holds the bot).</summary>
    internal static bool IsInkHeld(Agent agent)
        => agent.Player?.HealthController is { IsAlive: true } && IsControlled(agent.ProfileId);

    /// <summary>The profile id of the mate INK pairs the bot with; null with none, without INK or with one that does not say.</summary>
    internal static string BuddyProfileId(string profileId)
    {
        Resolve();
        return _buddyOf?.Invoke(profileId);
    }

    /// <summary>True when INK takes a bot's goal; false when INK is absent or has no such API.</summary>
    internal static bool TakesErrands
    {
        get { Resolve(); return _pushErrand != null; }
    }

    /// <summary>Hands INK the goal of a bot (<c>InkErrandKind</c> as its byte). False when INK refused it.</summary>
    internal static bool TryPushErrand(string profileId, byte kind, Vector3 point, float radius, float weight,
        bool extractionRunning, bool alone)
    {
        Resolve();
        return _pushErrand != null
            && _pushErrand(profileId, kind, point.x, point.y, point.z, radius, weight, extractionRunning, alone);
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

    /// <summary>
    /// Floats per area written by <see cref="CopyAvoidAreas"/>: x, y, z, radius, storey half height, then whatever a newer
    /// INK appends. 0 when there is nothing to read: INK absent, or an INK without avoided areas.
    /// </summary>
    public static int AvoidAreaStride
    {
        get { Resolve(); return _avoidAreaStride; }
    }

    /// <summary>Writes the areas the bot avoids after it left a fight and returns their count; 0 for an unknown bot.</summary>
    public static int CopyAvoidAreas(string profileId, float[] buffer)
    {
        Resolve();
        return _copyAvoidAreas?.Invoke(profileId, buffer) ?? 0;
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
            BindAvoidAreas(telemetry);
            BindErrands(telemetry.Assembly);
            BindBuddies(tryGetSnapshot, snapshotType);
        }
        catch (Exception ex)
        {
            Log.Always($"INK is loaded but its read API could not be resolved, treating INK as absent: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Bound on its own: an INK without these members keeps the rest of the bridge.
    private static void BindAvoidAreas(Type telemetry)
    {
        try
        {
            var stride = telemetry.GetProperty("AvoidAreaStride", BindingFlags.Public | BindingFlags.Static)
                ?? throw new MissingMemberException(TelemetryTypeName, "AvoidAreaStride");
            var copy = telemetry.GetMethod("CopyAvoidAreas", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(string), typeof(float[]) }, null) ?? throw new MissingMethodException(TelemetryTypeName, "CopyAvoidAreas");
            var floats = (int)stride.GetValue(null);
            if (floats < AvoidAreas.Floats) throw new NotSupportedException($"AvoidAreaStride is {floats}");
            _copyAvoidAreas = (Func<string, float[], int>)Delegate.CreateDelegate(typeof(Func<string, float[], int>), copy);
            _avoidAreaStride = floats;
        }
        catch (Exception ex)
        {
            Log.Always($"INK has no readable avoided areas, patrol goals are not kept out of them: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Bound on its own too: an INK without it keeps the rest of the bridge.
    private static void BindBuddies(MethodInfo tryGetSnapshot, Type snapshotType)
    {
        try
        {
            var getter = snapshotType.GetProperty("BuddyProfileId", BindingFlags.Public | BindingFlags.Instance)?.GetGetMethod()
                ?? throw new MissingMemberException(snapshotType.FullName, "BuddyProfileId");
            var adapt = typeof(InkBridge).GetMethod(nameof(AdaptBuddy), BindingFlags.NonPublic | BindingFlags.Static);
            _buddyOf = (Func<string, string>)adapt.MakeGenericMethod(snapshotType)
                .Invoke(null, new object[] { tryGetSnapshot, getter });
        }
        catch (Exception ex)
        {
            Log.Always($"INK says no buddies, patrol does not keep its pairs together: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Read by delegates, the snapshot on the stack: asked every strategy tick, so nothing is boxed.
    private static Func<string, string> AdaptBuddy<TSnapshot>(MethodInfo read, MethodInfo getter)
    {
        var tryGet = (SnapshotRead<TSnapshot>)read.CreateDelegate(typeof(SnapshotRead<TSnapshot>));
        var buddy = (SnapshotText<TSnapshot>)getter.CreateDelegate(typeof(SnapshotText<TSnapshot>));
        return id => tryGet(id, out var snapshot) ? buddy(ref snapshot) : null;
    }

    // Bound on its own too: an INK without it keeps the rest of the bridge.
    private static void BindErrands(Assembly ink)
    {
        try
        {
            var method = ink.GetType(ErrandsTypeName, true).GetMethod("TryPush", BindingFlags.Public | BindingFlags.Static)
                ?? throw new MissingMethodException(ErrandsTypeName, "TryPush");
            var adapt = typeof(InkBridge).GetMethod(nameof(Adapt), BindingFlags.NonPublic | BindingFlags.Static);
            _pushErrand = (ErrandPush)adapt.MakeGenericMethod(method.GetParameters()[1].ParameterType)
                .Invoke(null, new object[] { method });
        }
        catch (Exception ex)
        {
            Log.Always($"INK takes no goals, it does not learn where patrol was sending a bot: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // The kind is INK's own enum: its values are made once, so that a push allocates nothing.
    private static ErrandPush Adapt<TKind>(MethodInfo method)
    {
        var push = (InkPush<TKind>)method.CreateDelegate(typeof(InkPush<TKind>));
        var kinds = new TKind[ErrandKinds];
        for (var i = 0; i < kinds.Length; i++) kinds[i] = (TKind)Enum.ToObject(typeof(TKind), i);
        return (id, kind, x, y, z, radius, weight, running, alone) => push(id, kinds[kind], x, y, z, radius, weight, running, alone);
    }

    private static Func<string, bool> Bind(Type telemetry, string name)
    {
        var method = telemetry.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null)
            ?? throw new MissingMethodException(TelemetryTypeName, name);
        return (Func<string, bool>)Delegate.CreateDelegate(typeof(Func<string, bool>), method);
    }
}
