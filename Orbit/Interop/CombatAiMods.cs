using BepInEx.Bootstrap;

namespace Orbit.Interop;

/// <summary>
/// Detects whether SAIN runs next to ORBIT, by BepInEx plugin GUID. SAIN is a soft dependency: without it the
/// SAIN-only bridges stay off and ORBIT's personality and Ghost Mode guards adapt (INK, a replacement for SAIN, is read
/// through <see cref="InkBridge"/>). Queried after boot (all plugins are loaded by the time <see cref="Plugin"/>
/// finishes its delayed load), never from a static constructor.
/// </summary>
public static class CombatAiMods
{
    private const string SainGuid = "me.sol.sain";

    private static bool _checked;
    private static bool _sain;

    /// <summary>True when the SAIN plugin is loaded.</summary>
    public static bool SainLoaded
    {
        get { Ensure(); return _sain; }
    }

    /// <summary>
    /// The bot's combat-AI personality name (SAIN's brain name, or INK's personality, which uses the same names), or null
    /// while it is not known yet. SAIN wins when it is loaded (INK disables itself then).
    /// </summary>
    public static string PersonalityName(EFT.BotOwner bot)
        => SainLoaded ? Sain.SainPersonality.GetBrainName(bot) : InkBridge.GetPersonalityName(bot?.ProfileId);

    private static void Ensure()
    {
        if (_checked) return;
        _checked = true;
        _sain = Chainloader.PluginInfos.ContainsKey(SainGuid);
        if (!_sain)
            Log.Always("SAIN not loaded — running without SAIN personalities, sniper alert hold and SAIN bridges");
    }
}
