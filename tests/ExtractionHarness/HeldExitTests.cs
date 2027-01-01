using System;
using System.Linq;
using EFT.Interactive;
using Orbit;
using Orbit.Entities;
using Orbit.Interop;
using Orbit.Navigation;
using Orbit.Systems;
using UnityEngine;

// A bot INK holds can still leave the map: each kind of exit, steered by ORBIT or held by INK.
static class HeldExitTests
{
    enum Kind { Foot, CarAlone, CarShared, Gate, NoBackpack, Conditional }

    static readonly Vector3 Outside = new(20, 0, 0);

    public static void Run(Action<bool, string> check)
    {
        foreach (Kind kind in Enum.GetValues<Kind>())
        foreach (var held in new[] { false, true })
        {
            Stays(check, kind, held);
            Leaves(check, kind, held);
            ChangesHands(check, kind, held);
            OtherCombatMod(check, kind, held);
        }
        ThreeTimes(check);
        SameFrame(check);
        Backpack(check);
        SharedCar(check);
        Mates(check);
        NotEnding(check);
        Reset();
    }

    // Seconds from entering to leaving.
    static float Duration(Kind kind) => kind switch
    {
        Kind.CarAlone or Kind.CarShared => 60f,
        Kind.Gate or Kind.Conditional => 7f,
        _ => 5f,
    };

    static bool Car(Kind kind) => kind is Kind.CarAlone or Kind.CarShared;

    static void Reset()
    {
        InkBridge.Held.Clear();
        Orbit.Tasks.RaidTimeExtraction.Low.Clear();
        Errands.Pushes.Clear();
        NoBackpackExfil.Drops = NoBackpackExfil.Bag = NoBackpackExfil.Recover = false;
        NoBackpackExfil.Prepares = 0;
        MultiStepAccess.Conditional = false;
        MultiStepAccess.Active = true;
    }

    // The exit of one kind with its bots inside, on their way to it; the first is the one a case looks at.
    static (Scenario Scene, Agent Bot) Setup(Kind kind, bool held)
    {
        Reset();
        var s = new Scenario();
        if (!Car(kind))
        {
            s.Car.Settings.ExfiltrationType = EExfiltrationType.Individual;
            s.Car.Status = EExfiltrationStatus.RegularMode;
        }
        if (kind == Kind.Gate)
        {
            s.Car.Settings.Name = "ZB-014";
            s.Exit.ExfilGate = new Door { DoorState = EDoorState.Open };
        }
        if (kind is Kind.Gate or Kind.Conditional) s.Car.Settings.ExfiltrationTime = 7;
        MultiStepAccess.Conditional = kind == Kind.Conditional;
        NoBackpackExfil.Drops = kind == Kind.NoBackpack;
        var bot = s.Add(kind == Kind.CarAlone, default, ObjectiveStatus.None);
        if (kind == Kind.CarShared) s.Add(false, default, ObjectiveStatus.None);
        if (held) Take(s, bot, 0);
        // The walk through the gate is BunkerTests'; here ORBIT has brought him in.
        else if (kind == Kind.Gate) bot.Objective.Status = ObjectiveStatus.Extracting;
        return (s, bot);
    }

    // In the game's order: INK's layer switches, ORBIT ticks, and only then INK takes the bot.
    static void Take(Scenario s, Agent bot, float time)
    {
        bot.IsActive = false;
        s.Tick(time);
        InkBridge.Held.Add(bot);
    }

    // The hand-back: INK lets go, then the layer switches, before ORBIT ticks.
    static void Free(Agent bot)
    {
        InkBridge.Held.Remove(bot);
        bot.IsActive = true;
    }

    // ORBIT walking a bot in needs an update to take its task, one to arrive and one to start the timer.
    static void Enter(Scenario s)
    {
        s.Tick(0);
        s.Tick(0);
        s.Tick(0);
    }

    // The walk orders and poses given to the bot; a new order makes a new path.
    static (Vector3[] Path, int Poses) Given(Agent bot) => (bot.Movement.Path, bot.Bot.Poses);

