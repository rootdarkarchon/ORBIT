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
    JumpEpisodes.RaidEnd();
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

// The game's jumps are logged, never stopped.
void Game(BotPathFinderCorePoints f, Action jump)
{
    VanillaJumpLogPatch.Prefix(f);
    jump();
    VanillaJumpLogPatch.Postfix(f);
}

(bot, finder) = Stand();
Game(finder, () => { });
Check(Orbit.Log.Lines.Count == 0, "no jump, no line");
Game(finder, () => bot.GetPlayer.Teleport(cover));
Check(Orbit.Log.Lines.Count == 1 && Lines().Contains("role=assault map=Woods")
    && Lines().Contains("why=no path waited=0s end=jumped by the game") && Lines().Contains("seen=yes"), "seen jump: " + Lines());

(bot, finder) = Stand();
Physics.WallX = -50;
BotPathFinderCorePoints.Connected = false;
Game(finder, () => bot.GetPlayer.Teleport(cover));
Check(Lines().Contains("why=island") && Lines().Contains("seen=no"), "unseen jump: " + Lines());

(bot, finder) = Stand();
NavMesh.OnMesh = false;
Game(finder, () =>
{
    bot.GetPlayer.Teleport(cover);
    PathErrorJumpLogPatch.Postfix(finder);
});
Check(Orbit.Log.Lines.Count == 1 && Lines().Contains("why=off the mesh") && Lines().Contains("end=path-error jump by the game"),
    "the path-error jump is counted once: " + Lines());

// ORBIT's held-back rescues: one line when the wait ends.
void Ends(string how, int seconds, Action<BotOwner> then)
{
    (bot, finder) = Stand();
    Time.time = 100;
    JumpEpisodes.Wait(bot, "island");
    JumpEpisodes.Wait(bot, "island");
    JumpEpisodes.Tick();
    Check(Orbit.Log.Lines.Count == 0, how + ": nothing while he waits");
    Time.time = 100 + seconds;
    then(bot);
    JumpEpisodes.Tick();
    Check(Orbit.Log.Lines.Count == 1 && Lines().Contains($"why=island waited={seconds}s end={how}"), how + ": " + Lines());
}
Ends("own way found", 7, b => b.GetPlayer.Position = new Vector3(0, 0, 3));
Ends("moved unseen", 8, b => JumpEpisodes.Moved(b, default, "island"));
Ends("taken by a combat layer", 9, b => b.InCombatLayer = true);
Ends("died", 10, b => b.IsDead = true);
Ends("raid end", 11, _ => JumpEpisodes.RaidEnd());

(bot, finder) = Stand();
JumpEpisodes.Moved(bot, default, "no path");
Check(Lines().Contains("why=no path waited=0s end=moved unseen"), "moved at once: " + Lines());

Console.WriteLine($"JumpSight: {checks} checks passed");
