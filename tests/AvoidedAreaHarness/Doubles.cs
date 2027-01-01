using Orbit.Entities;
using Orbit.Navigation;
using UnityEngine;
using Orbit.Helpers;

namespace UnityEngine
{
    public struct Vector3(float x, float y, float z)
    {
        public float x = x, y = y, z = z;
        public float sqrMagnitude => x * x + y * y + z * z;
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator *(Vector3 a, float b) => new(a.x * b, a.y * b, a.z * b);
        public Vector3 normalized => sqrMagnitude > 0 ? this * (1 / MathF.Sqrt(sqrMagnitude)) : default;
    }
    public record struct Vector2(float x, float y)
    {
        public static Vector2 zero => default;
        public void Normalize() { var m = MathF.Sqrt(x * x + y * y); if (m > 0) { x /= m; y /= m; } }
        public static float Angle(Vector2 a, Vector2 b) => MathF.Abs(MathF.Atan2(a.x * b.y - a.y * b.x, a.x * b.x + a.y * b.y));
        public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.x + b.x, a.y + b.y);
        public static Vector2 operator *(Vector2 a, float b) => new(a.x * b, a.y * b);
    }
    public record struct Vector2Int(int x, int y)
    {
        public static Vector2Int operator +(Vector2Int a, Vector2Int b) => new(a.x + b.x, a.y + b.y);
        public static Vector2Int operator -(Vector2Int a, Vector2Int b) => new(a.x - b.x, a.y - b.y);
        public static implicit operator Vector2(Vector2Int v) => new(v.x, v.y);
    }
    public static class Random { public static Vector2 insideUnitCircle => default; }
    public static class Mathf
    {
        public const float PI = MathF.PI;
        public static float Cos(float v) => MathF.Cos(v);
        public static float Sin(float v) => MathF.Sin(v);
        public static float Abs(float v) => MathF.Abs(v);
        public static float Sqrt(float v) => MathF.Sqrt(v);
        public static float Min(float a, float b) => MathF.Min(a, b);
        public static float Max(float a, float b) => MathF.Max(a, b);
        public static float Clamp01(float v) => Math.Clamp(v, 0f, 1f);
        public static int Abs(int v) => Math.Abs(v);
        public static int Max(int a, int b) => Math.Max(a, b);
    }
    public static class Time { public static float time; public static int frameCount; }
}
namespace UnityEngine.AI
{
    public enum NavMeshPathStatus { PathComplete, PathPartial }
    public class NavMeshPath { public UnityEngine.Vector3[] corners; public NavMeshPathStatus status; }
    public struct NavMeshHit { public UnityEngine.Vector3 position; }
    // An open floor: every sample is on it and every walk is straight.
    public static class NavMesh
    {
        public const int AllAreas = -1;
        public static bool CalculatePath(UnityEngine.Vector3 from, UnityEngine.Vector3 to, int area, NavMeshPath path)
        {
            path.status = NavMeshPathStatus.PathComplete;
            path.corners = [from, to];
            return true;
        }
        public static readonly List<UnityEngine.Vector3> PathTargets = new();
        public static bool SamplePosition(UnityEngine.Vector3 v, out NavMeshHit hit, float distance, int area)
        { hit = new() { position = v }; return true; }
    }
}
namespace EFT.Interactive
{
    public enum EDoorState { Locked, Open }
    public class Door { public EDoorState DoorState; }
}
namespace EFT
{
    public class Health { public bool IsAlive; }
    public class Player { public Health HealthController; }
}
namespace BepInEx.Bootstrap
{
    public class PluginInfo { public object Instance; }
    public static class Chainloader { public static Dictionary<string, PluginInfo> PluginInfos = new(); }
}
#if SPT5
namespace Orbit
{
    internal static class Chainloader
    {
        internal static Dictionary<string, BepInEx.Bootstrap.PluginInfo> PluginInfos => BepInEx.Bootstrap.Chainloader.PluginInfos;
    }
}
#endif
namespace INK.Api
{
    public struct BotSnapshot { public string Personality { get; set; } public string BuddyProfileId { get; set; } }
    public struct OldBotSnapshot { public string Personality { get; set; } }
    // INK's read API as ORBIT sees it by reflection.
    public static class InkTelemetry
    {
        public static int Stride = 6;
        public static readonly Dictionary<string, float[]> Areas = new();
        public static readonly Dictionary<string, string> Personalities = new();
        public static readonly Dictionary<string, string> Buddies = new();
        public static bool IsInkBot(string id) => Personalities.ContainsKey(id);
        public static bool IsControlled(string id) => false;
        public static bool TryGetSnapshot(string id, out BotSnapshot snapshot)
        {
            snapshot = new BotSnapshot { Personality = Personalities.GetValueOrDefault(id), BuddyProfileId = Buddies.GetValueOrDefault(id) };
            return snapshot.Personality != null;
        }
        public static int AvoidAreaStride => Stride;
        public static int CopyAvoidAreas(string id, float[] buffer)
        {
            if (!Areas.TryGetValue(id, out var areas)) return 0;
            areas.CopyTo(buffer, 0);
            return areas.Length / Stride;
        }
    }
    public enum InkErrandKind : byte { None = 0, Travel = 1, Guard = 2, Extract = 3, Unknown = 255 }
    // INK's write API for errands as ORBIT sees it by reflection.
    public static class InkErrands
    {
        public static bool Accept = true;
        public static readonly List<(string Bot, InkErrandKind Kind, float X, float Y, float Z, float Radius, float Weight, bool Running, bool Alone)> Pushed = new();
        public static bool TryPush(string profileId, InkErrandKind kind, float x, float y, float z, float radius, float weight,
            bool extractionRunning, bool alone)
        {
            if (Accept) Pushed.Add((profileId, kind, x, y, z, radius, weight, extractionRunning, alone));
            return Accept;
        }
    }
    // An INK from before the avoided areas.
    public static class OldInkTelemetry { public static bool IsInkBot(string id) => true; }
}
namespace Orbit
{
    public static class Log
    {
        public static readonly List<string> Always_ = new(), Messages = new();
        public static void Always(string s) => Always_.Add(s);
        public static void Info(string s) => Messages.Add(s);
        public static void Debug(string s) => Messages.Add(s);
    }
}
namespace Orbit.Helpers
{
    public enum TransitionPhase { WaypointSearch, WaypointPath }
    public static class PerformanceJournal
    {
        public static bool Enabled;
        public static IDisposable Measure(TransitionPhase p, string k, string d, int id) => new Scope();
        public static void Event(string k, string detail) { }
        private class Scope : IDisposable { public void Dispose() { } }
    }
    // Defaults of the client's personality section.
    public static class PathHelper { public static float TotalLength(Vector3[] corners) => 0f; }
    public static class ServerConfig
    {
        public static MainObjectivesSection MainObjectives = new();
        public class MainObjectivesSection { public float RoamSplinterRadius = 50f; }
        public static PersonalitiesSection Personalities = new();
        public class PersonalitiesSection
        {
            public bool Enabled = true;
            public string BrainsTimmy = "Timmy";
            public string BrainsCautious = "Rat, Coward, SnappingTurtle";
            public string BrainsAverage = "Normal";
            public string BrainsAggressive = "Wreckless, Chad";
            public string BrainsVeryAggressive = "GigaChad";
        }
    }
}
namespace Orbit.Interop
{
    public static class CombatAiMods
    {
        public static string PersonalityName(Bot bot) => InkBridge.GetPersonalityName(bot?.ProfileId);
    }
}
namespace Orbit.Entities
{
    public enum SquadObjectiveState { None, Moving }
    public class Entity { }
    public class Bot { public bool IsDead; public string ProfileId; public Vector3 Position; }
    public class LootHandler { public bool LootTaskRunning; }
    public class Objective { public Waypoint Location; public SquadObjectiveState Status; }
    public class AgentObjective { public Waypoint Location; }
    public class Agent : Entity
    {
        public string ProfileId => Bot.ProfileId;
        internal readonly Orbit.Interop.AgentAvoidState Avoid = new();
        public EFT.Player Player;
        public int Id; public Vector3 Position; public Bot Bot = new(); public Squad Squad;
        public AgentObjective Objective = new();
        public bool IsActive = true, SoloExtractRequested;
        public LootHandler LootHandler;
        public HashSet<int> ValueSkippedPoiIds = new();
        public Rejections AccessRejectedPoiIds = new();
    }
    public class Rejections { public void DoorOpened(int id) { } }
    public enum MainObjectiveType { Kills, LootValue, Quest }
    public class MainObjective
    {
        public MainObjectiveType Type;
        public bool Completed, AreaReturnDeferred;
        public float AreaStartedAt, LootValueEnteredAt;
        public Vector2Int CellCoords;
        public Vector3 Position;
        public bool KillAmbush;
        public float KillsRoamStartedAt;
        public string ZoneFloorId;
        public bool HasAreaAnchor => true;
        public bool CanPursue(List<MainObjective> mains) => !Completed;
    }
    public class Squad : Entity
    {
        internal readonly Orbit.Interop.SquadAvoidState Avoid = new();
        public int Id = 1;
        public List<Agent> Members = new();
        public Agent Leader => Members[0];
        public List<MainObjective> MainObjectives = new();
        public Objective Objective = new();
        public bool ExtractRequested, PendingDispatchCompletedCurrent;
        public int CombatCallerMemberIdx = -1;
        public float GhostFightUntil = -1f;
        public HashSet<int> CompletedPoiIds = new();
        public Dictionary<int, float> RecentlyVisitedPoiCooldowns = new();
        public int ConsecutiveDispatchFailures;
        public override string ToString() => "Squad(1)";
    }
}
namespace Orbit.Navigation
{
    public enum WaypointCategory { ContainerLoot, LooseLoot, Corpse, Synthetic, Quest, Exfil }
    public class Waypoint
    {
        public int Id; public string Name = "goal"; public WaypointCategory Category; public Vector3 Position;
        public bool IsAirdrop, IsStandSpot;
        public string RecoveryPatrolFloor;
        public List<EFT.Interactive.Door> LockedDoorsOnPath;
        public override string ToString() => "Waypoint(" + Id + ")";
        public Waypoint() { }
        public Waypoint(int id, WaypointCategory category, string name, Vector3 position, float radius, List<int> cover, List<int> doors, object target)
        { Id = id; Category = category; Name = name; Position = position; }
    }
    public class Cell { public List<Waypoint> Waypoints = new(); public bool HasWaypoints => Waypoints.Count > 0; }
}
namespace Orbit.Systems
{
    public static class DangerZones { public static bool IsInside(Vector3 p) => false; }
    public static class GhostNoiseInvestigation { public static bool Committed(Squad squad) => false; }
    public static class LockedDoorPath { public static bool Crosses(EFT.Interactive.Door door, Vector3[] corners) => false; }
    public static class MultiStepAccess { public static bool CanForceUnlock(EFT.Interactive.Door d) => false; }
    public partial class WaypointSystem
    {
        // 100 m cells, x and z from 0: every point is reachable and nothing is claimed or looted.
        private const int Size = 6, OwnKillCorpseMaxCellDistance = 3, IslandedFailureThreshold = 3;
        private readonly Cell[,] _cells = new Cell[Size, Size];
        private readonly Vector2[,] _advectionField = new Vector2[Size, Size], _convergenceField = new Vector2[Size, Size];
        private readonly Dictionary<int, int> _corpseKillerSquadId = new(), _claims = new();
        internal Waypoint CreateVirtualWaypoint(Vector3 position, string name)
            => new(NewRuntimeWaypointId(), WaypointCategory.Synthetic, name, position, 1f, new(), new(), null);
        private readonly Dictionary<int, Vector2Int> _waypointCells = new();
        private readonly HashSet<int> _pathReachable = new();
        private readonly Queue<Vector2Int> _validCellQueue = new();
        public bool Roams = true;
        public int Queries;
        private int _runtimeId = 5000;
        private int NewRuntimeWaypointId() => ++_runtimeId;
        // No squad here is stranded, so nothing patrols locally.
        private bool CanPatrolLocally(DispatchSearch search) => false;
        private IEnumerable<Waypoint> SearchLocalPatrol(DispatchSearch search) => throw new InvalidOperationException("Unexpected patrol");
        private bool HasReachedZoneFloor(Squad squad, Waypoint point, Vector3 position) => true;
        private bool IsWaypointReachable(Waypoint point, Squad squad) { Queries++; _pathReachable.Add(point.Id); return true; }
        public static float XzDistanceSqr(Vector3 a, Vector3 b) => (a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z);
        private bool MatchesZoneFloor(string floor, Vector3 point) => true;
        private bool MatchesZoneFloorAtTarget(string floor, Vector3 target, Vector3 point) => true;
        private List<EFT.Interactive.Door> CollectNearbyLockedDoors(Vector3 origin, float radius) => null;
        private static bool CalculateTimedPath(Vector3 from, Vector3 to, UnityEngine.AI.NavMeshPath path, TransitionPhase phase, string label, int squad)
        {
            UnityEngine.AI.NavMesh.PathTargets.Add(to);
            path.status = UnityEngine.AI.NavMeshPathStatus.PathComplete;
            path.corners = [from, to];
            return true;
        }
        public void CorpseOfSquad(int id, int squad) => _corpseKillerSquadId.Add(id, squad);
        public MainObjective Sweep;

