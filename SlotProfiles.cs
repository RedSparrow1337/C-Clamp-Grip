using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using BepInEx.Configuration;
using EFT.InventoryLogic;
using UnityEngine;

namespace CClampGrip
{
    internal sealed class ConfigurationManagerAttributes
    {
        public bool? Browsable = false;
        public bool? ShowRangeAsPercent = false;
        public string DispName;
        public int? Order;
        public bool? HideDefaultButton;
        public bool? HideSettingName;
        public Action<ConfigEntryBase> CustomDrawer;
    }

    internal sealed class Offsets
    {
        public readonly ConfigEntry<float>[] Values;
        readonly ConfigEntry<bool> pendingHeight;
        public float Amount { get { return Values[3].Value; } }
        public float Width { get { return Values[4].Value; } }
        public Vector3 Current { get { return new Vector3(Values[1].Value, Values[0].Value, Values[2].Value); } }

        public Offsets(ConfigFile store, string section, float initial, bool beforeDraw = false)
        {
            if (section.StartsWith("Build ", StringComparison.Ordinal))
                pendingHeight = store.Bind(section, "Pending height", beforeDraw, "Awaiting the first model calibration");
            if (section.StartsWith("Pose ", StringComparison.Ordinal))
            {
                initial = store.Bind(section, "Height mm", initial, "Legacy").Value +
                          store.Bind(section, "Vertical mm", 0f, "Legacy").Value;
            }
            Values = new [] {
                store.Bind(section, "Up mm", initial, "Up"),
                store.Bind(section, "Right mm", 0f, "Right"),
                store.Bind(section, "Forward mm", 0f, "Forward"),
                store.Bind(section, "Grip Blend", 100f, new ConfigDescription(
                    "Combined pose strength", new AcceptableValueRange<float>(0f,100f))),
                store.Bind(section, "Grip Width", 0f, new ConfigDescription(
                    "Finger curl adjustment", new AcceptableValueRange<float>(-100f,100f)))
            };
        }

        public bool SetInitialHeight(float initial)
        {
            if (pendingHeight == null || !pendingHeight.Value) return false;
            Values[0].Value = initial;
            pendingHeight.Value = false;
            return true;
        }
    }

    internal sealed class SlotProfiles
    {
        readonly ConfigFile store, ui;
        bool saveProfile, saveUi;
        float saveAt, saveLimit;
        readonly string[] signatures = new string[3];
        readonly EquipmentSlot[] slots = { EquipmentSlot.FirstPrimaryWeapon, EquipmentSlot.SecondPrimaryWeapon, EquipmentSlot.Holster };
        readonly string[] labels = { "Slot 1", "Slot 2", "Holster" };
        const int Stride = 5;
        readonly string[] axes = { "Height (mm)", "Left / Right (mm)", "Back / Forward (mm)", "Grip Blend", "Grip Width" };
        readonly ConfigEntry<float>[] controls = new ConfigEntry<float>[Stride*3];
        readonly ConfigurationManagerAttributes[] tags = new ConfigurationManagerAttributes[Stride*3];
        readonly ConfigurationManagerAttributes[] headers = new ConfigurationManagerAttributes[3];
        public Weapon Held { private get; set; }
        readonly ConfigEntry<GripStyle>[] selectors = new ConfigEntry<GripStyle>[3];
        readonly ConfigurationManagerAttributes[] selectorTags = new ConfigurationManagerAttributes[3];
        readonly Offsets[] values = new Offsets[3];
        readonly Dictionary<string, Offsets> known = new Dictionary<string, Offsets>();
        readonly Dictionary<string, string> legacyKeys = new Dictionary<string, string>();
        readonly Weapon[] items = new Weapon[3];
        readonly string[] keys = new string[3];
        public Action<string> Log;
        public Action<string> Warning;
        Func<bool> displaying;
        Action refreshStock;
        readonly ConfigEntry<AimRule> sightControl;
        ConfigEntry<AimRule> currentSight;
        bool syncing;
        bool dirty;
        bool resync;

