namespace Orbit
{
    internal static class Plugin
    {
        internal static bool SainLoaded { get; set; } = true;
        internal static bool CometLoaded { get; set; }
        internal static readonly Handoff TacticalHandoff = new();
    }
    internal class Handoff
    {
        internal bool Standalone => false;
        internal Interop.HandoffCapabilities For(string id) =>
            Plugin.CometLoaded ? Interop.HandoffCapabilities.Recovery : 0;
    }
}
namespace Orbit.Interop
{
    internal enum HandoffCapabilities { Recovery = 1 }
    // The goal push at a hand-back; the errands themselves are covered by LootDispatchHarness.
    internal static class Errands { internal static void Push(Orbit.Entities.Agent agent) { } }
    internal static class InkBridge
    {
        internal static readonly HashSet<string> InkBots = new();
        internal static readonly HashSet<string> Controlled = new();
        internal static bool Loaded => true;
        internal static bool IsInkBot(string profileId) => profileId != null && InkBots.Contains(profileId);
        internal static bool IsControlled(string profileId) => profileId != null && Controlled.Contains(profileId);
    }
}
namespace Orbit.Sain
{
    internal static class GrenadeThreatReader
    {
        internal static void OnHandoff(Orbit.Entities.Agent agent, string layerName) { }
    }
}
