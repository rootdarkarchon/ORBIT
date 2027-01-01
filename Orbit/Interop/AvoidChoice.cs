using Orbit.Sain;

namespace Orbit.Interop;

/// <summary>What the goal left behind an avoided area is to the squad.</summary>
internal enum AvoidedGoalKind
{
    /// <summary>A quest spot, a mission step or a boss hunt.</summary>
    Task,
    /// <summary>A body, an airdrop or a goal in the squad's started loot-value area.</summary>
    Valuable,
    Ordinary,
}

internal enum AvoidDecision
{
    GoFarther,
    Wait,
    WalkThrough,
}

/// <summary>
/// What a squad does when the near search only has goals inside avoided areas, by the leader's personality. The owner's
/// table, asked only then: a free goal nearby is taken by everyone.
/// </summary>
internal static class AvoidChoice
{
    private const AvoidDecision Go = AvoidDecision.GoFarther;
    private const AvoidDecision Wait = AvoidDecision.Wait;
    private const AvoidDecision Walk = AvoidDecision.WalkThrough;

    // Rows are AvoidedGoalKind, columns PersonalityArchetype. Each cell: (a free goal only farther away, none anywhere).
    private static readonly (AvoidDecision Farther, AvoidDecision Nothing)[,] Table =
    {
        //            Timmy         Cautious      Average     Aggressive    VeryAggressive
        /* Task */     { (Wait, Wait), (Wait, Wait), (Go, Wait), (Walk, Walk), (Walk, Walk) },
        /* Valuable */ { (Wait, Wait), (Wait, Wait), (Go, Wait), (Walk, Walk), (Walk, Walk) },
        /* Ordinary */ { (Go, Wait),   (Go, Wait),   (Go, Wait), (Go, Walk),   (Walk, Walk) },
    };

    internal static AvoidDecision Of(PersonalityArchetype leader, AvoidedGoalKind kind, bool freeFarther)
    {
        var cell = Table[(int)kind, (int)leader];
        return freeFarther ? cell.Farther : cell.Nothing;
    }
}