        public SlotProfiles(ConfigFile ui, Action<string> log = null)
        {
            this.ui = ui;
            ui.SaveOnConfigSet = false;
            Log = log;
            string path = Path.Combine(BepInEx.Paths.ConfigPath, "com.redsparrow.cclampgrip.profiles.cfg");
            store = new ConfigFile(path, false);
            store.SaveOnConfigSet = false;
            store.SettingChanged += delegate { QueueSave(true); };
            if (File.Exists(path))
            {
                bool models = false;
                foreach (string line in File.ReadLines(path))
                {
                    string text = line.Trim();
                    if (text.StartsWith("[", StringComparison.Ordinal)) models = text == "[Models]";
                    if (!models || text.StartsWith("#", StringComparison.Ordinal)) continue;
                    int split = text.IndexOf('=');
                    if (split <= 0 || text.Substring(split+1).Trim().Length == 0) continue;
                    string raw = text.Substring(0,split).Trim();
                    string key = PoseMap.SelectionKey(raw);
                    if (raw != key) legacyKeys[key] = raw;
                }
            }
            sightControl = ui.Bind("General", "Last sight", AimRule.Auto,
                "Applies only when Keep pose while aiming is off. Auto detects the sight type. Iron temporarily restores the standard pose while aiming. Keep retains the selected pose. Canted sights always retain it.");
            sightControl.SettingChanged += delegate { if (!syncing && currentSight != null) currentSight.Value = sightControl.Value; };
            for (int i=0; i<slots.Length; i++)
            {
                int slot = i;
                headers[i] = new ConfigurationManagerAttributes {
                    Order = 100, HideDefaultButton = true, HideSettingName = true,
                    CustomDrawer = delegate { DrawTitle(slot); }
                };
                ui.Bind(labels[i], "Model", "", new ConfigDescription(
                    "Shows the item in this slot. The item you are holding is marked In Hands.", null, headers[i]));
                selectorTags[i] = new ConfigurationManagerAttributes { Order = 90 };
                selectors[i] = ui.Bind(labels[i], "Hand pose", GripStyle.Standard, new ConfigDescription(
                    "Standard EFT, C-Clamp or Magpul Zhukov-U (FDE). F7 cycles these poses in raid. Adjustments are saved separately for each custom pose.",
                    null, selectorTags[i]));
                selectors[i].SettingChanged += delegate { SelectPose(slot); };
            }
            for (int i=0; i<controls.Length; i++)
            {
                int index = i;
                int axis = i % Stride;
                bool blend = axis == 3;
                float limit = axis >= 2 ? 100f : 50f;
                tags[i] = new ConfigurationManagerAttributes();
                controls[i] = ui.Bind(labels[i/Stride], axes[axis], blend ? 100f : 0f,
                    new ConfigDescription(blend ? "At 0%, the hand uses the selected pose. At 100%, it uses the full blended pose. The setting is saved even if the model has no separate grip animation."
                    : axis == 4 ? "Adjust finger curl in the selected pose. Negative values narrow the pose, positive values widen it. Zero keeps the original pose."
                    : "Adjust the hand position in model space. Positive values move the hand up, right or forward.",
                    new AcceptableValueRange<float>(blend ? 0f : -limit,limit), tags[i]));
                controls[i].SettingChanged += delegate { Edited(index); };
            }
            ui.SettingChanged += delegate { if (!syncing) QueueSave(false); };
            QueueSave(false);
        }

        void QueueSave(bool profile)
        {
            float now = Time.unscaledTime;
            if (!saveProfile && !saveUi) saveLimit = now + 1f;
            saveAt = Math.Min(now + .3f, saveLimit);
            if (profile) saveProfile = true;
            else saveUi = true;
        }

        public void Flush(bool force)
        {
            if ((!saveProfile && !saveUi) || (!force && Time.unscaledTime < saveAt)) return;
            saveAt = saveLimit = Time.unscaledTime + 2f;
            if (saveProfile) { store.Save(); saveProfile = false; }
            if (saveUi) { ui.Save(); saveUi = false; }
        }

        public ConfigEntry<AimRule> Sight(string key)
        {
            currentSight = store.Bind("AimRules", key, AimRule.Auto, "ADS override");
            syncing = true;
            try { sightControl.Value = currentSight.Value; }
            finally { syncing = false; }
            return currentSight;
        }

