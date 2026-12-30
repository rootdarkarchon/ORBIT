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
NavMeshPathStatus Go(BotPathFinderCorePoints f, bool path = false, Action inside = null)
{
    var mustHaveWay = true;
    NavMeshPathStatus result = default;
    if (VanillaJumpPatch.Prefix(f, item, ref mustHaveWay, ref result))
    {
        searches++;
        inside?.Invoke();
        result = path ? NavMeshPathStatus.PathComplete : NavMeshPathStatus.PathInvalid;
        if (!path && mustHaveWay) f._owner.GetPlayer.Teleport(cover);
    }
    VanillaJumpPatch.Postfix(f, item, result);
    return result;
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

(bot, finder) = Stand();
Check(!PathErrorJumpPatch.Prefix(finder), "no path-error jump for a seen bot");
Physics.WallX = -50;
Check(PathErrorJumpPatch.Prefix(finder), "unseen it happens");
var deferred = false;
Go(finder, inside: () => deferred = !PathErrorJumpPatch.Prefix(finder));
Check(deferred && bot.GetPlayer.Teleports == 1, "inside a call the one jump is the decided one");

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

Console.WriteLine($"JumpSight: {checks} checks passed");
