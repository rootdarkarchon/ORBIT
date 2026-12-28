using System;
using System.Collections.Generic;
using System.Text;
using Comfort.Common;
using EFT.Ballistics;
using DrakiaXYZ.BigBrain.Brains;
using EFT;
using Orbit.Core;
using Orbit.Entities;
using Orbit.Helpers;
using Orbit.Interop;
using UnityEngine;

namespace Orbit.Brain;

/// <summary>
/// The active patrol layer checks for usable medical supplies. Movement, look and loot are driven by ORBIT's systems.
/// </summary>
internal class IdleAction(BotOwner botOwner) : CustomLogic(botOwner)
{
    public override void Start() { }
    public override void Stop() { }
    private float _nextCheck = Time.time + (uint)botOwner.Id * 37u % 100u * .1f;

    public override void Update(CustomLayer.ActionData data)
    {
        float now = Time.time;
        if (now < _nextCheck) return;
        var agent = Singleton<BotRoster>.Instance?.GetAgent(BotOwner);
        if (!PatrolMedicalCare.Ready(agent))
        {
            _nextCheck = now + 1f;
            return;
        }
        agent.PatrolCare.Check(agent, now);
        _nextCheck = now + (agent.PatrolCare.FollowUp || agent.PatrolCare.Surgery.Requested ? 1f : 10f);
    }
}

/// <summary>
/// BigBrain layer registered against every non-combat brain we care about. Priority 19 sits below SAIN Combat
/// (20) so an enemy contact preempts it, and above PatrolAssault (0) so it owns idle/loot/quest behaviour.
///
/// The first <see cref="IsActive"/> poll either attaches an Agent (and overrides BSG's mover + door-collision) or
/// leaves the layer inert when the bot's role is excluded by the faction-mod takeover / vanilla-scavs /
/// vanilla-goons toggles. Not the constructor: SPT lends the bot another role while the game builds its brain.
/// </summary>
public class OrbitBrainLayer : CustomLayer
{
    private const string LayerName = "OrbitBrainLayer";

    private readonly OrbitManager _orbit;
    private Agent _agent;
    private bool _decided;
    private bool _excluded;
    private readonly bool _canStandBy;
    private Collider _botCollider;
    private readonly System.Action _restoreControl;
    private readonly BaseBrain _brain;

    // Tracks SAIN/INK combat state from OnLayerChanged and from every IsActive poll (INK can release a bot without
    // a layer change). Replaces BotOwner.Memory.LastEnemyTimeSeen which SAIN keeps fresh long past actual combat
    // (sticky enemy memory), trapping ORBIT off.
    private const string SainCombatLayerName = "SAIN : Combat Layer";
    private bool _sainCombatActive;
    private float _sainCombatEndedAt = float.NegativeInfinity;
    private float _nextHandoffWarningAt;

    // Diag throttling — log gate state on transition and every 5s if off.
    private bool _lastIsActive = true;
    private readonly NativeDangerGrace _nativeDangerGrace = new();
    private bool _nativeDangerLayer;
    private float _dangerReportAt;
    private float _lastIsActiveDiagAt;

    // Substrings (case-insensitive) of WildSpawnType names whose bots should NOT be hijacked. Populated at
    // boot by Plugin when the user toggles OFF a faction-mod takeover (UNTAR / RUAF / BlackDiv / ISB).
    private static readonly HashSet<string> _excludedRoleSubstrings = new(StringComparer.OrdinalIgnoreCase);

    // Vanilla-behaviour opt-outs. PlayerScavs share WildSpawnType.assault with bot scavs but are NEVER
    // excluded by VanillaScavs (explicit Profile.WillBeAPlayerScav check inside IsExcludedRole).
    private static bool _vanillaScavs;
    private static bool _vanillaGoons;
    private static bool _vanillaCultists;
    private static bool _vanillaRaiders;
    private static bool _vanillaRogues;
    private static bool _vanillaBloodhounds;
    internal static bool LegacyUntarHunts { get; set; }

