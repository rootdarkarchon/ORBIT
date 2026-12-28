"""Run the portable ORBIT regression cases used as a porting baseline."""

from pathlib import Path
import shutil
import subprocess
import sys


ROOT = Path(__file__).resolve().parents[1]
CASES = {
    "GhostInventoryHarness": [()],
    "NativeLootPickupHarness": [()],
    "LootHandsHarness": [()],
    "LootLifecycleHarness": [(), ("--inventory",), ("--full-search",)],
    "LootDispatchHarness": [(), ("--corpse-escort",), ("--member-doors",)],
    "BackpackLootHarness": [()],
    "MagazineCompatibilityHarness": [()],
    "LootRoutingRegression": [()],
    "CorpseBeltRegression": [()],
    "WoodsInteractionRegression": [()],
    "ExtractionHarness": [()],
    "BotExclusionHarness": [()],
    "DoorNavMeshCleanupHarness": [()],
    "DoorSelectionHarness": [()],
    "GhostDetectionHarness": [()],
    "GhostEncounterHarness": [()],
    "GhostWeaponVisualHarness": [()],
    "GroundPlacementHarness": [(), ("--raid165",)],
    "NavigationHarness": [("--airdrop",)],
    "LootProgressHarness": [()],
    "MemberAccessHarness": [()],
    "SpawnContactHarness": [()],
    "AvoidedAreaHarness": [()],
    "AvoidedWayHarness": [()],
    "JumpSightHarness": [()],
}


def main():
    if not shutil.which("dotnet") or not shutil.which("python"):
        print("Put dotnet (.NET 10 SDK) and python (Python 3) on PATH.", file=sys.stderr)
        return 2
    passed = 0
    failed = []
    for name, scenarios in CASES.items():
        project = ROOT / "tests" / name / (name + ".csproj")
        for index, flags in enumerate(scenarios):
            label = " ".join((name, *flags))
            print(f"Running {label}", flush=True)
            cmd = ["dotnet", "run", "--project", str(project), "-c", "Release"]
            if index:
                cmd.append("--no-build")
            result = subprocess.run([*cmd, "--", *flags], cwd=ROOT)
            if result.returncode:
                print(f"Failed: {label}", file=sys.stderr)
                failed.append(label)
                if not index:
                    break  # The later cases run the build of the first.
                continue
            passed += 1
    print(f"Passed {passed} cases across {len(CASES)} harnesses.")
    if failed:
        print("Failed: " + ", ".join(failed), file=sys.stderr)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