    static bool Left(Agent bot) => bot.Bot.LeaveData.Removals == 1;

    static bool LastPush(Agent bot, bool leaving) => Errands.Pushes.LastOrDefault(p => p.Bot == bot) is { Bot: not null } push
        && push.Leaving == leaving && push.Exit;

    static void Stays(Action<bool, string> check, Kind kind, bool held)
    {
        var (s, bot) = Setup(kind, held);
        var cell = $"{kind}, {(held ? "INK holds" : "ORBIT steers")}";
        Enter(s);
        check(bot.Objective.Status == ObjectiveStatus.Extracting && bot.LeavingAt == s.Exit && LastPush(bot, true),
            $"{cell}, enters: leaving and INK told ({bot.Objective.Status}, {bot.LeavingAt != null})");
        s.Tick(Duration(kind) - .1f);
        check(!Left(bot), $"{cell}: not before the time is up");
        s.Tick(Duration(kind));
        check(Left(bot), $"{cell}: leaves when the time is up");
        check(!held || Given(bot) == (null, 0), $"{cell}: no order to a held bot {Given(bot).Poses}");
        check(Log.Messages.Any(m => m.Contains("leaving the map while INK holds it")) == held, $"{cell}: the held leaver is logged");
        check(Errands.Pushes.Where(p => p.Bot == bot).All(p => p.Leaving), $"{cell}: nothing told that stops the leaving");
    }

    static void Leaves(Action<bool, string> check, Kind kind, bool held)
    {
        var (s, bot) = Setup(kind, held);
        var cell = $"{kind}, {(held ? "INK holds" : "ORBIT steers")}";
        Enter(s);
        bot.Position = Outside;
        s.Tick(Duration(kind) / 2);
        // A bot ORBIT steers on an ordinary foot exit is left as before: its place isn't looked at again.
        if (!held && kind == Kind.Foot)
        {
            s.Tick(Duration(kind));
            check(Left(bot), $"{cell}: the foot timer of a steered bot goes on as before");
            return;
        }
        check(bot.LeavingAt == null && bot.ExitTimerStart < 0f && LastPush(bot, false),
            $"{cell}, goes outside: the timer stops and INK is told");
        check(!held || bot.Objective.Status == ObjectiveStatus.None && bot.Objective.Location == s.Exit
            && Given(bot) == (null, 0), $"{cell}, goes outside: goal kept, no order");
        s.Tick(Duration(kind) + 1);
        check(!Left(bot), $"{cell}: nobody leaves from outside");
        // A car's countdown doesn't wait; ORBIT's way back through a gate is BunkerTests'.
        if (Car(kind) || kind == Kind.Gate && !held) return;
        bot.Position = default;
        var back = Duration(kind) + 2;
        s.Tick(back);
        s.Tick(back);
        s.Tick(back + Duration(kind) - .1f);
        check(!Left(bot), $"{cell}: back inside it starts anew");
        s.Tick(back + Duration(kind));
        check(Left(bot), $"{cell}: and runs out");
    }

    static void ChangesHands(Action<bool, string> check, Kind kind, bool held)
    {
        var (s, bot) = Setup(kind, held);
        var cell = $"{kind}, {(held ? "handed back" : "taken")}";
        Enter(s);
        s.Tick(Duration(kind) / 2);
        var given = Given(bot);
        if (held) Free(bot);
        else Take(s, bot, Duration(kind) / 2);
        s.Tick(Duration(kind) * .75f);
        check(bot.LeavingAt == s.Exit && LastPush(bot, true), $"{cell}: the timer runs on");
        s.Tick(Duration(kind) - .1f);
        check(!Left(bot), $"{cell}: no earlier");
        s.Tick(Duration(kind));
        check(Left(bot), $"{cell}: and no later than without the change");
        check(held || Given(bot) == given, $"{cell}: no order once INK holds him {Given(bot).Poses}");
    }