    /// <summary>
    /// True while the bot's current BigBrain layer is SAIN's combat layer. Dormancy never puts such a bot to sleep: the combat layer outranks ORBIT's layer
    /// (priority 19) even on an inactive body and drives it with no animator behind it, and while it is current ORBIT's ghost walk stops
    /// (<see cref="OnLayerChanged"/> clears <c>Agent.IsActive</c>), so a ghost taken by a combat layer can never walk to a floor it can wake on
    /// (observed: asleep at 95 s, taken by the combat layer at 122 s, 62 deferred wakes over 620 s).
    /// </summary>
    public static bool InCombatLayer(BotOwner bot)
        => IsCombatLayer(bot?.Brain?.BaseBrain?.CurLayerInfo?.Name(), bot?.ProfileId);

    /// <summary>
    /// SAIN's combat layer by name, or a layer INK currently steers the bot with (INK's layer name is configurable, so
    /// the name alone cannot identify it).
    /// </summary>
    private static bool IsCombatLayer(string layerName, string profileId)
        => layerName == SainCombatLayerName || InkBridge.IsControlled(profileId);

    public static void AddExcludedRoleSubstring(string sub)
    {
        if (!string.IsNullOrEmpty(sub)) _excludedRoleSubstrings.Add(sub);
    }

    public static void SetVanillaScavExclusion(bool excluded) => _vanillaScavs = excluded;
    public static void SetVanillaGoonExclusion(bool excluded) => _vanillaGoons = excluded;
    public static void SetVanillaCultistExclusion(bool excluded) => _vanillaCultists = excluded;
    public static void SetVanillaRaiderExclusion(bool excluded) => _vanillaRaiders = excluded;
    public static void SetVanillaRogueExclusion(bool excluded) => _vanillaRogues = excluded;
    public static void SetVanillaBloodhoundExclusion(bool excluded) => _vanillaBloodhounds = excluded;

