"""Check the grip hierarchy of the installed SPT client. Requires UnityPy."""
import math, struct, hashlib, sys
from pathlib import Path
import UnityPy

root = Path(sys.argv[1] if len(sys.argv)>1 else r"D:\SPT5")
path = 'assets/content/items/mods/handguards/handguard_ak_magpul_zhukov_u_fde'
env = UnityPy.load(str(root / 'EscapeFromTarkov_Data/StreamingAssets/Windows' / (path + '.bundle')))
assert path + '.prefab' in [name.lower() for name in env.container]
transforms = [o.read() for o in env.objects if o.type.name == 'Transform']
palm, = [t for t in transforms if t.m_GameObject.read().m_Name == 'Base HumanLPalm']
grip, = [o for o in env.objects if o.type.name == 'MonoBehaviour'
         and o.read(check_read=False).m_GameObject.path_id == palm.m_GameObject.path_id]
assert grip.read(check_read=False).m_Script.read().m_ClassName == 'GripPose'
assert grip.get_raw_data()[36:44] == bytes(8), 'Expected Hand.Left and GripType.Common'
joints = [palm]
for digit in range(1, 6):
    joint = palm
    for segment in range(1, 4):
        name = f'Base HumanLDigit{digit}{segment}'
        joint, = [c.read() for c in joint.m_Children if c.read().m_GameObject.read().m_Name in (name, name + ' 1')]
        joints.append(joint)
assert len(joints) == 16
pos = palm.m_LocalPosition
data = struct.pack("<3f", pos.x, pos.y, pos.z)
for joint in joints:
    q = joint.m_LocalRotation
    data += struct.pack("<4f", q.x, q.y, q.z, q.w)
    assert math.isclose(sum(v*v for v in (q.x, q.y, q.z, q.w)), 1.0, abs_tol=0.0001)
print("Zhukov-U FDE: left Common grip, palm and 15 finger segments verified.")

print("Pose digest:", hashlib.sha256(data).hexdigest().upper())