        public static string Signature(Weapon item)
        {
            string key = item.TemplateId.ToString();
            foreach (var slot in item.AllSlots)
            {
                if (slot.ID == null || (!slot.ID.StartsWith("mod_handguard", StringComparison.OrdinalIgnoreCase) &&
                    !slot.ID.StartsWith("mod_foregrip", StringComparison.OrdinalIgnoreCase))) continue;
                var part = slot.ContainedItem;
                if (part != null) key += "_" + part.TemplateId;
            }
            return key;
        }

        public ConfigEntry<GripStyle> Choice(Weapon item, string key)
        {
            if (store.TryGetEntry<GripStyle>("PoseByBuild", key, out var existing)) return existing;
            QueueSave(true);
            var entry = PoseMap.BindChoice(store, item.Id, key);
            entry.SettingChanged += delegate { resync = true; };
            return entry;
        }

        void SelectPose(int slot)
        {
            if (syncing || keys[slot] == null) return;
            var item = ItemAt(lastEquipment, slots[slot]);
            if (item != null && Native.Same(item, items[slot]) && Matches(slot, item))
                Choice(item, keys[slot]).Value = selectors[slot].Value;
            resync = true;
        }

        Offsets Lookup(string key)
        {
            Offsets result;
            if (known.TryGetValue(key, out result)) return result;
            var link = store.Bind("Models", key, "", "Pose profile");
            string legacy;
            if (link.Value.Length == 0 && legacyKeys.TryGetValue(key, out legacy))
                link.Value = store.Bind("Models", legacy, "", "Pose profile").Value;
            if (link.Value.Length == 0) return known[key] = null;
            return known[key] = new Offsets(store, link.Value, 0f);
        }

        Offsets Create(string key, float initial, bool beforeDraw = false)
        {
            string section = "Build " + key;
            var profile = new Offsets(store, section, initial, beforeDraw);
            store.Bind("Models", key, "", "Pose profile").Value = section;
            return known[key] = profile;
        }

        public Offsets Register(string build, GripStyle style, bool calibrated)
        {
            string key = PoseMap.OffsetKey(build, style);
            float initial = calibrated && style != GripStyle.ZhukovU ? 2f : 0f;
            var result = Lookup(key) ?? Create(key, initial);
            if (result.SetInitialHeight(initial)) resync = true;
            return result;
        }

        InventoryEquipment lastEquipment;
        static Weapon ItemAt(InventoryEquipment equipment, EquipmentSlot slot)
        {
            var container = equipment == null ? null : equipment.GetSlot(slot);
            return container == null ? null : container.ContainedItem?.TryCast<Weapon>();
        }

        // A full inventory scan crosses the IL2CPP boundary. Poll twice per second
        // unless the equipment object or a setting changed in the meantime.
        public bool Changed(InventoryEquipment equipment) =>
            resync || !Native.Same(equipment, lastEquipment);

        static string Title(Weapon item)
        {
            string name = item.ShortName;
            if (!string.IsNullOrEmpty(name))
            {
                string localized = EFT.LocalizationExtensions.Localized(name, null);
                if (!string.IsNullOrEmpty(localized)) return localized;
            }
            return item.TemplateId.ToString();
        }

        void DrawTitle(int slot)
        {
            var item = ItemAt(lastEquipment, slots[slot]);
            if (item == null || !PoseMap.Allowed(item.WeapClass)) { GUILayout.Label("—"); return; }
            bool held = Held != null && (Native.Same(Held, item) || Held.Id == item.Id);
            GUILayout.Label(Title(item) + (held ? "  •  In Hands" : ""));
        }

        public void SyncMenu()
        {
            var context = EFT.UI.ItemUiContext.Instance;
            var session = context ? context.ClientSession : null;
            var profile = session == null ? null : session.Profile;
            Sync(profile == null || profile.Inventory == null ? null : profile.Inventory.Equipment);
        }