    // A combat mod that is not INK: the foot timer is dropped, a car's countdown goes on without him.
    static void OtherCombatMod(Action<bool, string> check, Kind kind, bool held)
    {
        var (s, bot) = Setup(kind, held);
        var cell = $"{kind}, another mod takes a bot {(held ? "INK lets go of" : "ORBIT steered")}";
        Enter(s);
        // INK lets go and another layer has him: neither steered nor held.
        InkBridge.Held.Remove(bot);
        bot.IsActive = false;
        s.Tick(Duration(kind) / 2);
        s.Tick(Duration(kind) / 2 + .02f);
        check(bot.LeavingAt == null && bot.ExitTimerStart < 0f && LastPush(bot, false), $"{cell}: nothing runs for him");
        s.Tick(Duration(kind));
        check(!Left(bot), $"{cell}: he doesn't leave meanwhile");
    }

    static void ThreeTimes(Action<bool, string> check)
    {
        foreach (var kind in new[] { Kind.Foot, Kind.Gate })
        {
            var (s, bot) = Setup(kind, held: false);
            Enter(s);
            for (var i = 0; i < 3; i++)
            {
                Take(s, bot, 1 + i);
                s.Tick(1.2f + i);
                Free(bot);
                s.Tick(1.5f + i);
            }
            s.Tick(Duration(kind) - .1f);
            check(!Left(bot) && Errands.Pushes.Where(p => p.Bot == bot).All(p => p.Leaving),
                $"{kind}, taken and handed back three times: not yet, and never told as stopped");
            s.Tick(Duration(kind));
            check(Left(bot), $"{kind}, taken and handed back three times: after its time in all");
        }
    }

    static void SameFrame(Action<bool, string> check)
    {
        // Taken in the frame he would arrive, and in the one between arriving and the timer's start.
        foreach (var kind in new[] { Kind.Foot, Kind.CarAlone })
        foreach (var ticks in new[] { 1, 2 })
        {
            var (s, bot) = Setup(kind, held: false);
            for (var i = 0; i < ticks; i++) s.Tick(0);
            check(bot.LeavingAt == null, $"{kind}: not yet leaving after {ticks} ticks");
            Take(s, bot, 0);
            s.Tick(.1f);
            check(bot.LeavingAt == s.Exit, $"{kind}, taken as he enters ({ticks}): the timer starts");
            s.Tick(.1f + Duration(kind));
            check(Left(bot) && bot.Bot.Poses == 0, $"{kind}, taken as he enters ({ticks}): leaves");
        }
        {
            var (s, bot) = Setup(Kind.Foot, held: true);
            Enter(s);
            s.Tick(4.9f);
            Free(bot);
            s.Tick(5);
            check(Left(bot), "handed back in the frame the time is up: leaves in it");
        }
    }

    static void Backpack(Action<bool, string> check)
    {
        var (s, bot) = Setup(Kind.NoBackpack, held: true);
        NoBackpackExfil.Bag = true;
        Enter(s);
        s.Tick(10);
        check(NoBackpackExfil.Prepares == 0 && bot.LeavingAt == null && !Left(bot) && bot.Objective.Status != ObjectiveStatus.Extracting,
            "held with a backpack: no drop, no timer");
        Free(bot);
        s.Tick(11);
        check(NoBackpackExfil.Prepares > 0 && !NoBackpackExfil.Bag, "handed back: he drops it");
        s.Tick(12);
        s.Tick(12);
        check(bot.LeavingAt == s.Exit, "then the timer runs");
        s.Tick(17);
        check(Left(bot), "and he leaves");
    }

