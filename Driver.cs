using System;
using UnityEngine;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.InteropTypes;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Checks")]

namespace CClampGrip
{
    [BepInPlugin("com.redsparrow.cclampgrip", "C-Clamp Grip", PluginVersion)]
    public sealed class CClampGripPlugin : BasePlugin
    {
        public const string PluginVersion = "2.0.0";
        internal static GripController Controller;
        public override void Load()
        {
            Controller = new GripController(Config, Log);
            AddComponent<GripDriver>();
            Log.LogInfo("C-Clamp Grip " + PluginVersion + " loaded for SPT 5.0.1");
        }
    }

    public sealed class GripDriver : MonoBehaviour
    {
        public GripDriver(IntPtr ptr) : base(ptr) { }
        void Start() => CClampGripPlugin.Controller.Start();
        void Update() => CClampGripPlugin.Controller.Update();
        void LateUpdate() => CClampGripPlugin.Controller.LateUpdate();
        void OnGUI() => CClampGripPlugin.Controller.OnGUI();
        void OnDisable() => CClampGripPlugin.Controller.OnDisable();
        void OnApplicationQuit() => CClampGripPlugin.Controller.OnApplicationQuit();
        void OnApplicationFocus(bool focused) => CClampGripPlugin.Controller.OnApplicationFocus(focused);
    }

    internal static class Native
    {
        public static bool Same(IIl2CppObjectBase a, IIl2CppObjectBase b) =>
            ReferenceEquals(a, b) || (a != null && b != null && a.Pointer == b.Pointer);
    }
}
