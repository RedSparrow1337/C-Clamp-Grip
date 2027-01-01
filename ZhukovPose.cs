using System;
using BepInEx.Logging;
using UnityEngine;

namespace CClampGrip
{
    internal static class ZhukovPose
    {
        static Vector3 palmPosition;
        public static Quaternion[] Bones { get; private set; }
        public static bool Available => Bones != null;

        public static void Initialize(ManualLogSource log)
        {
            try
            {
                var grip = HandguardReader.Read(Application.streamingAssetsPath);
                var bones = new Quaternion[grip.Rotations.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    var q = grip.Rotations[i];
                    bones[i] = new Quaternion(q.X, q.Y, q.Z, q.W);
                }
                palmPosition = new Vector3(grip.Palm.X, grip.Palm.Y, grip.Palm.Z);
                Bones = bones;
                log.LogInfo("Zhukov-U (FDE) ready: left Common grip, 16 bones.");
            }
            catch (Exception e) { log.LogWarning("Zhukov-U unavailable: " + e); }
        }

        public static bool UseParent(Rig rig)
        {
            var parent = rig.Anchor.parent;
            if (!parent) return false;
            var name = parent.name;
            return name.StartsWith("handguard_ak_magpul_zhukov_u_", StringComparison.OrdinalIgnoreCase) ||
                (name.StartsWith("handguard_", StringComparison.OrdinalIgnoreCase)
                && Quaternion.Angle(parent.rotation, rig.Axes) < 5f);
        }

        public static Vector3 Shift(Rig rig)
        {
            // Preserve the host handguard's length and mounting point along the barrel.
            Vector3 delta = palmPosition - rig.Anchor.localPosition;
            delta.z = 0f;
            return Vector3.ClampMagnitude(delta, .04f);
        }
    }
}
