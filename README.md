# C-Clamp Grip 1.0.0

A first-person animation plugin for SPT 4.1.6. Use F7 to switch poses and F12 to adjust the active build's settings.

## Build the plugin

Use Windows x64, PowerShell 7, the .NET Framework 4.x C# compiler, and an SPT installation with BepInEx. Extract the archive and open PowerShell in the folder containing this README and the four C# files. Set `$Game` to your SPT installation directory and run the entire block.

~~~powershell
$Game = 'D:\SPT'
$source = (Get-Location).Path
$ErrorActionPreference = 'Stop'
$managed = Join-Path $Game 'EscapeFromTarkov_Data\Managed'
$core = Join-Path $Game 'BepInEx\core'
$out = Join-Path $source 'bin'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$refs = foreach ($name in 'mscorlib','System','System.Core','netstandard','UnityEngine','UnityEngine.CoreModule','UnityEngine.IMGUIModule','UnityEngine.InputLegacyModule','Comfort','ItemTemplate.Types','ItemComponent.Types','DissonanceVoip','Assembly-CSharp','Assembly-CSharp-firstpass') {
    '/reference:' + (Resolve-Path "$managed\$name.dll").Path
}
foreach ($name in 'BepInEx','0Harmony') {
    $refs += '/reference:' + (Resolve-Path "$core\$name.dll").Path
}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /noconfig /nostdlib /target:library /optimize+ /warn:4 "/out:$out\CClampGrip.dll" @refs "$source\CClampGripPlugin.cs" "$source\CapturedPose.cs" "$source\SlotProfiles.cs" "$source\Rig.cs"
if ($LASTEXITCODE) { throw "Build failed ($LASTEXITCODE)" }
~~~

The compiler reads dependencies from your local SPT installation and writes the plugin to `bin\CClampGrip.dll`.

## Install

Close the game. Copy `bin\CClampGrip.dll` into `BepInEx\plugins\CClampGrip` under the SPT directory. Keep only one copy of the plugin in the plugins folder. Mod GUID: `com.redsparrow.cclampgrip`. Settings are stored in `com.redsparrow.cclampgrip.cfg` and profiles in `com.redsparrow.cclampgrip.profiles.cfg` under `BepInEx\config`.
