from pathlib import Path

root = Path(__file__).resolve().parents[2]


def method(source, signature):
    start = source.index(signature)
    end = source.index('{', start) + 1
    depth = 1
    while depth:
        depth += (source[end] == '{') - (source[end] == '}')
        end += 1
    return source[start:end]


waypoints = (root / 'Orbit/Systems/WaypointSystem.cs').read_text(encoding='utf-8-sig')
selection = [method(waypoints, s) for s in ['    private static bool CanSelectMemberDoorTarget(', '    private static bool HasMemberAccess(']]
sain = (root / 'Orbit/Sain/SainPersonality.cs').read_text(encoding='utf-8-sig')
mapping = [method(sain, s) for s in ['    public static PersonalityArchetype MapBrainToArchetype(', '    private static bool ContainsToken(']]
(Path(__file__).parent / 'Selection.Generated.cs').write_text(
    'using EFT.Interactive;using Orbit.Entities;using Orbit.Helpers;using Orbit.Interop;using Orbit.Navigation;\n'
    'namespace Orbit.Systems { public partial class WaypointSystem {\n' + '\n'.join(selection) + '\n} }\n'
    'namespace Orbit.Sain { public static partial class SainPersonality {\n' + '\n'.join(mapping) + '\n} }\n',
    encoding='utf-8')
print('Prepared actual member door/area selection and personality mapping')
