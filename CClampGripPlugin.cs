using System;
using System.Reflection;
using System.Linq.Expressions;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using UnityEngine;

[assembly: AssemblyVersion(CClampGrip.CClampGripPlugin.PluginVersion + ".0")]

namespace CClampGrip
{
    public enum AimRule { Auto, Iron, Keep }

    public static class PoseMap
    {
        public const string Id = "5447a9cd4bdc2dbd208b4567";
        public const int NativeSlot = 2;
        const string Upper = "handguard_ar15_colt_m4_length_std(Clone)";
        const string Lower = "handguard_ar15_colt_m4_length_std_lower(Clone)";
        public static readonly string[] Names = { "Standard (EFT)", "C-Clamp" };

        public static int Slot(string parent, string type)
        {
            int index = parent == Upper ? 0 : parent == Lower ? 2 : -1;
            if (index < 0) return -1;
            return type == "Common" ? index : type == "Alternative" ? index + 1 : -1;
        }

        public static bool Allowed(string kind)
        {
            return !string.IsNullOrEmpty(kind) && !string.Equals(kind,"pistol",StringComparison.OrdinalIgnoreCase)
                && !string.Equals(kind,"revolver",StringComparison.OrdinalIgnoreCase);
        }

        public static bool AttachmentNode(string name)
        {
            return name.StartsWith("mod_foregrip", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("foregrip_", StringComparison.OrdinalIgnoreCase);
        }

        public static bool HasAttachment(string[] path)
        {
            foreach (var name in path)
                if (AttachmentNode(name)) return true;
            return false;
        }

        static readonly float[] influence = {
            0f, .02f,.04f,.05f, .08f,.16f,.20f, .40f,.60f,.70f,
            .66f,.84f,.90f, .77f,.93f,.98f
        };
        public static float BoneWeight(int i) { return influence[i]; }

        public static bool Handguard(string mesh, string slot)
        {
            return slot == "mod_handguard" || mesh.StartsWith("handguard_", StringComparison.Ordinal)
                || mesh.EndsWith("_handguard(Clone)", StringComparison.Ordinal);
        }

        public static int SelectAnchor(string[] path, int[] commonCounts)
        {
            for (int i = 0; i + 1 < path.Length; i++)
            {
                bool wrapped = false;
                for (int j = i + 1; j < path.Length; j++)
                {
                    if (path[j].StartsWith("mod_foregrip", StringComparison.OrdinalIgnoreCase)) break;
                    if (j + 1 < path.Length && Handguard(path[j], path[j+1]) && commonCounts[j] > 0) break;
                    if (path[j].StartsWith("mod_handguard", StringComparison.OrdinalIgnoreCase)) { wrapped = path[j-1].EndsWith("(Clone)", StringComparison.Ordinal); break; }
                }
                if ((!wrapped && !Handguard(path[i], path[i + 1])) || commonCounts[i] == 0) continue;
                return commonCounts[i] == 1 ? i : -1;
            }
            return -1;
        }

        public static string SelectionKey(string signature)
        {
            string[] parts = signature.Split('_');
            Array.Sort(parts, 1, parts.Length - 1, StringComparer.Ordinal);
            return string.Join("_", parts);
        }

        public static bool Iron(bool align, bool side, bool optic, bool dot, AimRule rule)
        {
            if (side || rule == AimRule.Keep) return false;
            if (rule == AimRule.Iron || align) return true;
            return !optic && !dot;
        }

        public static bool MarkerFallback(bool havePose, bool haveTarget, bool haveReference, bool haveMarker)
        {
            return !havePose && !haveTarget && haveReference && haveMarker;
        }

        public static int Request(int current, bool saved, bool suppress)
        {
            int destination = saved && !suppress ? 1 : 0;
            return destination == current ? -1 : destination;
        }
        public static int Next(int current) { return 1 - current; }
    }

    [BepInPlugin("com.redsparrow.cclampgrip", "C-Clamp Grip", CClampGripPlugin.PluginVersion)]
    public sealed class CClampGripPlugin : BaseUnityPlugin
    {
        public const string PluginVersion = "1.1.0";

        sealed class FieldReader<T, TValue>
        {
            readonly FieldInfo field;
            Func<T, TValue> read;

            public FieldReader(FieldInfo field)
            {
                this.field = field;
                try
                {
                    var target = Expression.Parameter(typeof(T), "target");
                    read = Expression.Lambda<Func<T, TValue>>(Expression.Field(target, field), target).Compile();
                }
                catch (Exception) { read = null; }
            }

