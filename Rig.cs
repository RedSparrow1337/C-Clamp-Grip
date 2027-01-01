using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using EFT;
using UnityEngine;

namespace CClampGrip
{
    internal sealed class Rig
    {
        public Transform Anchor, OriginalTarget, Wrist, Frame;
        public IWeaponGripPose Original;
        public bool Calibrated, Fallback, Hybrid;
        Il2CppReferenceArray<Transform> animated;
        public bool Follows { get { return OriginalTarget && OriginalTarget != Anchor; } }
        public bool Valid
        {
            get
            {
                return Anchor && Wrist && Frame && Anchor.gameObject.activeInHierarchy &&
                    Wrist.gameObject.activeInHierarchy && (Fallback || OriginalTarget);
            }
        }

        public Quaternion Finger(int i)
        {
            if (animated != null) return animated[i] ? animated[i].localRotation : Quaternion.identity;
            return Original[i];
        }

        static Transform First(Il2CppReferenceArray<Transform> a)
        {
            return a == null || a.Length == 0 ? null : a[0];
        }

        static Transform Select(Transform root, GripPose native, out bool hybrid)
        {
            var list = root.GetComponentsInChildren<GripPose>(true);
            int depth = 1;
            for (var n = native.transform.parent; n && n != root; n = n.parent) depth++;
            var path = new string[depth];
            var counts = new int[depth];
            var matches = new Transform[depth];
            Transform node = native.transform.parent;
            for (int i = 0; i < depth; i++, node = node.parent)
            {
                path[i] = node.name;
                foreach (var pose in list)
                {
                    if (!pose || pose.Hand != GripPose.EHand.Left || pose.GripType != GripPose.EGripType.Common ||
                        !pose.gameObject.activeInHierarchy || pose.transform.parent != node) continue;
                    counts[i]++;
                    matches[i] = pose.transform;
                }
            }
            int selected = PoseMap.SelectAnchor(path, counts);
            hybrid = PoseMap.HasAttachment(path);
            return selected < 0 ? native.transform : matches[selected];
        }

        public static Rig Read(Player player, Transform model, HandPoser hand, Transform target, IWeaponGripPose original)
        {
            var r = new Rig { OriginalTarget = target, Original = original };
            var pose = original?.TryCast<GripPose>();
            if (target)
            {
                if (!pose || pose.transform != target || !target.parent || !target.IsChildOf(model) ||
                    pose.Hand != GripPose.EHand.Left || pose.GripType == GripPose.EGripType.UnderbarrelWeapon) return null;
                r.Anchor = Select(model, pose, out r.Hybrid);
                r.Wrist = target;
            }
            else
            {

                r.Anchor = First(player._gripReferences);
                r.Wrist = First(player._markers);
                if (!PoseMap.MarkerFallback(original != null, target, r.Anchor, r.Wrist) || !r.Anchor.parent || !r.Anchor.IsChildOf(model)) return null;
                r.Fallback = true;
            }
            bool usable = pose && pose.IsCached && pose.Fingers != null && pose.Fingers.Length >= 16;
            if (!usable && pose && !pose.IsCached && pose.FingerTransforms != null && pose.FingerTransforms.Length >= 16)
            {
                usable = true;
                for (int i=0; i<16; i++) if (!pose.FingerTransforms[i]) usable = false;
            }
            if (!usable)
            {
                r.animated = hand._firstPersonPalm;
                if (r.animated == null || r.animated.Length < 16) return null;
            }
            for (var t = r.Anchor.parent; t && t != model; t = t.parent)
                if (t.name == "weapon") { r.Frame = t; break; }
            if (!r.Frame) r.Frame = model.Find("Weapon_root_anim/weapon");
            if (!r.Frame) r.Frame = model;
            return r.Valid ? r : null;
        }

        static readonly Quaternion axisRotation = Quaternion.Euler(90f,0f,0f);
        public Quaternion Axes { get { return Frame.rotation * axisRotation; } }
    }