    static void SharedCar(Action<bool, string> check)
    {
        // One held inside, one held outside, one steered inside: the car leaves by itself, or after the waiting.
        foreach (var native in new[] { true, false })
        {
            var (s, inside) = Setup(Kind.CarShared, held: true);
            var steered = s.Squad.Members[1];
            var outside = s.Add(false, Outside, ObjectiveStatus.None);
            Take(s, outside, 0);
            Enter(s);
            check(inside.LeavingAt == s.Exit && steered.LeavingAt == s.Exit && outside.LeavingAt == null,
                "shared car: waiting inside counts as leaving, outside doesn't");
            float end;
            if (native)
            {
                s.Tick(10);
                s.Car.SetStatusLogged(EExfiltrationStatus.NotPresent, "departure");
                end = 10.02f;
                s.Tick(end);
            }
            else
            {
                s.Tick(90);
                s.Tick(149.9f);
                check(!Left(inside) && !Left(steered), "shared car: 90 s for the others, then the countdown");
                end = 150;
                s.Tick(end);
            }
            check(Left(inside) && Left(steered) && !Left(outside), $"shared car, native={native}: who is inside leaves");
            check(outside.Objective.Location == s.Exit, "the held one outside keeps his goal");
            s.Tick(end + 1);
            check(!Left(outside) && outside.LeavingAt == null, "and nothing runs for him");
        }
        {
            var (s, first) = Setup(Kind.CarShared, held: true);
            var second = s.Squad.Members[1];
            Take(s, second, 0);
            var given = Given(second);
            Enter(s);
            s.Tick(59.9f);
            check(!Left(first), "INK holds everybody: the countdown runs");
            s.Tick(60);
            check(Left(first) && Left(second) && Given(first) == (null, 0) && Given(second) == given, "INK holds everybody: the car takes them");
        }
    }

    // A healthy bot stays in its exit while INK holds a mate near it; the car doesn't wait for a fight.
    static void Mates(Action<bool, string> check)
    {
        foreach (var kind in new[] { Kind.Foot, Kind.Gate, Kind.Conditional, Kind.NoBackpack, Kind.CarAlone, Kind.CarShared })
        foreach (var held in new[] { false, true })
        foreach (var own in new[] { false, true })
        {
            if (own && Car(kind)) continue;
            var (s, bot) = Setup(kind, held);
            if (own)
            {
                bot.SoloExtractRequested = true;
                s.Squad.ExtractRequested = false;
            }
            var cell = $"{kind}, {(held ? "INK holds" : "ORBIT steers")}, {(own ? "own exit" : "squad's")}, mate fighting";
            var mate = Car(kind) && kind == Kind.CarShared ? s.Squad.Members[1] : s.Add(false, new(10, 0, 0), ObjectiveStatus.None);
            var fighter = s.Add(false, new(10, 0, 0), ObjectiveStatus.None);
            Take(s, fighter, 0);
            Enter(s);
            if (kind == Kind.CarShared)
            {
                // The others are all there but the fighter: 90 s for him, then the countdown.
                s.Tick(90);
                s.Tick(150);
                check(Left(bot) && Left(mate), $"{cell}: the car leaves with whoever is in");
                continue;
            }
            s.Tick(Duration(kind));
            if (Car(kind))
            {
                check(Left(bot), $"{cell}: a car doesn't wait");
                continue;
            }
            s.Tick(Duration(kind) + 30);
            check(!Left(bot) && bot.LeavingAt == s.Exit && Errands.Pushes.Where(p => p.Bot == bot).All(p => p.Leaving),
                $"{cell}: he stays, and INK keeps being told he is leaving");
            InkBridge.Held.Remove(fighter);
            fighter.IsActive = true;
            s.Tick(Duration(kind) + 31);
            check(Left(bot), $"{cell}: the fight over, he goes");
        }
        foreach (var kind in new[] { Kind.Foot, Kind.Gate, Kind.Conditional, Kind.NoBackpack })
        {
            // Both in the exit, both fighting from inside it: neither waits for the other.
            var (s, bot) = Setup(kind, held: true);
            var second = s.Add(false, default, ObjectiveStatus.None);
            Take(s, second, 0);
            Enter(s);
            s.Tick(Duration(kind));
            check(Left(bot) && Left(second), $"{kind}, two mates leaving together: both go when their time is up");
        }
        foreach (var held in new[] { false, true })
        {
            var (s, bot) = Setup(Kind.Foot, held);
            var fighter = s.Add(false, new(10, 0, 0), ObjectiveStatus.None);
            Take(s, fighter, 0);
            Enter(s);
            s.Tick(5);
            check(!Left(bot), "he waits while the mate fights and there is time");
            Orbit.Tasks.RaidTimeExtraction.Low.Add(s.Squad);
            s.Tick(5.1f);
            check(Left(bot), $"raid time low, {(held ? "INK holds" : "ORBIT steers")}: he goes");
        }
        foreach (var why in new[] { "badly hurt", "mate far away", "mate gone" })
        foreach (var held in new[] { false, true })
        {
            var (s, bot) = Setup(Kind.Foot, held);
            var fighter = s.Add(false, new(why == "mate far away" ? 50 : 10, 0, 0), ObjectiveStatus.None);
            Take(s, fighter, 0);
            if (why == "badly hurt") bot.SoloExtractRequested = bot.SoloExtractIsEmergency = true;
            Enter(s);
            if (why == "mate gone")
            {
                s.Tick(5);
                check(!Left(bot), "he waits while the mate fights");
                s.Remove(fighter);
                s.Tick(5.1f);
            }
            else s.Tick(5);
            check(Left(bot), $"{why}, {(held ? "INK holds" : "ORBIT steers")}: nobody holds him back");
        }
        {
            // The recovery of a dropped bag is no way round the waiting.
            var (s, bot) = Setup(Kind.NoBackpack, held: false);
            var fighter = s.Add(false, new(10, 0, 0), ObjectiveStatus.None);
            Take(s, fighter, 0);
            Enter(s);
            NoBackpackExfil.Recover = true;
            s.Tick(20);
            check(!Left(bot), "a bot waiting for its mate is not recovered off the map");
        }
    }

