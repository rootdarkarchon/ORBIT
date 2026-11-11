using BepInEx.Bootstrap;

namespace Orbit.Interop;

/// <summary>
/// Detects which combat AI mod runs next to ORBIT, by BepInEx plugin GUID. SAIN is a soft dependency: without it
/// the SAIN-only bridges stay off and ORBIT's personality, grace and Ghost Mode guards adapt. INK (SPT-INK) is a
/// replacement for SAIN, so it only counts while SAIN is absent. Queried after boot (all plugins are loaded by
/// the time <see cref="Plugin"/> finishes its delayed load), never from a static constructor.
/// </summary>
public static class CombatAiMods
{
    private const string SainGuid = "me.sol.sain";
    private const string InkGuid = "com.rootdarkarchon.ink";

    private static bool _checked;
    private static bool _sain;
    private static bool _ink;

    /// <summary>True when the SAIN plugin is loaded.</summary>
    public static bool SainLoaded
    {
        get { Ensure(); return _sain; }
    }

    /// <summary>
    /// True when INK is loaded and SAIN is not, so whichever combat layer ends belongs to INK. INK registers its
    /// layer under SAIN's name by default, so the layer name cannot tell the two apart.
    /// </summary>
    public static bool InkReplacesSain
    {
        get { Ensure(); return _ink && !_sain; }
    }

    private static void Ensure()
    {
        if (_checked) return;
        _checked = true;
        _sain = Chainloader.PluginInfos.ContainsKey(SainGuid);
        _ink = Chainloader.PluginInfos.ContainsKey(InkGuid);
        if (!_sain)
            Log.Always($"SAIN not loaded — running without SAIN personalities, sniper alert hold and SAIN bridges{(_ink ? " (INK combat AI detected)" : "")}");
    }
}