    internal sealed class Blend
    {
        readonly Il2CppStructArray<Quaternion> fingers = new Il2CppStructArray<Quaternion>(16);
        public readonly GripPose Pose;
        Quaternion[] bones;
        Transform poseFrame;
        readonly Quaternion[] start = new Quaternion[16];
        readonly Quaternion[] sources;
        readonly Rig rig;
        Vector3 goal;
        public readonly Transform Target;
        public bool Moving { get; private set; }
        bool custom;
        Vector3 from;
        Quaternion rotation;
        float elapsed, duration;
        bool adjusted;
        float previousAmount = -1f;
        float currentWidth;
        Quaternion thumbCurl, baseCurl, middleCurl, tipCurl;
        Vector3 previousTrim, previousDelta;
        Quaternion previousAxes, previousWrist, previousCorrection;
        public Blend(Rig rig)
        {
            this.rig = rig;
            if (rig.Hybrid) sources = new Quaternion[16];
            // Keep the native pose inactive so Awake never rebuilds its finger cache
            // and EFT cannot select it as an additional active handguard grip.
            var obj = new GameObject("CCG.LeftHand");
            obj.SetActive(false);
            Target = obj.transform;
            Target.SetParent(rig.Anchor, false);
            try
            {
                Pose = obj.AddComponent(typeof(GripPose)).Cast<GripPose>();
                Pose.Hand = GripPose.EHand.Left;
                Pose.GripType = GripPose.EGripType.Common;
                Pose.Fingers = fingers;
                Pose._cached = true;
            }
            catch
            {
                UnityEngine.Object.Destroy(obj);
                throw;
            }
        }

        void SetDestination(int index)
        {
            custom = index != 0;
            if (!custom) return;
            bool zhukov = index == (int)GripStyle.ZhukovU;
            bones = zhukov ? ZhukovPose.Bones : CapturedPose.Bones;
            var relative = Quaternion.Inverse(rig.Axes) * rig.Anchor.rotation;
            poseFrame = zhukov && ZhukovPose.UseParent(rig) ? rig.Anchor.parent : null;
            Vector3 shift = zhukov ? (poseFrame ? ZhukovPose.Shift(rig) : Vector3.zero)
                : CapturedPose.BaseWrist * CapturedPose.Offset;
            float fraction = zhukov || rig.Calibrated ? 1f : Mathf.Clamp01(Quaternion.Angle(relative, bones[0]) /
                Mathf.Max(.001f, Quaternion.Angle(CapturedPose.BaseWrist, bones[0])));
            if (!rig.Calibrated) shift.z = 0;
            goal = shift * fraction;
        }

        public void Begin(bool alreadyBlending, int index, float seconds)
        {
            adjusted = false;
            Transform wrist = alreadyBlending ? Target : rig.Wrist;
            from = rig.Anchor.InverseTransformPoint(wrist.position);
            rotation = Quaternion.Inverse(rig.Anchor.rotation) * wrist.rotation;
            for (int i=0; i<start.Length; i++) start[i] = alreadyBlending ? fingers[i] : rig.Finger(i);
            SetDestination(index);
            Moving = true;
            elapsed = 0;
            duration = seconds;
        }

        void Destination(Vector3 mm, float amount, Quaternion axes, Vector3 delta, Quaternion wrist,
            out Vector3 position, out Quaternion orientation)
        {
            Vector3 offset = goal;
            orientation = axes * bones[0];
            if (rig.Follows) offset.z = Vector3.Dot(delta, axes * Vector3.forward);
            if (amount > 0f)
            {
                var gap = Quaternion.Inverse(axes) * delta - offset;
                gap.z = 0f;
                offset += Vector3.ClampMagnitude(gap * .27f, .019f) * amount;
                var angle = Quaternion.Angle(orientation, wrist);
                float weight = Mathf.Min(.36f, 16f / Mathf.Max(angle, .001f));
                orientation = Quaternion.Slerp(orientation, wrist, amount * weight);
            }
            position = rig.Anchor.InverseTransformVector(axes * (offset + mm * .001f));
        }

