using Comfort.Common;
using EFT;
using EFT.CameraControl;
using Orbit.Helpers;
using Orbit.Patches;
using Orbit.Systems;
using UnityEngine;
using UnityEngine.AI;

var checks = 0;
void Check(bool ok, string what)
{
    checks++;
    if (!ok) throw new Exception("FAILED: " + what);
}

// A bot at the origin; the game's cover point is 8 m east. The only player is far west.
var world = Singleton<GameWorld>.Instance = new GameWorld();
var human = new Player();
world.AllAlivePlayersList.Add(human);
var cover = new Vector3(8, 0, 0);
string Lines() => string.Join(" | ", Orbit.Log.Lines);

(BotOwner Bot, BotPathFinderCorePoints Finder) Stand()
{
    ServerConfig.General.NoVisibleJumps = true;
    Physics.WallX = float.NaN;
    human.PlayerBones.Head.Original.position = new Vector3(-100, 1.6f, 0);
    CameraManager.Instance.Camera.transform.position = new Vector3(-100, 1.6f, 0);
    CameraManager.Instance.Camera.Forward = new Vector3(1, 0, 0);
    BotPathFinderCorePoints.Connected = true;
    BotPathFinderCorePoints.CoverSearches = 0;
    BotGroundPlacement.Supported = true;
    BotGroundPlacement.FloorBelow = false;
    NavMesh.OnMesh = true;
    Orbit.Log.Lines.Clear();
    var bot = new BotOwner();
    var finder = new BotPathFinderCorePoints { _owner = bot };
    finder._covers.Closest.Position = cover;
    return (bot, finder);
}

// The sight rule. The player is out of the way behind a wall at x = -50.
var (bot, finder) = Stand();
Check(JumpSight.AnyoneCouldSee(default), "a living player with a clear line, at any distance");
Physics.WallX = -50;
CameraManager.Instance.Camera.transform.position = new Vector3(30, 5, 0);
CameraManager.Instance.Camera.Forward = new Vector3(-1, 0, 0);
Check(JumpSight.AnyoneCouldSee(default) && JumpSight.CameraCouldSee(default), "on the screen of a freecam or spectator");
CameraManager.Instance.Camera.Forward = new Vector3(1, 0, 0);
Check(!JumpSight.AnyoneCouldSee(default), "behind the camera");
CameraManager.Instance.Camera.transform.position = new Vector3(-6, 1.6f, 0);
CameraManager.Instance.Camera.Forward = new Vector3(-1, 0, 0);
Physics.WallX = -0.5f;
Check(JumpSight.AnyoneCouldSee(default), "within 10 m of the camera, behind a wall");
ServerConfig.General.NoVisibleJumps = false;
Check(!JumpSight.CameraCouldSee(default) && JumpSight.AnyoneCouldSee(default), "off: rescues ignore the camera, the log does not");

// The game's call: with no path it moves the body if it was asked to, and answers PathInvalid either way.
var item = new Vector3(0, 0, 20);
var searches = 0;
// skipped: another mod's prefix has answered the call before ours.
NavMeshPathStatus Go(BotPathFinderCorePoints f, bool path = false, Action inside = null, bool skipped = false)
{
    var mustHaveWay = true;
    NavMeshPathStatus result = skipped ? NavMeshPathStatus.PathInvalid : default;
    var run = VanillaJumpPatch.Prefix(f, item, ref mustHaveWay, ref result, !skipped) && !skipped;
    if (run)
    {
        searches++;
        inside?.Invoke();
        result = path ? NavMeshPathStatus.PathComplete : NavMeshPathStatus.PathInvalid;
        if (!path && mustHaveWay) f._owner.GetPlayer.Teleport(cover);
    }
    VanillaJumpPatch.Postfix(f, item, result, run);
    return result;
}

// method_1 as the game has it: its move goes through BotMover.Teleport.
void PathError(BotPathFinderCorePoints f, Vector3 to)
{
    if (PathErrorJumpPatch.Prefix())
    {
        var mover = new BotMover { _owner = f._owner };
        if (PathErrorMovePatch.Prefix(mover, to)) mover.Teleport(to);
    }
    PathErrorJumpPatch.Postfix(f);
    PathErrorJumpPatch.Finalizer();
}

// The game's item taker gives its item up on this answer.
(bot, finder) = Stand();
Check(Go(finder) == NavMeshPathStatus.PathInvalid && bot.GetPlayer.Teleports == 0, "seen, no path: no jump, the caller hears no way");
Check(Orbit.Log.Lines.Count == 1 && Lines().Contains("role=assault map=Woods")
    && Lines().Contains("why=no path t=0s end=jump refused, seen=yes"), "refused: " + Lines());
searches = 0;
Check(Go(finder) == NavMeshPathStatus.PathInvalid && searches == 0, "asking again at once costs no path search");
Time.time += 3;
Go(finder);
Check(searches == 1 && Orbit.Log.Lines.Count == 1, "later it is tried again, with one line per spot");
Time.time += 3;
Physics.WallX = -50;
Go(finder);
Check(bot.GetPlayer.Teleports == 1 && Lines().Contains("end=jumped by the game") && Lines().Contains("seen=no"),
    "it jumps once nobody looks: " + Lines());

(bot, finder) = Stand();
Physics.WallX = -50;
BotPathFinderCorePoints.Connected = false;
Check(Go(finder) == NavMeshPathStatus.PathInvalid && bot.GetPlayer.Teleports == 1 && Lines().Contains("why=island"),
    "unseen, no path: it jumps as before: " + Lines());