    /// <summary>The spawn id of a MoreBotsAPI hunt squad member, null for everything else.</summary>
    private static string HuntSpawnId(BotOwner botOwner)
    {
        try
        {
            var id = botOwner?.SpawnProfileData?.SpawnParams?.Id_spawn;
            return id != null && id.IndexOf("hunt", StringComparison.OrdinalIgnoreCase) >= 0 ? id : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsPlayerScav(Profile profile) => profile != null &&
        (profile.WillBeAPlayerScav() || !string.IsNullOrEmpty(profile.Info?.MainProfileNickname) ||
         profile.Info?.Nickname?.Contains(" (") == true);

    private static bool IsExcludedRole(BotOwner botOwner)
    {
        var role = botOwner?.Profile?.Info?.Settings?.Role;
        if (!role.HasValue) return false;

        // A player scav may borrow Killa's brain. Never claim its native owner or other roles.
        if (botOwner.Brain?.BaseBrain?.ShortName() == nameof(Orbit.Interop.BsgBrain.Killa) &&
            (role.Value != EFT.WildSpawnType.assault || !IsPlayerScav(botOwner.Profile))) return true;

        // White Tusks always keep ISB's behaviour, independently of the takeover toggle.
        if (IsbRolePolicy.IsWhiteTusk((int)role.Value))
        {
            Log.Info($"FACTION ISB: {botOwner.Profile.Nickname} role={role.Value} ({(int)role.Value}) keeps native White Tusk behaviour");
            return true;
        }

        // ORBIT registers on these vanilla brains only to drive custom factions that borrow them; never take over
        // the real vanilla bots, so exclude their WildSpawnTypes unconditionally. Custom faction types differ and
        // fall through to the toggle logic below.
        switch (role.Value)
        {
            case EFT.WildSpawnType.bossKilla:
            case EFT.WildSpawnType.bossGluhar:
            case EFT.WildSpawnType.followerGluharScout:
                return true;
        }

        // Faction hunts use their owner's toggle, including UNTAR's legacy generic "hunt" marker.
        // Unknown owners keep their native behaviour instead of bypassing every exclusion.
        if (role.Value == EFT.WildSpawnType.pmcBot && HuntSpawnId(botOwner) is { } huntId)
        {
            var excluded = HuntFactionPolicy.IsExcluded(huntId, LegacyUntarHunts, _excludedRoleSubstrings);
            var owner = HuntFactionPolicy.Owner(huntId, LegacyUntarHunts) ?? "unknown";
            Log.Info($"FACTION HUNT: {botOwner.Profile.Nickname} role={role.Value} spawn={huntId} owner={owner} control={(excluded ? "native" : "ORBIT")}");
            return excluded;
        }

        if (_excludedRoleSubstrings.Count > 0)
        {
            var roleName = role.Value.ToString();
            foreach (var sub in _excludedRoleSubstrings)
            {
                if (roleName.IndexOf(sub, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
        }

        if (_vanillaScavs && role.Value.IsScav())
        {
            var isPlayerScav = IsPlayerScav(botOwner?.Profile);
            if (!isPlayerScav) return true;
        }

        if (_vanillaGoons && role.Value.IsGoon())
        {
            return true;
        }

        if (_vanillaCultists && role.Value.IsCultist())
        {
            return true;
        }

        if (_vanillaRaiders && role.Value == WildSpawnType.pmcBot)
        {
            return true;
        }

        if (_vanillaRogues && role.Value == WildSpawnType.exUsec)
        {
            return true;
        }

        if (_vanillaBloodhounds && role.Value.IsBloodhound())
        {
            return true;
        }

        return false;
    }

    public OrbitBrainLayer(BotOwner botOwner, int priority) : base(botOwner, priority)
    {
        _orbit = Singleton<OrbitManager>.Instance;
        _brain = botOwner.Brain.BaseBrain;
        _restoreControl = RestoreControl;
        // The game's own stand-by layer outranks ORBIT's: a far bot it put to rest before the first poll would
        // never be polled. Held off here, given back when the poll finds an excluded role.
        _canStandBy = botOwner.StandBy.CanDoStandBy;
        botOwner.StandBy.CanDoStandBy = false;

        _orbit.BotExclusions.RegisterLayer(botOwner, _restoreControl);
        _brain.OnLayerChangedTo += OnLayerChanged;
        botOwner.GetPlayer.OnPlayerDead += OnDead;
    }

    /// <summary>Takes the bot or leaves it to the game, once, on the role it keeps.</summary>
    private void Decide()
    {
        _decided = true;
        _excluded = IsExcludedRole(BotOwner);
        var excluded = _excluded || Orbit.Api.OrbitBotControl.IsBotExcluded(BotOwner);
        try
        {
            Log.Info($"BRAIN REGISTRATION: {BotOwner.Profile?.Nickname} [{BotOwner.ProfileId}] role={BotOwner.Profile?.Info?.Settings?.Role}"
                + $" brain={BotOwner.Brain?.BaseBrain?.ShortName() ?? "none"} brainType={BotOwner.Brain?.BaseBrain?.GetType().FullName ?? "none"}"
                + $" excluded={excluded} vanillaScavs={_vanillaScavs} playerScav={BotOwner.Profile?.WillBeAPlayerScav()}");
        }
        catch { } // Diagnostics must never interrupt brain registration.
        if (_excluded)
        {
            BotOwner.StandBy.CanDoStandBy = _canStandBy;
            if (_orbit.BotExclusions.IsCurrentLayer(BotOwner, _restoreControl))
                _orbit.BotExclusions.UnregisterLayer(BotOwner);
            _brain.OnLayerChangedTo -= OnLayerChanged;
            BotOwner.GetPlayer.OnPlayerDead -= OnDead;
            return;
        }

        if (!excluded) AttachAgent();
    }

    /// <summary>Attaches again after an API exclusion ends; a layer not yet polled decides on its first poll.</summary>
    private void RestoreControl()
    {
        if (_decided) AttachAgent();
    }

    private void AttachAgent()
    {
        // A replacement brain may have no ORBIT layer at all. Never revive a stale layer.
        if (!ReferenceEquals(_brain, BotOwner.Brain.BaseBrain))
        {
            _orbit.BotExclusions.UnregisterLayer(BotOwner);
            return;
        }
        // BSG would otherwise deactivate the bot when far from the player.
        BotOwner.StandBy.CanDoStandBy = false;
        BotOwner.StandBy.Activate();

        _agent = _orbit.AddAgent(BotOwner);
        if (_agent == null) throw new InvalidOperationException("ORBIT agent attachment was refused");
        _agent.ManagedBrain = _brain;
        // Read the strategy directly: no selected layer yet is normal on the first poll.
        // It also avoids the native agent's cached display name during a runtime re-enable.
        var layerName = _brain.CurLayerInfo?.Name();
        _sainCombatActive = IsCombatLayer(layerName, BotOwner.ProfileId);
        _nativeDangerLayer = layerName?.IndexOf("AvoidDanger", StringComparison.OrdinalIgnoreCase) >= 0;
        if (_nativeDangerLayer) _nativeDangerGrace.Observe(Time.time);
        // Exclude + enable can both be requested before BigBrain switches away from ORBIT.
        // Do not wait for a layer-change event that may never arrive in that case.
        _agent.IsActive = layerName == LayerName;

        // Bot<->door collision is managed per door state by DoorSystem: the bot physically stops at a CLOSED
        // leaf (so it can't phase through a carved-open locked door) and passes freely through an open / opening
        // one so the swing never shoves it.
        _botCollider = _agent.Bot.GetPlayer.CharacterController.GetCollider();
        _orbit.DoorSystem.RegisterBot(_botCollider, _agent.Bot.GetPlayer.POM.Collider);
        Log.Debug($"BRAIN ATTACHMENT: bot={BotOwner.ProfileId} layer={layerName ?? "none"} nativeAgentReady={BotOwner.Brain.Agent != null} control={_agent.IsActive}");
    }

    private void OnDead(Player player, IPlayer lastAggressor, DamageInfo damageInfo, EBodyPart part)
    {
        player.OnPlayerDead -= OnDead;
        _brain.OnLayerChangedTo -= OnLayerChanged;
        if (!_orbit.BotExclusions.IsCurrentLayer(BotOwner, _restoreControl)) return;
        _orbit.BotExclusions.Forget(BotOwner);
        if (!_orbit.HasAgent(_agent)) return;
        _agent.IsActive = false;
        if (_botCollider != null) _orbit.DoorSystem.UnregisterBot(_botCollider);
        var squad = _agent.Squad;
        _orbit.RemoveAgent(_agent);
        // Re-evaluate the cumulative extract threshold without the dead member's contribution, in case
        // survivors already sum above it.
        if (squad != null && squad.Members.Count > 0)
        {
            Orbit.Tasks.Actions.LootContainerAction.ReevaluateExtractForSquad(squad);
        }
    }

    private void OnLayerChanged(AICoreLayer<BotLogicDecision> layer)
    {
        if (!_orbit.BotExclusions.IsCurrentLayer(BotOwner, _restoreControl)
            || !ReferenceEquals(_brain, BotOwner.Brain.BaseBrain))
        {
            _brain.OnLayerChangedTo -= OnLayerChanged;
            return;
        }
        var layerName = layer.Name();
        bool dangerLayer = layerName.IndexOf("AvoidDanger", StringComparison.OrdinalIgnoreCase) >= 0;
        if (dangerLayer || _nativeDangerLayer)
            _nativeDangerGrace.Observe(Time.time);
        _nativeDangerLayer = dangerLayer;
        var sainCombatNow = IsCombatLayer(layerName, BotOwner.ProfileId);
        if (_sainCombatActive && !sainCombatNow)
            _sainCombatEndedAt = Time.time;
        _sainCombatActive = sainCombatNow;

        // Keep observing combat while excluded, but never drive the detached agent or mover.
        if (Orbit.Api.OrbitBotControl.IsBotExcluded(BotOwner) || _agent == null)
        {
            if (_agent != null) _agent.IsActive = false;
            return;
        }
        // BigBrain has already selected the new layer. Release our movement hooks before any
        // physical operation can throw, otherwise both controllers can keep driving this bot.
        var wasActive = _agent.IsActive;
        _agent.IsActive = false;

        try
        {
            var mover = _agent.Bot.Mover;
            if (layerName == LayerName)
            {
                _agent.Stuck.Recovery.CancelHandoff();
                Log.Debug($"{_agent} stopping builtin bot mover");
                mover.Stop();
                _agent.IsActive = true;
                // Handed back: INK reads the goal that counts from now on at once.
                Orbit.Interop.Errands.Push(_agent);
            }
            else
            {
                if (_agent.IsDormant)
                    Log.Info($"{_agent} dormant body handed to BSG layer {layerName} (priority {layer.Priority})");
                if (wasActive)
                {
                    _agent.PatrolCare.Release();
                    // Release our path/loot pause now, before the new layer starts its action.
                    // Deferred loot cleanup must not unpause a mover subsequently owned by SAIN.
                    mover.Pause = false;
                    mover.Stop();
                    if (_agent.Stuck.Recovery.TryPrepareHandoff(_agent.Position, mover))
                        Log.Debug($"{_agent} movement handoff: local navigation seeded without teleport");
                    else
                    {
                        Log.Debug($"{_agent} movement handoff: no supported local navigation point, stale anchors invalidated; local recovery pending");
                    }
                }
            }
        }
        catch (Exception e)
        {
            // Do not abort the remaining layer-change subscribers or the new layer's Start.
            if (Time.time >= _nextHandoffWarningAt)
            {
                _nextHandoffWarningAt = Time.time + 5f;
                Log.Warning($"{_agent} layer handoff to {layerName} failed, ORBIT movement released: {e}");
            }
        }

        if (wasActive)
            Sain.GrenadeThreatReader.OnHandoff(_agent, layerName);

        Log.Debug($"{_agent} layer changed to: {layerName} priority: {layer.Priority}");
    }

    public override string GetName() => LayerName;

    public override Action GetNextAction() => new(typeof(IdleAction), "Idle");

    public override bool IsActive()
    {
        if (!_decided) Decide();
        if (_excluded || _agent == null || Orbit.Api.OrbitBotControl.IsBotExcluded(BotOwner)
            || !_orbit.BotExclusions.IsCurrentLayer(BotOwner, _restoreControl)
            || !ReferenceEquals(_brain, BotOwner.Brain.BaseBrain)) return false;
        ReadCombatLive();
        // A sleeper never hands its inactive body to BSG. Healing and combat cannot happen on it, and
        // when the meds gate below let PatrolAssault take a dormant bot, BSG started a first aid on a
        // body whose animator was off: Medecine.Using stayed stuck and the bot could not walk a single
        // step after it woke, only teleport (Customs raid: FantaSipper, 30 rescues in 4 minutes). The
        // ghost patch-up handles bleeds while asleep; real healing resumes on wake.
        if (_agent.IsDormant)
        {
            if (!_lastIsActive)
            {
                Log.Debug($"{_agent} IsActive transition: False → True (dormant)");
                _lastIsActive = true;
            }
            return true;
        }
        var handoff = Plugin.TacticalHandoff.For(BotOwner.ProfileId);
        if (!Plugin.TacticalHandoff.Standalone)
        {
            bool btrDanger = false;
            try { btrDanger = BotOwner.BewareBTR?.ShallRunAway() == true; } catch { }
            // AvoidDanger has higher priority. When we are polled it has already declined
            // this tick. Its cached name can persist until we take over again.
            if (btrDanger) _nativeDangerGrace.Observe(Time.time);
            if (_nativeDangerGrace.Blocks(Time.time))
            {
                if (Time.time >= _dangerReportAt)
                {
                    _dangerReportAt = Time.time + 5f;
                    Log.Debug($"{_agent} native danger hold: btr={btrDanger} layer={_nativeDangerLayer} quietWindow=3s; ORBIT movement remains released");
                }
                return false;
            }
        }
        // INK bots have no post-combat window: INK's layer is current only while INK holds control and releases it
        // explicitly, so ORBIT is selectable the moment INK lets go. SAIN keeps its sticky enemy memory, hence its grace.
        var timeSinceSainCombatEnded = _sainCombatActive ? 0f
            : InkBridge.IsInkBot(BotOwner.ProfileId) ? float.PositiveInfinity : Time.time - _sainCombatEndedAt;
        var medicineUsing = BotOwner.Medecine?.Using == true;
        var medicalHands = BotOwner.GetPlayer?.HandsController is IMedsController;
        _agent.PatrolCare.ObserveHands(medicineUsing, medicalHands);
        var underFire = BotOwner.Memory.IsUnderFire;
        var active = OrbitControlPolicy.CanTakeControl(false, _sainCombatActive, underFire,
            timeSinceSainCombatEnded, medicineUsing, medicalHands, (handoff & Orbit.Interop.HandoffCapabilities.Recovery) != 0, _agent.PatrolCare.OwnsTreatment);

        if (active != _lastIsActive || !active && Time.time - _lastIsActiveDiagAt > 5f)
        {
            // Read need flags only for the throttled diagnostic, never as control gates.
            Log.Debug($"{_agent} IsActive={active}: sainCombatActive={_sainCombatActive}, timeSinceSainEnd={timeSinceSainCombatEnded:F1}s, IsUnderFire={underFire}, medicalUsing={medicineUsing}, medicalHands={medicalHands}, surgeryNeeded={BotOwner.Medecine?.SurgicalKit?.HaveWork}, firstAidNeeded={BotOwner.Medecine?.FirstAid?.Have2Do}");
            _lastIsActiveDiagAt = Time.time;
        }
        if (active != _lastIsActive)
        {
            Log.Debug($"{_agent} IsActive transition: {_lastIsActive} → {active}");
            _lastIsActive = active;
        }
        return active;
    }

    /// <summary>
    /// Re-reads combat from the live state instead of trusting the value latched at the last layer change: INK releases
    /// control without a layer change, so a bot it let go while the brain sat on a vanilla layer would otherwise stay
    /// "in combat" for ORBIT until some unrelated layer change.
    /// </summary>
    private void ReadCombatLive()
    {
        var layerName = _brain.CurLayerInfo?.Name();
        var combatNow = IsCombatLayer(layerName, BotOwner.ProfileId);
        if (combatNow == _sainCombatActive) return;
        if (!combatNow) _sainCombatEndedAt = Time.time;
        _sainCombatActive = combatNow;
        Log.Debug($"{_agent} combat re-read live: sainCombatActive={combatNow} layer={layerName} inkControlled={InkBridge.IsControlled(BotOwner.ProfileId)}");
    }

    public override bool IsCurrentActionEnding() => false;

    public override void BuildDebugText(StringBuilder sb)
    {
        if (_excluded || _agent == null || Orbit.Api.OrbitBotControl.IsBotExcluded(BotOwner))
        { sb.AppendLine("ORBIT control excluded"); return; }
        var pose = BotOwner.GetPlayer.MovementContext.PoseLevel;
        var actualSpeed = _agent.Player.MovementContext.CharacterMovementSpeed;

        var distMove = 0f;
        if (_agent.Movement.HasPath)
        {
            distMove = (_agent.Movement.Target - _agent.Position).sqrMagnitude;
        }

        var distObj = 0f;
        if (_agent.Objective.Location != null)
        {
            distObj = (_agent.Objective.Location.Position - _agent.Position).sqrMagnitude;
        }

        sb.AppendLine($"{_agent} Task: {_agent.TaskAssignment.Task}");
        sb.AppendLine($"{_agent.Movement} dist {distMove}");
        sb.AppendLine(_agent.Stuck.Soft.ToString());
        sb.AppendLine(_agent.Stuck.Hard.ToString());
        sb.AppendLine($"{_agent.Objective} dist {distObj}/{_agent.Objective.Location?.RadiusSqr}");
        sb.AppendLine($"{_agent.Guard}");
        sb.AppendLine("*** Generic ***");
        sb.AppendLine($"HasEnemy: {BotOwner.Memory.HaveEnemy} UnderFire: {BotOwner.Memory.IsUnderFire}");
        sb.AppendLine($"Pose: {pose} ActualSpeed: {actualSpeed} Stamina: {BotOwner.GetPlayer.Physical.Stamina.NormalValue}");
        sb.AppendLine("*** Squad ***");
        sb.AppendLine($"{_agent.Squad}, size: {_agent.Squad.Size}");
        sb.AppendLine($"{_agent.Squad.Objective}");
        sb.AppendLine("*** Actions ***");
        GenerateUtilityReport(sb);
    }

    private void GenerateUtilityReport(StringBuilder sb)
    {
        var actions = _orbit.ActionManager.Tasks;
        for (var i = 0; i < actions.Length; i++)
        {
            var action = actions[i];
            var score = _agent.TaskScores[i];
            var prefix = action == _agent.TaskAssignment.Task ? "*" : "";
            sb.AppendLine($"{prefix}{action.GetType().Name}: {score:0.00}");
        }
    }
}