        public WaypointSystem()
        {
            for (var x = 0; x < Size; x++)
                for (var y = 0; y < Size; y++) { _cells[x, y] = new(); _validCellQueue.Enqueue(new(x, y)); }
        }

        public Waypoint Add(int id, float x, float z, WaypointCategory category = WaypointCategory.ContainerLoot)
        {
            var point = new Waypoint { Id = id, Category = category, Position = new(x, 0, z) };
            var cell = WorldToCell(point.Position);
            _cells[cell.x, cell.y].Waypoints.Add(point);
            _waypointCells.Add(id, cell);
            return point;
        }

        public Vector2Int WorldToCell(Vector3 p) => new((int)(p.x / 100f), (int)(p.z / 100f));
        private bool IsValidCell(Vector2Int c) => c.x >= 0 && c.y >= 0 && c.x < Size && c.y < Size;
        private bool NeedsNoPath(Waypoint p) => _pathReachable.Contains(p.Id);
        private bool RequiresReachabilityCheck(WaypointCategory c) => true;
        private bool IsSquadKnownUnreachable(Squad s, int id) => false;
        private bool TryReachabilityWithoutPath(Waypoint p, Squad s, Vector3? m, Agent a, out bool verdict, out Vector3 origin)
        { verdict = false; origin = default; return false; }