    // What ends without leaving is told first; a bot that no longer wants out doesn't start.
    static void NotEnding(Action<bool, string> check)
    {
        {
            var (s, bot) = Setup(Kind.Conditional, held: true);
            Enter(s);
            MultiStepAccess.Active = false;
            s.Tick(1);
            check(bot.LeavingAt == null && LastPush(bot, false) && !Left(bot), "conditional exit closed: told and dropped");
        }
        {
            var (s, bot) = Setup(Kind.Foot, held: true);
            Enter(s);
            var pushes = Errands.Pushes.Count;
            bot.Objective.Location = null;
            bot.Objective.Status = ObjectiveStatus.None;
            s.Tick(1);
            check(bot.LeavingAt == null && bot.ExitTimerStart < 0f && Errands.Pushes.Count > pushes, "another goal: dropped and told");
            s.Tick(10);
            check(!Left(bot), "another goal: he stays");
        }
        foreach (var kind in new[] { Kind.Foot, Kind.CarShared })
        {
            var (s, bot) = Setup(kind, held: true);
            Enter(s);
            s.Squad.ExtractRequested = false;
            s.Tick(1);
            check(bot.LeavingAt == null && LastPush(bot, false) && bot.Objective.Status == ObjectiveStatus.None,
                $"{kind}, called off while INK holds him in the exit: told and stopped");
            Free(bot);
            s.Tick(1.1f);
            check(!Left(bot) && bot.LeavingAt == null, $"{kind}: nor does he leave once handed back");
        }
        {
            var (s, bot) = Setup(Kind.Foot, held: true);
            s.Squad.ExtractRequested = false;
            Enter(s);
            s.Tick(10);
            check(!Left(bot) && bot.LeavingAt == null, "an exit goal nobody wants any more starts nothing");
        }
        foreach (var kind in new[] { Kind.Gate, Kind.Conditional })
        {
            var (s, bot) = Setup(kind, held: true);
            if (kind == Kind.Gate) s.Exit.ExfilGate.DoorState = EDoorState.Shut;
            else MultiStepAccess.Active = false;
            Enter(s);
            s.Tick(10);
            check(!Left(bot) && bot.Objective.Status == ObjectiveStatus.None && Errands.Pushes.Count == 0,
                $"{kind} not usable: nothing happens to a held bot");
        }
    }
}
