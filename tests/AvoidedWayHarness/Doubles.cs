using Orbit.Entities;
using Orbit.Navigation;
using UnityEngine;
using UnityEngine.AI;

namespace UnityEngine
{
    public struct Vector3(float x, float y, float z)
    {
        public float x = x, y = y, z = z;
        public readonly float sqrMagnitude => x * x + y * y + z * z;
        public readonly Vector3 normalized => sqrMagnitude > 0 ? this * (1f / MathF.Sqrt(sqrMagnitude)) : default;
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 a, float f) => new(a.x * f, a.y * f, a.z * f);
        public override readonly string ToString() => $"({x},{y},{z})";
    }
    internal static class Mathf
    {
        public static float Clamp01(float n) => Math.Clamp(n, 0, 1);
        public static float Sqrt(float n) => MathF.Sqrt(n);
        public static float Abs(float n) => MathF.Abs(n);
        public static float Min(float a, float b) => MathF.Min(a, b);
        public static float Max(float a, float b) => MathF.Max(a, b);
    }
    internal static class Time { public static int frameCount; public static float time; }
}
namespace UnityEngine.AI
{
    public enum NavMeshPathStatus { PathComplete, PathPartial, PathInvalid }
    internal static class NavMesh
    {
        internal const int AllAreas = -1;
        internal record struct Hit(Vector3 position);
        internal static bool SamplePosition(Vector3 pivot, out Hit hit, float radius, int areas)
        {
            hit = new Hit(pivot);
            return true;
        }
    }
}
namespace Orbit
{
    internal static class Log
    {
        internal static bool InfoEnabled => false;
        internal static void Info(string line) { }
        internal static void Debug(string line) { }
    }
}
namespace Orbit.Interop
{
    internal static class InkBridge
    {
        internal static int AvoidAreaStride => 5;
        internal static readonly Dictionary<string, float[]> Areas = new();
        internal static int CopyAvoidAreas(string id, float[] buffer)
        {
            if (!Areas.TryGetValue(id, out var areas)) return 0;
            Array.Copy(areas, buffer, areas.Length);
            return areas.Length / AvoidAreaStride;
        }
    }
}
namespace Orbit.Entities
{
    internal enum MovementStatus { Stopped, Moving, Failed }
    internal enum MovementUrgency { Low, Medium }
    internal class Movement
    {
        internal MovementStatus Status;
        internal int PathRevision, CurrentCorner;
        internal bool Errand, Prone, Sprint;
        internal float Pose = 1, Speed = 1;
        internal MovementUrgency Urgency;
        internal Vector3 Target;
        internal Vector3[] Path;
        internal object Travel;
        internal bool HasPath => Path is { Length: > 0 };
    }
    internal class Bot { internal string ProfileId; internal bool IsDead; }
    internal class Objective { internal Waypoint Location; }
    internal class Agent
    {
        internal int Id;
        internal Bot Bot;
        internal Vector3 Position;
        internal bool IsDormant;
        internal Squad Squad;
        internal Waypoint InkHoldWaypoint;
        internal readonly Movement Movement = new();
        internal readonly Objective Objective = new();
        internal readonly Orbit.Interop.AgentAvoidState Avoid = new();
        internal GrenadeInterruptions GrenadeInterruptions;
    }
    internal class Squad
    {
        internal readonly List<Agent> Members = new();
        internal readonly Objective Objective = new();
        internal readonly Orbit.Interop.SquadAvoidState Avoid = new();
        internal bool ExtractRequested;
        internal Orbit.Systems.OperationPlan Operation;
        internal Orbit.Systems.RushPlan Rush;
        internal readonly Orbit.Systems.Owner MainApproach = new(), BossLoot = new(), CorpseEscort = new();
        internal readonly Orbit.Systems.CampPlan Camp = new();
    }
}
namespace Orbit.Navigation
{
    internal enum WaypointCategory { Synthetic, ContainerLoot, Exfil }
    internal class Waypoint
    {
        internal int Id;
        internal WaypointCategory Category;
        internal Vector3 Position;
        internal bool IsStandSpot;
    }
    internal class NavJob(Vector3 origin, Vector3 target)
    {
        internal Vector3 Target = target;
        internal Vector3[] Path = [origin, target];
        internal NavMeshPathStatus Status = NavMeshPathStatus.PathComplete;
        internal object Travel = new();
    }
    internal static class DangerZones { internal static bool IsInside(Vector3 point) => false; }
    internal static class DirectionalMineSafety
    {
        internal static bool Blocks(Vector3 from, Vector3[] corners, out int mine)
        {
            mine = 0;
            return false;
        }
    }
}
namespace Orbit.Systems
{
    internal class Owner
    {
        internal Agent Member;
        internal bool Owns(Agent agent) => agent == Member;
    }
    internal class CampPlan : Owner { internal Owner Approach; }
    internal class CorpseEscort { internal static bool InFlight(Agent agent) => false; }
    internal class ExtractCampApproach { internal static bool Owns(Squad squad, Agent agent) => false; }
    internal class OperationDefinition { internal bool Extraction; }
    internal class OperationPlan : Owner
    {
        internal OperationDefinition Definition = new();
        internal Vector3 ExitPosition;
    }
    internal class Sniper { internal bool IsPostShift(Agent agent) => false; }
    internal class RushPlan : Owner { internal Sniper Sniper; }
    internal class TravelWorld
    {
        internal int Queries;
        // An open floor: every walk is straight unless a case walls it off.
        internal Func<Vector3, Vector3, Vector3[]> CompletePath = (a, b) => [a, b];
        internal Vector3[] Path(Vector3 from, Vector3 to)
        {
            Queries++;
            return CompletePath(from, to);
        }
    }
    public partial class MovementSystem
    {
        private const float TargetEpsSqr = 2.25f;
        internal readonly TravelWorld _travelWorld = new();
        internal int Orders;

        internal void MoveToByPath(Agent agent, Vector3 destination, float pose = 1f, float speed = 1f, bool prone = false,
            bool sprint = false, MovementUrgency urgency = MovementUrgency.Medium, bool styledTravel = false, bool errand = false)
        {
            Orders++;
            agent.Movement.Target = destination;
            agent.Movement.PathRevision++;
            agent.Movement.Path = null;
        }

        // The two checks in the order ProcessMoveJobs asks them; true while the job stays queued.
        internal AvoidedRoute Judge(Agent agent, NavJob job)
        {
            if (!ResolveGrenadeRoute(agent, job, agent.Movement.PathRevision)) return AvoidedRoute.Wait;
            return ResolveAvoidedRoute(agent, job, agent.Movement.PathRevision);
        }

        internal void Rejudge(Agent agent) => RejudgeForAreas(agent);
    }
}