            public TValue Get(T target)
            {
                if (read != null)
                {
                    try { return read(target); }
                    catch (MemberAccessException) { read = null; }
                }
                return (TValue)field.GetValue(target);
            }
        }

        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        readonly FieldInfo targetsField = typeof(Player).GetField("_ikTargets", Private);
        readonly FieldInfo gripField = typeof(HandPoser).GetField("_currentGrip", Private);
        FieldReader<Player, Transform[]> readTargets;
        FieldReader<HandPoser, IWeaponGripPose> readGrip;
        ConfigEntry<bool> active, hud, debug;
        ConfigEntry<KeyboardShortcut> cycle;
        ConfigEntry<float> seconds;
        Player.FirearmController owner;
        Transform root;
        HandPoser hand;
        Transform[] targets;
        Rig rig;
        Offsets offsets;
        Transform aimBone;
        int lastMode, lastIndex;
        ConfigEntry<AimRule> aimRule;
        string modelKey, activeSignature;
        float retrySightAt;
        bool adsLogged;
        bool suppressed;
        bool sightWarning;
        string lastAim;
        SlotProfiles profiles;
        ConfigEntry<bool> preferred;
        float nextSync;
        ConfigEntry<bool> experimental;
        Vector3 lastOffset;
        float lastPercent = -1f;
        float lastWidth;
        string PoseName(int index)
        {
            return index == 1 && rig.Hybrid && offsets.Amount > 0f ? "C-Clamp + Grip" : PoseMap.Names[index];
        }
        Blend blend;
        IWeaponGripPose assigned;
        Transform assignedTarget;
        int choice;
        float retry, showUntil;
        string message, reason;
        Func<bool> overrideHand, tacticalSprint;
        FieldInfo stanceField;
        object controller;

        void Awake()
        {
            try
            {
                profiles = new SlotProfiles(Config);
                profiles.Warning = text => Logger.LogWarning(text);
                debug = Config.Bind("General", "Debug Mode", false, "Write detailed events to BepInEx/LogOutput.log. Leave this off during normal play.");
                debug.SettingChanged += delegate { SetLogging(); };
                SetLogging();
                active = Config.Bind("General", "Enabled", true, "Enable C-Clamp Grip and pose switching.");
                cycle = Config.Bind("General", "Next pose", new KeyboardShortcut(KeyCode.F7), "Switch between the standard EFT pose and C-Clamp.");
                seconds = Config.Bind("General", "Seconds", 0.35f, new ConfigDescription("Set how long the transition between poses takes, in seconds.", new AcceptableValueRange<float>(0.1f, 1.5f), new ConfigurationManagerAttributes { Browsable = true, DispName = "Transition Time (s)" }));
                experimental = Config.Bind("General", "Experimental profiles", true, "Allow pose switching on other compatible models.");
                hud = Config.Bind("General", "HUD", true, "Show a brief on-screen notification when the pose changes.");
                if (targetsField == null || targetsField.FieldType != typeof(Transform[]) || gripField == null || gripField.FieldType != typeof(IWeaponGripPose))
                    throw new MissingFieldException("EFT pose fields changed");
                readTargets = new FieldReader<Player, Transform[]>(targetsField);
                readGrip = new FieldReader<HandPoser, IWeaponGripPose>(gripField);
                Logger.LogInfo("C-Clamp Grip " + PluginVersion + " ready");
            }
            catch (Exception ex) { Logger.LogError(ex); enabled = false; }
        }

        void SetLogging()
        {
            profiles.Log = debug.Value ? new Action<string>(text => Logger.LogInfo(text)) : null;
            adsLogged = false;
            lastPercent = -1f;
        }

        void Start()
        {
            PluginInfo plugin;
            if (Chainloader.PluginInfos.TryGetValue("com.fontaine.spt-stance-overhaul", out plugin) && plugin.Instance)
                stanceField = plugin.Instance.GetType().GetField("StanceControllerInstance", BindingFlags.Static | BindingFlags.Public);
        }

