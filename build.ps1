# Builds ChopTogether.dll and the release ZIP. The same source and tools give the same bytes.
#   python Source/prepare-ci.py refs     downloads BepInEx, the Unity references and Steamworks.NET
#   ./build.ps1                          writes dist/
[CmdletBinding()]
param([string]$Refs="$PSScriptRoot/refs",[string]$Out="$PSScriptRoot/dist")
$ErrorActionPreference='Stop'
$bep=(Resolve-Path "$Refs/bep/BepInEx/core").Path
$unity=(Resolve-Path "$Refs/unity/lib/net45").Path
$fx="$env:windir/Microsoft.NET/Framework64/v4.0.30319"
$version=dotnet --version
$entry=dotnet --list-sdks | Where-Object { $_.StartsWith("$version [") } | Select-Object -First 1
if(!$entry){throw 'Install the .NET SDK.'}
$csc=Join-Path ($entry.Split('[')[1].TrimEnd(']')) "$version/Roslyn/bincore/csc.dll"
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$dll=Join-Path (Resolve-Path $Out).Path 'ChopTogether.dll'
$names='UnityEngine','UnityEngine.CoreModule','UnityEngine.PhysicsModule','UnityEngine.UIModule','UnityEngine.IMGUIModule','UnityEngine.TextRenderingModule','UnityEngine.AnimationModule'
$references=@('mscorlib','System','System.Core' | ForEach-Object {"-r:$fx/$_.dll"})+@('BepInEx','0Harmony' | ForEach-Object {"-r:$bep/$_.dll"})+@($names | ForEach-Object {"-r:$unity/$_.dll"})
$files=[string[]](Get-ChildItem "$PSScriptRoot/Source/*.cs").FullName
[Array]::Sort($files,[StringComparer]::Ordinal)
dotnet $csc -nologo -nostdlib -target:library -optimize+ -deterministic+ -debug- -warnaserror+ "-pathmap:$PSScriptRoot=/src" "-out:$dll" @references @files
if($LASTEXITCODE){throw 'Compilation failed'}
python "$PSScriptRoot/Source/package.py" $dll $PSScriptRoot (Resolve-Path $Out).Path
if($LASTEXITCODE){throw 'Packaging failed'}