        void SetWidth(float width)
        {
            currentWidth = width;
            if (width == 0f) return;
            float amount = -width * .01f;
            thumbCurl = Quaternion.AngleAxis(48f * amount, Vector3.forward);
            baseCurl = Quaternion.AngleAxis(60f * amount, Vector3.forward);
            middleCurl = Quaternion.AngleAxis(144f * amount, Vector3.forward);
            tipCurl = Quaternion.AngleAxis(72f * amount, Vector3.forward);
        }

        Quaternion CombinedBone(int i, float amount, Quaternion thumbCorrection, bool reuse)
        {
            Quaternion q = bones[i];
            if (i == 0) return q;
            if (amount > 0f)
            {
                var source = rig.Finger(i);
                if (reuse && sources[i].Equals(source) && (i != 1 || previousCorrection.Equals(thumbCorrection)))
                    return fingers[i];
                sources[i] = source;
                if (i == 1) q = thumbCorrection * q;
                q = Quaternion.Slerp(q, source, amount * PoseMap.BoneWeight(i));
            }
            if (currentWidth == 0f || i == 1) return q;
            if (i < 4) return q * thumbCurl;
            return q * (i % 3 == 1 ? baseCurl : i % 3 == 2 ? middleCurl : tipCurl);
        }

        void Apply(float t, Vector3 mm, float percent, float width, bool settled)
        {
            var anchor = rig.Anchor;
            float amount = custom && rig.Hybrid ? Mathf.Clamp01(percent * .01f) : 0f;
            var axes = custom ? (poseFrame ? poseFrame.rotation : rig.Axes) : Quaternion.identity;
            var delta = custom && rig.Follows ? rig.Wrist.position - anchor.position : default(Vector3);
            var wrist = amount > 0f ? rig.Wrist.rotation : Quaternion.identity;
            bool widthChanged = currentWidth != width;
            if (widthChanged) SetWidth(width);
            bool reuse = settled && adjusted && previousAmount == amount && !widthChanged;
            if (reuse && !Target.hasChanged && previousTrim.Equals(mm) && previousDelta.Equals(delta) &&
                previousAxes.Equals(axes) && previousWrist.Equals(wrist))
            {
                if (amount > 0f)
                    for (int i=1; i<fingers.Length; i++)
                        fingers[i] = CombinedBone(i, amount, previousCorrection, true);
                return;
            }
            Vector3 position;
            Quaternion endRotation;
            if (custom) Destination(mm, amount, axes, delta, wrist, out position, out endRotation);
            else
            {
                position = anchor.InverseTransformPoint(rig.Wrist.position);
                endRotation = rig.Wrist.rotation;
            }
            if (settled)
            {
                Target.localPosition = position;
                Target.rotation = endRotation;
                Target.hasChanged = false;
                previousTrim = mm;
                previousDelta = delta;
                previousAxes = axes;
                previousWrist = wrist;
                previousAmount = amount;
                adjusted = true;
                if (!rig.Hybrid && !widthChanged) return;
            }
            else
            {
                Target.localPosition = Vector3.Lerp(from, position, t);
                Target.localRotation = Quaternion.Slerp(rotation, Quaternion.Inverse(anchor.rotation) * endRotation, t);
            }
            Quaternion correction = amount > 0f
                ? Quaternion.Slerp(Quaternion.identity, Quaternion.Inverse(endRotation) * axes * bones[0], .7f)
                : Quaternion.identity;
            for (int i=0; i<fingers.Length; i++)
            {
                var end = custom ? CombinedBone(i, amount, correction, reuse) : rig.Finger(i);
                fingers[i] = settled ? end : Quaternion.Slerp(start[i], end, t);
            }
            previousCorrection = correction;
        }

        public void Adjust(Vector3 mm, float percent, float width = 0f)
        {
            Apply(1f, mm, percent, width, true);
        }

        public bool Advance(float dt, Vector3 mm, float percent, float width = 0f)
        {
            elapsed += dt;
            Apply(Mathf.SmoothStep(0f, 1f, elapsed / duration), mm, percent, width, false);
            Moving = elapsed < duration;
            return !Moving;
        }
    }
}