        bool StanceBusy()
        {
            if (stanceField == null) return false;
            object current = stanceField.GetValue(null);
            if (current == null) return false;
            if (!ReferenceEquals(current, controller))
            {
                var type = current.GetType();
                overrideHand = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), current, type.GetProperty("IsDoingLeftHandOverride").GetGetMethod());
                tacticalSprint = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), current, type.GetProperty("IsDoingTacSprint").GetGetMethod());
                controller = current;
            }
            return overrideHand() || tacticalSprint();
        }

        void Notice(string text)
        {
            if (!hud.Value && !debug.Value) return;
            message = "CCG  |  " + text;
            showUntil = Time.unscaledTime + 3;
            if (debug.Value) Logger.LogInfo(message);
        }

        void OnGUI()
        {
            if (hud != null && hud.Value && active.Value && Time.unscaledTime < showUntil && message != null)
                GUI.Box(new Rect((Screen.width - 320) / 2f, Screen.height * 0.78f, 320, 28), message);
        }

        void Assign(Transform wrist, IWeaponGripPose grip)
        {
            assignedTarget = wrist;
            assigned = grip;
            targets[0] = wrist;
            hand.SetGrip(grip);
        }

        void Release()
        {
            if (rig != null && blend != null)
            {
                if (targets != null && targets.Length > 0 && ReferenceEquals(targets[0], blend.Target))
                    targets[0] = rig.OriginalTarget ? rig.OriginalTarget : null;
                if (hand && ReferenceEquals(readGrip.Get(hand), blend))
                    hand.SetGrip(rig.OriginalTarget ? rig.Original : null);
                if (blend.Target) Destroy(blend.Target.gameObject);
            }
            rig = null; offsets = null; blend = null; suppressed = false; lastAim = null; targets = null;
            owner = null; hand = null; root = null; aimBone = null; aimRule = null; adsLogged = false;
            assignedTarget = null; assigned = null; choice = 0; preferred = null;
            retry = 0; message = null;
        }

        void SaveSettings(bool force)
        {
            if (profiles == null) return;
            try { profiles.Flush(force); }
            catch (Exception ex) { Logger.LogError(ex); }
        }

        void OnDisable()
        {
            SaveSettings(true);
            Release();
            if (profiles != null) profiles.Sync(null);
        }

        void OnApplicationQuit() { SaveSettings(true); }
        void OnApplicationFocus(bool focused) { if (!focused) SaveSettings(true); }

        void Update()
        {
            SaveSettings(false);
            try { Tick(); }
            catch (Exception ex)
            {
                Logger.LogError(ex);
                Release();
                retry = Time.unscaledTime + 1f;
                nextSync = retry;
            }
            profiles.RefreshMenu();
        }

        bool Reject(string why, bool pressed)
        {
            if (reason != why) Logger.LogWarning(why);
            reason = why;
            retry = Time.unscaledTime + 2;
            if (pressed) Notice(why);
            return false;
        }

        bool Bind(Player p, Player.FirearmController fc, Transform model, HandPoser poser, Transform[] live, bool pressed)
        {
            if (!PoseMap.Allowed(fc.Item.WeapClass)) return Reject("Unsupported model", pressed);
            string id = fc.Item.TemplateId.ToString();
            var original = readGrip.Get(poser);
            var found = Rig.Read(p, model, poser, live[0], original);
            if (found == null) return Reject("Waiting for hand animation " + id, pressed);
            found.Calibrated = id == PoseMap.Id && PoseMap.Slot(found.Anchor.parent.name, "Common") == PoseMap.NativeSlot;
            if (!found.Calibrated && !experimental.Value) return Reject("Experimental profiles are disabled", pressed);
            modelKey = id; activeSignature = SlotProfiles.Signature(fc.Item);
            string key = PoseMap.SelectionKey(activeSignature);
            offsets = profiles.Register(fc.Item, found.Calibrated ? 2f : 0f, key);
            preferred = profiles.Choice(fc.Item, key);
            nextSync = 0;
            owner = fc; root = model; hand = poser; targets = live; rig = found;
            if (debug.Value)
            {
                string section = (found.Hybrid ? "Blend " : "Pose ") + id + " " + found.Anchor.parent.name;
                if (found.Follows && found.Wrist.parent) section += " " + found.Wrist.parent.name;
                Logger.LogInfo(section.Replace("(Clone)", "") + " class=" + fc.Item.WeapClass + " marker=" + rig.Fallback +
                    " follows=" + rig.Follows + " source=" + (rig.Hybrid ? (rig.Follows ? "dual" : "single") : "plain") +
                    " blend=" + (rig.Hybrid ? offsets.Amount : 0f) + " offsets=" + offsets.Current + " saved=" + preferred.Value);
            }
            assigned = original; assignedTarget = live[0];
            reason = null;
            if (!preferred.Value) Notice(PoseName(choice));
            return true;
        }

        void LateUpdate()
        {
            if (rig != null && blend != null && !blend.Moving && choice == 1 && rig.Valid && blend.Target &&
                targets != null && targets.Length > 0 && targets[0] == blend.Target)
                blend.Adjust(offsets.Current, offsets.Amount, offsets.Width);
        }

        bool MainIronAds(Player player, Player.FirearmController fc)
        {
            var pwa = player.ProceduralWeaponAnimation;
            bool aiming = fc.IsAiming || (pwa && pwa.IsAiming);
            if (!aiming) { lastAim = null; adsLogged = false; return false; }
            if (Time.unscaledTime < retrySightAt) return suppressed;
            try
            {
                if (!pwa || pwa.ScopeAimTransforms == null || pwa.ScopeAimTransforms.Count == 0 || pwa.AimIndex < 0)
                    return suppressed;
                var scope = pwa.CurrentScope;
                if (scope == null || !scope.Bone) return suppressed;
                float angle = Mathf.Abs(scope.Rotation);
                if (angle < 0.01f && scope.AlignIfAvailable && pwa.HandsContainer.Weapon)
                {
                    var relative = TransformTools.GetRotationRelativeToParent(pwa.HandsContainer.Weapon, scope.Bone);
                    angle = Mathf.Abs(Mathf.DeltaAngle(180f, relative.eulerAngles.y));
                }
                bool side = angle >= EFTHardSettings.Instance.SCOPE_ROTATION_THRESHOLD && angle <= 90f;
                var mod = scope.Mod == null ? null : scope.Mod.Item;
                var cache = scope.ScopePrefabCache;
                int modeId = cache ? cache.CurrentModeId : -1;
                bool collimator = false, optic = scope.BoneRelatesToOptics;
                if (cache && modeId >= 0 && modeId < cache.ModesCount)
                {
                    var mode = cache.GetScopeModeInfo(modeId);
                    if (mode != null)
                    {
                        collimator = mode.CollimatorSight && mode.CollimatorSight.isActiveAndEnabled;
                        optic |= mode.OpticSight && mode.OpticSight.isActiveAndEnabled && cache.IsOpticBone(scope.Bone);
                    }
                }
                if (aimBone != scope.Bone || lastMode != modeId || lastIndex != pwa.AimIndex || aimRule == null)
                {
                    string key = modelKey + "_" + (mod == null ? "base" : mod.TemplateId.ToString()) + "_" +
                        pwa.AimIndex + "_" + modeId;
                    aimRule = profiles.Sight(key);
                    aimBone = scope.Bone; lastMode = modeId; lastIndex = pwa.AimIndex;
                    adsLogged = false;
                }
                bool alignment = scope.AlignIfAvailable || mod is EFT.InventoryLogic.IronSight;
                bool hide = PoseMap.Iron(alignment, side, optic, collimator, aimRule.Value);
                string kind = side ? "side" : hide ? "iron" : "optic/collimator";
                if (debug.Value && (kind != lastAim || !adsLogged))
                {
                    Logger.LogInfo("ADS " + kind + " bone=" + scope.Bone.name + " angle=" + angle +
                        " mod=" + (mod == null ? "none" : mod.GetType().Name) + " mode=" + modeId +
                        " alignment=" + alignment + " optic=" + optic + " dot=" + collimator + " rule=" + aimRule.Value);
                    lastAim = kind; adsLogged = true;
                }
                return hide;
            }
            catch (Exception ex)
            {
                if (!sightWarning) Logger.LogWarning("ADS read failed: " + ex.Message);
                sightWarning = true;
                retrySightAt = Time.unscaledTime + .25f;
                return suppressed;
            }
        }

        void Tick()
        {
            var world = active.Value && Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var p = world ? world.MainPlayer : null;
            if (!p || !p.IsYourPlayer)
            {
                if (rig != null) Release();
                profiles.Held = null;
                if (!active.Value) profiles.Sync(null);
                else if (Time.unscaledTime >= nextSync)
                {
                    nextSync = Time.unscaledTime + .5f;
                    profiles.SyncMenu();
                }
                controller = null; overrideHand = tacticalSprint = null;
                return;
            }
            var equipment = p.Equipment;
            if (Time.unscaledTime >= nextSync || profiles.Changed(equipment))
            {
                nextSync = Time.unscaledTime + .5f;
                var held = rig != null && owner ? owner.Item : null;
                var signature = held != null ? SlotProfiles.Signature(held) : null;
                if (held != null && activeSignature != signature) Release();
                profiles.Sync(equipment, held, signature);
            }
            var fc = p.FirstPersonPointOfView ? p.HandsController as Player.FirearmController : null;
            profiles.Held = fc ? fc.Item : null;
            var model = fc && p.PlayerBones && p.PlayerBones.WeaponRoot != null ? p.PlayerBones.WeaponRoot.Original : null;
            var poser = model && p.HandPosers != null && p.HandPosers.Length > 0 ? p.HandPosers[0] : null;
            var live = poser ? readTargets.Get(p) : null;
            if (rig != null && (!fc || !poser || owner != fc || model != root || poser != hand || live != targets ||
                live == null || live.Length == 0 || live[0] != assignedTarget || !rig.Valid || (blend != null && !blend.Target) || !ReferenceEquals(readGrip.Get(hand), assigned)))
                Release();
            if (!poser || live == null || live.Length == 0 || fc.Item == null) return;
            bool input = Application.isFocused && !Cursor.visible && Time.timeScale > 0;
            bool next = input && cycle.Value.IsDown();
            if (rig == null)
            {
                if (!next && Time.unscaledTime < retry) return;
                if (fc.IsInLauncherMode() || !Bind(p, fc, model, poser, live, next)) return;
            }
            if ((!rig.Calibrated && !experimental.Value) || fc.IsInLauncherMode()) { Release(); return; }
            bool moving = blend != null && blend.Moving;
            bool verbose = debug.Value;
            if (!next && !moving && choice == 0 && !preferred.Value && !verbose &&
                !fc.IsAiming && !suppressed && lastAim == null &&
                (!p.ProceduralWeaponAnimation || !p.ProceduralWeaponAnimation.IsAiming)) return;
            Vector3 mm = offsets.Current;
            if (verbose && (lastOffset != mm || lastPercent != offsets.Amount || lastWidth != offsets.Width))
            {
                lastOffset = mm; lastPercent = offsets.Amount;
                lastWidth = offsets.Width;
                Logger.LogInfo("Offset mm right/up/forward=" + mm.ToString("F2") + " blend=" + (rig.Hybrid ? lastPercent : 0f) + " width=" + lastWidth);
            }
            if (!moving && choice == 1) blend.Adjust(mm, offsets.Amount, offsets.Width);
            suppressed = MainIronAds(p, fc);
            if (next)
            {
                preferred.Value = !preferred.Value;
                SaveSettings(true);
                if (verbose) Logger.LogInfo("F7 saved " + preferred.Definition.Key + "=" + preferred.Value);
                if (suppressed) Notice(preferred.Value ? "C-Clamp will return after aiming" : "Standard (EFT)");
            }
            int request = PoseMap.Request(choice, preferred.Value, suppressed);
            if (request < 0 && !moving) return;
            if (fc.IsInReloadOperation() || fc.IsInSpawnOperation() || fc.IsInRemoveOperation() ||
                fc.IsInInteraction() || p.IsSprintEnabled || (p.LeftHandInteractionTarget && p.ThirdIkWeight.Value > 0.01f) ||
                StanceBusy() || (!rig.Fallback && hand.GripWeight < 0.85f && !suppressed))
            {
                if (next) Notice("Pose saved. Waiting for the hand to be free.");
                return;
            }
            if (request >= 0)
            {
                int index = request;
                if (verbose) Logger.LogInfo("Pose change: " + (next ? "F7" : suppressed ? "iron ADS" : "restore"));
                if (blend == null) blend = new Blend(rig);
                blend.Begin(ReferenceEquals(assigned,blend), index, suppressed ? Mathf.Min(.16f,seconds.Value) : seconds.Value);
                choice = index;
                Notice("-> " + PoseName(choice));
            }
            bool complete = blend.Advance(Time.deltaTime, mm, offsets.Amount, offsets.Width);
            if (complete && choice == 0) Assign(rig.OriginalTarget, rig.Original);
            else if (!ReferenceEquals(assigned, blend)) Assign(blend.Target, blend);
            if (complete) Notice(PoseName(choice));
        }
    }
}