(bot, finder) = Stand();
Physics.WallX = 4;
human.PlayerBones.Head.Original.position = new Vector3(30, 1.6f, 0);
CameraManager.Instance.Camera.transform.position = new Vector3(30, 1.6f, 0);
Check(!JumpSight.AnyoneCouldSee(default) && JumpSight.AnyoneCouldSee(cover), "only the arrival is in view");
Go(finder);
Check(bot.GetPlayer.Teleports == 0, "no jump into view");

(bot, finder) = Stand();
Check(Go(finder, path: true) == NavMeshPathStatus.PathComplete && bot.GetPlayer.Teleports == 0 && Orbit.Log.Lines.Count == 0,
    "a path exists: untouched");

(bot, finder) = Stand();
Physics.WallX = -50;
bot.BotLay.IsLay = true;
Go(finder);
Check(bot.GetPlayer.Teleports == 0 && Orbit.Log.Lines.Count == 0, "a bot that cannot get up is not moved");

(bot, finder) = Stand();
ServerConfig.General.NoVisibleJumps = false;
Go(finder);
Check(bot.GetPlayer.Teleports == 1 && Lines().Contains("end=jumped by the game") && Lines().Contains("seen=yes"), "off: " + Lines());

// A body off the mesh with nothing under it is put back whoever looks, by either jump.
(bot, finder) = Stand();
NavMesh.OnMesh = false;
BotGroundPlacement.Supported = false;
Go(finder);
Check(bot.GetPlayer.Teleports == 1 && Lines().Contains("why=off the mesh") && Lines().Contains("seen=yes"), "lost body: " + Lines());
(bot, finder) = Stand();
NavMesh.OnMesh = false;
BotGroundPlacement.Supported = false;
PathError(finder, cover);
Check(bot.GetPlayer.Teleports == 1, "lost body, path-error jump");
(bot, finder) = Stand();
NavMesh.OnMesh = false;
Go(finder);
Check(bot.GetPlayer.Teleports == 0, "off the mesh but on something: the sight rule holds");
(bot, finder) = Stand();
NavMesh.OnMesh = false;
BotGroundPlacement.Supported = false;
BotGroundPlacement.FloorBelow = true;
Go(finder);
Check(bot.GetPlayer.Teleports == 0, "off a ledge with floor below: about to land, the sight rule holds");

// The path-error jump asks for both ends.
(bot, finder) = Stand();
PathError(finder, cover);
Check(bot.GetPlayer.Teleports == 0, "no path-error jump for a seen bot");
Physics.WallX = 4;
human.PlayerBones.Head.Original.position = new Vector3(30, 1.6f, 0);
CameraManager.Instance.Camera.transform.position = new Vector3(30, 1.6f, 0);
PathError(finder, cover);
Check(bot.GetPlayer.Teleports == 0, "no path-error jump into view");
(bot, finder) = Stand();
Physics.WallX = -50;
PathError(finder, cover);
Check(bot.GetPlayer.Teleports == 1, "unseen it happens");
(bot, finder) = Stand();
Check(PathErrorMovePatch.Prefix(new BotMover { _owner = bot }, cover), "a move from elsewhere is left alone");
Physics.WallX = -50;
Go(finder, inside: () => PathError(finder, cover));
Check(bot.GetPlayer.Teleports == 1, "inside a call the one jump is the decided one");

// Sight first, then one cover search; none for a bot seen where it stands.
(bot, finder) = Stand();
Go(finder);
Check(BotPathFinderCorePoints.CoverSearches == 0, "seen: no cover search");
(bot, finder) = Stand();
Physics.WallX = -50;
Go(finder);
Check(BotPathFinderCorePoints.CoverSearches == 1, "jump: one cover search, the log line included");

// A moved bot or target is asked again: the game drops an item on "no way".
(bot, finder) = Stand();
Go(finder);
searches = 0;
item = new Vector3(0, 0, 20.8f);
Check(Go(finder, path: true) == NavMeshPathStatus.PathComplete && searches == 1, "a reachable item beside a refused one");
Go(finder);
bot.GetPlayer.Position = new Vector3(0.5f, 0, 0);
Check(Go(finder, path: true) == NavMeshPathStatus.PathComplete, "the bot has moved");

// A call another mod has answered is not jumped for.
(bot, finder) = Stand();
Physics.WallX = -50;
Go(finder, skipped: true);
Check(bot.GetPlayer.Teleports == 0 && Orbit.Log.Lines.Count == 0, "skipped call");

(bot, finder) = Stand();
NavMesh.OnMesh = false;
ServerConfig.General.NoVisibleJumps = false;
Go(finder, path: true, inside: () =>
{
    bot.GetPlayer.Teleport(cover);
    PathErrorJumpPatch.Postfix(finder);
});
Check(Orbit.Log.Lines.Count == 1 && Lines().Contains("why=off the mesh") && Lines().Contains("end=path-error jump by the game"),
    "the path-error jump is counted once: " + Lines());

// A failure of the rule itself: the game jumps as without it, with one error line.
var bones = human.PlayerBones;
(bot, finder) = Stand();
CameraManager.Instance.Camera.Forward = new Vector3(-1, 0, 0);
human.PlayerBones = null;
Go(finder);
Time.time += 3;
human.PlayerBones = bones;
var (other, otherFinder) = Stand();
CameraManager.Instance.Camera.Forward = new Vector3(-1, 0, 0);
human.PlayerBones = null;
Go(otherFinder);
PathError(otherFinder, new Vector3(9, 0, 0));
human.PlayerBones = bones;
Check(bot.GetPlayer.Teleports == 1 && other.GetPlayer.Teleports == 2 && Orbit.Log.Errors.Count == 1,
    "on failure the game's jumps happen, logged once");

Console.WriteLine($"JumpSight: {checks} checks passed");
