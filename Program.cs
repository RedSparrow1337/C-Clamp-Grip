using System;
using System.IO;
using BepInEx.Configuration;
using CClampGrip;
using static CClampGrip.GripStyle;

int checks = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    checks++;
}

var game = args.Length == 0 ? @"D:\SPT5" : args[0];
var pose = HandguardReader.Read(Path.Combine(game, "EscapeFromTarkov_Data", "StreamingAssets"));
Check(pose.Rotations.Length == 16, "Zhukov-U left hand");
using (var data = new MemoryStream())
{
    using var writer = new BinaryWriter(data);
    writer.Write(pose.Palm.X);
    writer.Write(pose.Palm.Y);
    writer.Write(pose.Palm.Z);
    foreach (var q in pose.Rotations)
    {
        Check(Math.Abs(q.LengthSquared() - 1f) < .001f, "valid rotation");
        writer.Write(q.X); writer.Write(q.Y); writer.Write(q.Z); writer.Write(q.W);
    }
    Console.WriteLine("Pose digest: " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data.ToArray())));
}
foreach (var style in new[] { CClamp, ZhukovU })
    foreach (var rule in Enum.GetValues<AimRule>())
        foreach (bool align in new[] { true, false })
        {
            bool iron = PoseMap.Iron(align, false, false, false, rule);
            bool hide = PoseMap.SuppressForAim(true, iron);
            Check(PoseMap.Request((int)style, style, hide) == -1, "retain on iron ADS");
            Check(PoseMap.Request(0, style, hide) == (int)style, "switch while aiming");
            Check(PoseMap.SuppressForAim(false, iron) == iron, "opt-in legacy rule");
        }
Check(PoseMap.Next(Standard) == CClamp, "first");
Check(PoseMap.Next(CClamp) == ZhukovU, "second");
Check(PoseMap.Next(ZhukovU) == Standard, "reset");
foreach (GripStyle saved in Enum.GetValues<GripStyle>())
    foreach (GripStyle current in Enum.GetValues<GripStyle>())
        foreach (bool aiming in new[] {true, false})
        {
            var target = aiming ? Standard : saved;
            Check(PoseMap.Request((int)current, saved, aiming) ==
                (target == current ? -1 : (int)target), "switch or ADS restore");
        }
Check(PoseMap.Iron(true, false, false, false, AimRule.Auto), "iron sights");
Check(!PoseMap.Iron(false, false, true, false, AimRule.Auto), "optic");
Check(!PoseMap.Iron(true, true, false, false, AimRule.Iron), "canted");
Check(!PoseMap.Iron(true, false, false, false, AimRule.Keep), "keep");
Check(!PoseMap.Allowed("pistol") && !PoseMap.Allowed("revolver"), "excluded classes");
Check(PoseMap.SelectAnchor(new[]{"foregrip_x","mod_foregrip","handguard_x","mod_handguard"},new[]{1,0,1,0}) == 2, "foregrip");
string key = PoseMap.SelectionKey("ak_zhukov_grip");
Check(key == PoseMap.SelectionKey("ak_grip_zhukov"), "same build");
string path = Path.Combine(Path.GetTempPath(), "CCG-test-" + Guid.NewGuid() + ".cfg");
try
{
    var store = new ConfigFile(path, false);
    store.Bind("GripByBuild", key, true, "legacy");
    store.Save();
    store = new ConfigFile(path, false);
    var choice = PoseMap.BindChoice(store, "weapon1", key);
    Check(choice.Value == CClamp, "legacy");
    choice.Value = PoseMap.Next(choice.Value);
    var first = PoseMap.OffsetKey(key, CClamp);
    var second = PoseMap.OffsetKey(key, ZhukovU);
    Check(first != second && first == key, "independent trim keys");
    store.Bind("Build " + first, "Up mm", 0f, "").Value = 2f;
    store.Bind("Build " + second, "Up mm", 0f, "").Value = -4f;
    store.Save();
    var reload = new ConfigFile(path, false);
    Check(PoseMap.BindChoice(reload, "weapon2", key).Value == ZhukovU, "persist");
    Check(PoseMap.BindChoice(reload, "weapon3", "ak_other").Value == Standard, "isolated build");
    Check(reload.Bind("Build " + first, "Up mm", 0f, "").Value == 2f, "C-Clamp trim");
    Check(reload.Bind("Build " + second, "Up mm", 0f, "").Value == -4f, "Zhukov-U trim");
}
finally { File.Delete(path); }
Console.WriteLine($"{checks} checks passed.");