        public void Sync(InventoryEquipment equipment, Weapon active = null, string activeSignature = null)
        {
            if (equipment == null && lastEquipment == null && !resync) { RefreshMenu(); return; }
            lastEquipment = equipment;
            if (equipment == null) Held = null;
            for (int i=0; i<slots.Length; i++)
            {
                var item = ItemAt(equipment, slots[i]);
                string raw = item == null || !PoseMap.Allowed(item.WeapClass) ? null :
                    (Native.Same(item, active) && activeSignature != null ? activeSignature : Signature(item));
                string key = raw == null ? null : (raw == signatures[i] ? keys[i] : PoseMap.SelectionKey(raw));
                var style = key == null ? GripStyle.Standard : Choice(item, key).Value;
                var value = key == null ? null : Lookup(PoseMap.OffsetKey(key, style));
                signatures[i] = raw;
                if (!resync && Native.Same(items[i], item) && keys[i] == key && values[i] == value && selectors[i].Value == style) continue;
                if (headers[i].Browsable != (key != null)) dirty = true;
                selectorTags[i].Browsable = headers[i].Browsable = key != null;
                syncing = true;
                try
                {
                    selectors[i].Value = style;
                    for (int axis=0; axis<Stride; axis++)
                    {
                        int index = i*Stride+axis;
                        tags[index].Browsable = key != null;
                        tags[index].DispName = axes[axis];
                        controls[index].Value = value != null ? value.Values[axis].Value :
                            (key != null && axis == 3 ? 100f : 0f);
                    }
                    items[i] = item;
                    keys[i] = key;
                    values[i] = value;
                    if (Log != null) Log(labels[i] + (key == null ? "" : " — " + Title(item)) + " build=" + (key ?? "none") +
                        (value == null ? "" : " right/up/forward=" + value.Current + " blend=" + value.Amount + " width=" + value.Width));
                }
                finally { syncing = false; }
            }
            resync = false;
            if (equipment == null) Flush(true);
            RefreshMenu();
        }

        static bool RefreshBetterMenu()
        {
            PluginInfo plugin;
            if (!IL2CPPChainloader.Instance.Plugins.TryGetValue("com.mybutthasarash.betterbepinex", out plugin) || plugin.Instance == null) return false;
            var type = plugin.Instance.GetType();
            const BindingFlags access = BindingFlags.NonPublic | BindingFlags.Public;
            var active = type.GetProperty("Active", access | BindingFlags.Static);
            var rebuild = type.GetMethod("RebuildModel", access | BindingFlags.Instance, null, Type.EmptyTypes, null);
            if (active == null || rebuild == null || !(bool)active.GetValue(null, null)) return false;
            rebuild.Invoke(plugin.Instance, null);
            return true;
        }

        public void RefreshMenu()
        {
            if (!dirty) return;
            try
            {
                if (displaying == null)
                {
                    PluginInfo manager;
                    if (!IL2CPPChainloader.Instance.Plugins.TryGetValue("com.bepis.bepinex.configurationmanager", out manager) || manager.Instance == null)
                    {
                        dirty = false;
                        return;
                    }
                    var type = manager.Instance.GetType();
                    refreshStock = (Action)Delegate.CreateDelegate(typeof(Action), manager.Instance, type.GetMethod("BuildSettingList", Type.EmptyTypes));
                    displaying = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), manager.Instance, type.GetProperty("DisplayingWindow").GetGetMethod());
                }
                if (!displaying()) return;
                dirty = false;
                if (!RefreshBetterMenu()) refreshStock();
            }
            catch (Exception ex)
            {
                dirty = false;
                if (Warning != null) Warning("F12 refresh failed: " + ex.GetBaseException().Message);
            }
        }

        void Edited(int index)
        {
            int slot = index / Stride;
            int axis = index % Stride;
            string key = keys[slot];
            if (syncing || key == null) return;
            var item = ItemAt(lastEquipment, slots[slot]);
            if (!Native.Same(item, items[slot]) || item == null || !Matches(slot, item))
            {
                resync = true;
                return;
            }
            var style = selectors[slot].Value;
            var offsetKey = PoseMap.OffsetKey(key, style);
            var profile = Lookup(offsetKey) ?? Create(offsetKey, 0f, true);
            syncing = true;
            try
            {
                float setting = controls[index].Value;
                if (axis != 0 || !profile.SetInitialHeight(setting)) profile.Values[axis].Value = setting;
                for (int i=0; i<values.Length; i++)
                    if (keys[i] == key && selectors[i].Value == style)
                    {
                        values[i] = profile;
                        controls[i*Stride+axis].Value = setting;
                    }
            }
            finally { syncing = false; }
        }

        bool Matches(int slot, Weapon item)
        {
            var raw = Signature(item);
            return raw == signatures[slot] || PoseMap.SelectionKey(raw) == keys[slot];
        }
    }
}

