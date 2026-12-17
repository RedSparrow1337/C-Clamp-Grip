param([string]$Game = 'D:\SPT')
$ErrorActionPreference = 'Stop'
$managed = Join-Path $Game 'EscapeFromTarkov_Data\Managed'
$core = Join-Path $Game 'BepInEx\core'
$out = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$refs = foreach ($name in 'mscorlib','System','System.Core','netstandard','UnityEngine','UnityEngine.CoreModule','UnityEngine.IMGUIModule','UnityEngine.InputLegacyModule','Comfort','ItemTemplate.Types','ItemComponent.Types','DissonanceVoip','Assembly-CSharp','Assembly-CSharp-firstpass') {
    '/reference:' + (Resolve-Path "$managed\$name.dll").Path
}
foreach ($name in 'UnityEngine.UI','Sirenix.Serialization') {
    $refs += '/reference:' + (Resolve-Path "$managed\$name.dll").Path
}
foreach ($name in 'BepInEx','0Harmony') {
    $refs += '/reference:' + (Resolve-Path "$core\$name.dll").Path
}


& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /noconfig /nostdlib /target:library /optimize+ /warn:4 "/out:$out\CClampGrip.dll" @refs "$PSScriptRoot\CClampGripPlugin.cs" "$PSScriptRoot\CapturedPose.cs" "$PSScriptRoot\SlotProfiles.cs" "$PSScriptRoot\Rig.cs"
if ($LASTEXITCODE) { throw "C-Clamp Grip compilation failed ($LASTEXITCODE)" }
