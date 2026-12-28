using Comfort.Common;
using EFT;
using Orbit.Api;
using Orbit.Brain;
using Orbit.Core;
using UnityEngine;

static class BrainInitializationTests
{
    internal static void Run(Action<bool, string> check)
    {
        Time.time = 100;
        var manager = Singleton<OrbitManager>.Instance = new();
        void Tick() { Time.time += .3f; manager.BotExclusions.Tick(); }

        // Same order as EFT AICoreAgent's constructor: BigBrain runs before Brain.Agent is assigned.
        var bot = new BotOwner();
        bool threw = false;
        try { bot.Brain.ActiveLayerName(); } catch (NullReferenceException) { threw = true; }
        check(threw, "native name accessor reproduces Harmony's missing Agent failure");
        var layer = new OrbitBrainLayer(bot, 19);
        check(manager.Roster.GetAgent(bot) == null && !bot.StandBy.CanDoStandBy,
            "construction takes no bot, only keeps the game's stand-by away until the first poll");
        check(layer.IsActive(), "layer can participate in initial brain selection");
        var agent = manager.Roster.GetAgent(bot);
        check(agent != null && !agent.IsActive, "spawn attaches without prematurely claiming movement");
        check(bot.Brain.Agent == null && bot.Brain.BaseBrain.CurLayerInfo == null,
            "constructor does not invent or activate native brain state");
        check(bot.Brain.BaseBrain.Subscribers == 1, "spawn keeps its layer-change subscription");
        check(manager.DoorSystem.Registered.Contains(bot.GetPlayer.CharacterController.GetCollider()),
            "door registration completes before native agent assignment");
        bot.Brain.Agent = new();
        bot.Brain.BaseBrain.Select("OrbitBrainLayer");
        check(agent.IsActive && bot.Mover.Stops == 1, "first ORBIT selection claims movement normally");
        bot.Brain.BaseBrain.Select("SAIN : Combat Layer");
        check(!agent.IsActive && !layer.IsActive(), "combat immediately retains control after spawn");

        // Runtime enable reads the actual selected strategy, not AICoreAgent's cached display name.
        bot.Brain.Agent.UsingLayer = "OrbitBrainLayer";
        OrbitBotControl.ExcludeBot(bot); Tick();
        OrbitBotControl.EnableBot(bot); Tick();
        check(!manager.Roster.GetAgent(bot).IsActive && !layer.IsActive(),
            "enable cannot steal combat control using a stale native display name");
        bot.Brain.BaseBrain.Select("OrbitBrainLayer");
        bot.Brain.Agent.UsingLayer = "Patrol";
        OrbitBotControl.ExcludeBot(bot); Tick();
        OrbitBotControl.EnableBot(bot); Tick();
        check(manager.Roster.GetAgent(bot).IsActive,
            "enable restores an already selected ORBIT layer without waiting for another event");

        // svastonoleg on Streets. BigBrain can keep the previous layer name while polling lower layers.
        var waiting = new BotOwner();
        waiting.Brain.Agent = new();
        var patrol = Spawn.Layer(waiting);
        waiting.Brain.BaseBrain.Select("AvoidDanger");
        waiting.BewareBTR.Danger = true;
        Time.time += 6f;
        check(!patrol.IsActive(), "live BTR still has priority");
        waiting.BewareBTR.Danger = false;
        Time.time += 2.8f;
        check(!patrol.IsActive(), "retain the short gap after the last live BTR report");
        Time.time += .3f;
        check(patrol.IsActive(), "cached AvoidDanger cannot renew its own grace period");
        waiting.Brain.BaseBrain.Select("OrbitBrainLayer");
        check(manager.Roster.GetAgent(waiting).IsActive, "patrol recovers before the next sleep cycle");

        var early = new BotOwner();
        OrbitBotControl.ExcludeBot(early, "PBT");
        var excludedLayer = Spawn.Layer(early);
        check(manager.Roster.GetAgent(early) == null && !excludedLayer.IsActive(),
            "PBT exclusion before construction keeps the layer inert");
        early.Brain.BaseBrain.Select("PbtCheater");
        early.Brain.Agent = new() { UsingLayer = "PbtCheater" };
        Tick();
        check(manager.Roster.GetAgent(early) == null, "cheater selection never reattaches an excluded bot");
        OrbitBotControl.EnableBot(early); Tick();
        check(manager.Roster.GetAgent(early) != null && !manager.Roster.GetAgent(early).IsActive,
            "enable does not override PBT's selected layer");
        early.Brain.BaseBrain.Select("OrbitBrainLayer");
        check(manager.Roster.GetAgent(early).IsActive, "enabled bot responds to a later normal handoff");

        var awake = new BotOwner();
        OrbitBotControl.SetBotSleepAllowed(awake, false, "Deep");
        var awakeLayer = Spawn.Layer(awake);
        check(manager.Roster.GetAgent(awake) != null && OrbitBotControl.IsBotSleepBlocked(awake),
            "sleep-only policy before construction preserves ORBIT admission");
        awake.Brain.Agent = new();
        awake.Brain.BaseBrain.Select("OrbitBrainLayer"); Tick();
        check(manager.Roster.GetAgent(awake).IsActive && awakeLayer.IsActive(),
            "sleep-only bot receives normal ORBIT control after initialization");

        var danger = new BotOwner();
        danger.Brain.BaseBrain.Select("AvoidDanger");
        danger.Brain.Agent = new() { UsingLayer = "Patrol" };
        var dangerLayer = Spawn.Layer(danger);
        check(!dangerLayer.IsActive() && !manager.Roster.GetAgent(danger).IsActive,
            "attachment preserves active native emergency despite stale display name");
        danger.Brain.BaseBrain.Select("Patrol");
        check(!dangerLayer.IsActive(), "danger grace survives initial attachment");
        Time.time += 4;
        check(dangerLayer.IsActive(), "normal eligibility resumes after danger grace");

        // INK lets go of a bot while BigBrain sits on a vanilla layer: no layer change follows the release.
        var ink = new BotOwner { ProfileId = "ink-bot" };
        ink.Brain.Agent = new();
        var inkLayer = Spawn.Layer(ink);
        Orbit.Interop.InkBridge.InkBots.Add(ink.ProfileId);
        Orbit.Interop.InkBridge.Controlled.Add(ink.ProfileId);
        ink.Brain.BaseBrain.Select("PatrolAssault");
        check(!inkLayer.IsActive(), "INK control holds ORBIT off on a vanilla layer");
        Orbit.Interop.InkBridge.Controlled.Remove(ink.ProfileId);
        check(inkLayer.IsActive(), "INK release without a layer change hands the bot back to ORBIT");
        Orbit.Interop.InkBridge.Controlled.Add(ink.ProfileId);
        check(!inkLayer.IsActive(), "INK retaking the bot without a layer change holds ORBIT off again");
        Orbit.Interop.InkBridge.Controlled.Clear();
        Orbit.Interop.InkBridge.InkBots.Clear();

        // SPT lends a player scav the role of a brain while the game builds it, and takes it back before any poll.
        var borrowed = new BotOwner { ExcludedRole = true };
        var borrowedLayer = new OrbitBrainLayer(borrowed, 19);
        borrowed.ExcludedRole = false;
        check(borrowedLayer.IsActive() && manager.Roster.GetAgent(borrowed) != null,
            "a borrowed boss role does not exclude: the role read at the first poll counts");
        borrowed.ExcludedRole = true;
        check(borrowedLayer.IsActive(), "the decision is taken once");

        var boss = new BotOwner { ExcludedRole = true };
        var bossLayer = new OrbitBrainLayer(boss, 19);
        check(!bossLayer.IsActive() && manager.Roster.GetAgent(boss) == null && boss.StandBy.CanDoStandBy
            && boss.StandBy.Activations == 0 && boss.Brain.BaseBrain.Subscribers == 0,
            "an excluded role keeps the game's stand-by and leaves nothing hooked");

        var unpolled = new BotOwner();
        _ = new OrbitBrainLayer(unpolled, 19);
        unpolled.Brain.BaseBrain.Select("SAIN : Combat Layer");
        check(manager.Roster.GetAgent(unpolled) == null, "a layer never polled takes no bot");

        // A replaced brain is also constructed before its new native Agent is assigned.
        var oldBrain = bot.Brain.BaseBrain;
        bot.Brain.BaseBrain = new();
        bot.Brain.Agent = null;
        var replacement = Spawn.Layer(bot);
        check(!manager.Roster.GetAgent(bot).IsActive && !layer.IsActive(),
            "replacement during initialization does not retain stale ORBIT ownership");
        oldBrain.Select("OrbitBrainLayer");
        check(!manager.Roster.GetAgent(bot).IsActive, "obsolete brain cannot claim movement");
        bot.Brain.Agent = new();
        bot.Brain.BaseBrain.Select("OrbitBrainLayer");
        check(manager.Roster.GetAgent(bot).IsActive && replacement.IsActive(),
            "replacement layer regains control only after selection");
        bot.IsDead = true; bot.GetPlayer.Die();
        check(manager.Roster.GetAgent(bot) == null && bot.Brain.BaseBrain.Subscribers == 0,
            "successful initialization still cleans up on death");
        manager.BotExclusions.Dispose();
    }
}
