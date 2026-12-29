# Offline checks. No game installation, account or save required.
#   python Source/prepare-ci.py refs
#   ./Source/test-offline.ps1 -Refs refs
# -Game takes your own copy of ChopChopInc_Data/Managed and adds the checks
# that every hook still fits the installed game. It only reads those files.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Refs,[string]$Game='',[string]$Only='.')
$ErrorActionPreference='Stop'
$s=$PSScriptRoot
$bep=(Resolve-Path "$Refs/bep/BepInEx/core").Path
$unity=(Resolve-Path "$Refs/unity/lib/net45").Path
$Refs=(Resolve-Path $Refs).Path
$steam=(Resolve-Path "$Refs/steam/Windows-x64/Steamworks.NET.dll").Path
if($Game){$Game=(Resolve-Path -LiteralPath $Game).Path}
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$version=dotnet --version
$entry=dotnet --list-sdks | Where-Object { $_.StartsWith("$version [") } | Select-Object -First 1
if(!$entry){throw 'Install the .NET SDK to run the offline fixtures.'}
$cc=Join-Path ($entry.Split('[')[1].TrimEnd(']')) "$version/Roslyn/bincore/csc.dll"
$dir=Join-Path ([IO.Path]::GetTempPath()) ("ChopFixtures-"+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir | Out-Null
Write-Output "Offline fixture logs and test binaries in $dir"
Push-Location -LiteralPath $dir
try {
Copy-Item "$bep/*.dll" -Destination $dir
$opts=@('-nologo','-nostdlib',"-r:$fx/mscorlib.dll","-r:$fx/System.dll","-r:$fx/System.Core.dll")
dotnet $cc @opts -target:library -out:com.rlabrecque.steamworks.net.dll "$s/Tests/Mock.cs"
if($LASTEXITCODE){throw 'Steam mock compilation failed'}
$script:suites=0
function Complete-Suite($name){
 $count=(Select-String '^PASS' "$name.log").Count
 if(!$count){throw "$name made no checks"}
 $script:suites++
 "$name PASS $count checks"
}
function Invoke-Fixture($name,$files,$flags=@()){
 if($name -notmatch $only){return}
 $paths=$files.Split(' ') | ForEach-Object {"$s/$_.cs"}
 dotnet $cc @opts '-r:0Harmony.dll' '-r:com.rlabrecque.steamworks.net.dll' "-out:$name.exe" @flags @paths > "$name.build.log"
 if($LASTEXITCODE){Get-Content "$name.build.log" | Select-String 'error'; throw "compile $name"}
 & ".\$name.exe" *> "$name.log"
 if($LASTEXITCODE){Get-Content "$name.log" -Tail 10;throw "run $name"}
 Complete-Suite $name
}
if('plugin' -match $only -or 'startup' -match $only){
 # The very DLL that goes into the release ZIP.
 & "$s/../build.ps1" -Refs $Refs -Out "$dir/release" | Out-Null
 Copy-Item "$dir/release/ChopTogether.dll" $dir
 $script:suites++
 'plugin compile OK'
}
$world='Protocol Steam WorldProtocol StatePages BenchRules'
$core='Protocol Steam WorldProtocol SafeFile Hosting BuildingSync StatePages PeerProfile Transactions Economy BuildHelp Factory Trade JointProgress Tests/SessionTests'
Invoke-Fixture protocol 'Protocol Tests/Tests'
Invoke-Fixture mock "$world Tests/mocktest"
Invoke-Fixture world "$world Tests/WorldTests"
Invoke-Fixture session "$core Tests/StatePageSessionTests" @('-define:CT_TEST,CT_PAGE_TESTS')
Invoke-Fixture admission "$core Tests/AdmissionTests" @('-define:CT_TEST','-main:AdmissionTests')
Invoke-Fixture network "$core Tests/NetworkLab" @('-define:CT_TEST','-main:NetworkLab')
Invoke-Fixture metrics "$world FrameStats Tests/FrameTests"
Invoke-Fixture flow "$core Invites SteamLobby SteamInviteWindow Lobby Friends Door Tests/FlowTests Tests/FriendTests" @('-define:CT_TEST,CT_FLOW','-main:FlowTests')
Invoke-Fixture trade "$core TradeOptions TradeTable TradePanel DropRules InventoryDrop Tests/TradeMenuTests" @('-define:CT_TEST','-main:TradeMenuTests')
Invoke-Fixture scene 'WorldProtocol LiveScene WorldActions Tests/SceneTests Tests/ActionTests BuildSites Tests/BuildSiteTests'
Invoke-Fixture story 'StorySync StoryCodec Achievements Tests/StoryTests'
Invoke-Fixture trigger 'SharedTriggers Tests/TriggerTests'
Invoke-Fixture tracker 'Objectives ObjectiveCodec Tests/TrackerTests'
Invoke-Fixture objectives 'ObjectiveCodec Tests/ObjectiveTests'
Invoke-Fixture motion "Motion Snap $world Tests/MotionTests"
Invoke-Fixture extras 'ExtraRules Tests/ExtrasTests'
Invoke-Fixture bench 'BenchRules Tests/BenchTests'
Invoke-Fixture lobby 'Invites SteamLobby SteamInviteWindow Tests/LobbyTests'
Invoke-Fixture audit 'WorldProtocol LiveScene WorldActions Tests/SceneTests Tests/ActionTests BuildSites Tests/BuildSiteTests Tests/BuildingAudit' @('-main:BuildingAudit')
if('wrapper' -match $only){
 # The real Steamworks.NET in place of the mock. Nothing starts or contacts Steam.
 New-Item -ItemType Directory wrapper | Out-Null
 Copy-Item $steam wrapper/
 $files='Invites','SteamLobby','SteamInviteWindow','Friends','SafeFile','Protocol','Steam','WorldProtocol','StatePages','BenchRules','Tests/WrapperTests' | ForEach-Object {"$s/$_.cs"}
 dotnet $cc @opts '-platform:x64' '-r:wrapper/Steamworks.NET.dll' '-out:wrapper/wrapper.exe' @files > wrapper.build.log
 if($LASTEXITCODE){Get-Content wrapper.build.log | Select-String 'error';throw 'compile wrapper'}
 & ./wrapper/wrapper.exe *> wrapper.log
 if($LASTEXITCODE){Get-Content wrapper.log -Tail 10;throw 'run wrapper'}
 Complete-Suite wrapper
}
if('startup' -match $only){
 # Menus and hook registration of the compiled plugin.
 New-Item -ItemType Directory startup | Out-Null
 Copy-Item "$bep/*.dll","$unity/*.dll",ChopTogether.dll startup/
 $programs=[ordered]@{references='References';startup='StartupTests'}
 if($Game){Copy-Item "$Game/Assembly-CSharp.dll" startup/;$programs.verify='verify';$programs.manager='SteamManagerTests'}
 foreach($name in $programs.Keys){
  dotnet $cc @opts '-r:startup/0Harmony.dll' '-r:startup/BepInEx.dll' '-r:startup/Mono.Cecil.dll' '-r:startup/UnityEngine.dll' '-r:startup/UnityEngine.CoreModule.dll' "-out:startup/$name.exe" "$s/Tests/$($programs[$name]).cs" > "$name.build.log"
  if($LASTEXITCODE){Get-Content "$name.build.log" | Select-String 'error';throw "compile $name"}
 }
 Push-Location startup
 try{
  & ./references.exe
  if($LASTEXITCODE){throw 'Unity references'}
  $runs=@{startup=@('ChopTogether.dll','--menus-only')}
  if($Game){$runs.verify=@('ChopTogether.dll');$runs.manager=@('Assembly-CSharp.dll','ChopTogether.dll');$runs.startup=@('ChopTogether.dll')}
  foreach($name in $runs.Keys){
   $rest=$runs[$name]
   & "./$name.exe" @rest *> "$name.log"
   if($LASTEXITCODE){Get-Content "$name.log" -Tail 12;throw "run $name"}
   Complete-Suite $name
  }
 }finally{Pop-Location}
}
if(!$script:suites){throw 'No suite matches -Only'}
} finally { Pop-Location }