        private bool IsSquadKnownReachable(Squad s, int id) => _pathReachable.Contains(id);
        // A path here is one query with one answer: every candidate is reachable.
        private PartialPathChain StartReachabilityPath(Vector3 from, Vector3 to, string label, int squad) => default;
        private void ContinueReachabilityPath(ref PartialPathChain chain, string label, int squad) { }
        private bool ApplyReachability(Waypoint p, Squad s, Vector3? m, Agent a, Vector3 origin, in PartialPathChain chain)
            => IsWaypointReachable(p, s);
        private Waypoint PickFromCell(Cell c, Entity e, Vector2Int v)
            => c.Waypoints.FirstOrDefault(p => NeedsNoPath(p) && CanSelectMemberDoorTarget((Squad)e, p));
        private Waypoint CommitWaypoint(Entity e, Vector2Int c, Waypoint p) => p;
        private Vector2Int ChooseAssignmentCell(Entity e, Vector2Int c) => c;
        private void ReleaseAssignment(Entity e) { }
        private bool SquadOwnsQuest(Squad s, Waypoint p) => true;
        private bool SquadCanUseWaypoint(Squad s, bool pmc, Waypoint p) => true;
        private static bool IsSquadPmc(Squad s) => true;
        private static bool HasFailedDoorOnPath(Squad s, Waypoint p) => false;
        private static bool MemberRejected(Agent a, Waypoint p) => false;
        private static bool AllAliveMembersValueSkipped(Squad s, int id) => false;
        private Waypoint TryPickOwnKillCorpse(Squad s) => null;
        private static bool ObjectiveCombat(Squad s) => false;
        private void ClearSquadUnreachabilityForCell(Squad s, Vector2Int c) { }
        private void PruneExfilSearches() { }
        private void PruneMemberAccess() { }
        private QuestScavs _questScavs => null;
        private class QuestScavs
        {
            public bool AppliesTo(Squad squad) => false;
            public Vector2 Pull(Vector3 pos, out bool inside) { inside = false; return default; }
            public float PatrolWeight(Waypoint point) => 1f;
        }
        private MainObjective EngagedLootSweep(Squad squad) => Sweep;
        private bool SweepPointOutstanding(Squad squad, Waypoint point) => true;
        private Waypoint FindSweepPoint(Squad squad, Vector2Int c)
            => _cells[c.x, c.y].Waypoints.FirstOrDefault(p => NeedsNoPath(p) && CanSelectMemberDoorTarget(squad, p));
        private bool FactionLocalOnly(Entity e) => !Roams;
        private bool IsCurrentCellAnchorOfPendingMain(Squad s, Vector2Int c) => false;
        private bool IsSquadIslanded(Entity e) => false;
        private Vector2 ScopedAttraction(Squad s, Vector2Int c) => new(1, 0);
        private Vector2 ComputeHomeAttraction(Entity e, Vector2Int c) => default;
        private Vector2 ComputeMainObjectiveAttraction(Entity e, Vector2Int c) => default;
        private bool MatchesDestinationFloor(object floor, Waypoint p) => true;
        private object ZoneFloorForCell(Squad s, Vector2Int c) => null;
        private static bool IsLootCategory(WaypointCategory c)
            => c is WaypointCategory.LooseLoot or WaypointCategory.ContainerLoot or WaypointCategory.Corpse;
        private bool IsLootCooldownActive(Entity e, Vector2Int c) => false;
        private static bool CellHasRuntimeLootPoi(in Cell c) => false;
        private bool CanDiscoverCorpse(Squad s, Waypoint p) => true;
    }
}

namespace Orbit.Interop
{
    internal static class AvoidWalk
    {
        internal static UnityEngine.Vector3? Exit(Orbit.Entities.Agent agent, out int key)
        {
            var goal = agent.Objective.Location;
            key = goal?.Id ?? -1;
            return goal?.Category == Orbit.Navigation.WaypointCategory.Exfil ? goal.Position : null;
        }
    }
}

namespace Orbit.Navigation { public struct CoverPoint { } }

namespace Orbit.Navigation
{
    internal struct PartialPathChain { internal bool Pending => false; }
}
