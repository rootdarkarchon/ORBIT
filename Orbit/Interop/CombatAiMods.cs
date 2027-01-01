using EFT;
using Orbit.Sain;

namespace Orbit.Interop;

/// <summary>What ORBIT asks of whichever combat AI mod is installed, SAIN or INK.</summary>
internal static class CombatAiMods
{
    /// <summary>
    /// The bot's personality name: SAIN's where SAIN is installed, else INK's (the same names). Null while it is not
    /// known yet, or with neither.
    /// </summary>
    internal static string PersonalityName(BotOwner bot)
#if SPT5
        // SAIN-OPTIONAL. INK disables itself next to SAIN, so the two never both answer.
        => Plugin.SainLoaded ? SainPersonality.GetBrainName(bot) : InkBridge.GetPersonalityName(bot?.ProfileId);
#else
        => SainPersonality.GetBrainName(bot);
#endif
}
