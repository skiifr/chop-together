using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

[BepInPlugin("local.choptogether","Chop Together",PeerProfile.ModVersion)]
[BepInProcess("ChopChopInc.exe")]
public partial class Plugin:BaseUnityPlugin {
    static Plugin self;
    Type playerType, healthType, kindType;
    MethodInfo change, getAsset, getHealth, initialized;
    Component player;
    Steam steam;
    ulong partnerId;
    Link link;
    GameObject avatar;
    Vector3 remote,sentPosition;
    float sentYaw,heartbeat;
    readonly PoseBuffer poses=new PoseBuffer();
    float heading, nextScan, nextSend, lastSeen, nextStatus;
    int sequence, sent, applied;
    bool f8, hidden, f10, broken, compatible;
    string status="F6 host in world | F7 join at menu";
    CleanLog cleanLog;
    new CleanLog Logger {get{return cleanLog??(cleanLog=new CleanLog(base.Logger));}}
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    static bool Press(int key,ref bool before) {
        bool now=Application.isFocused && GetAsyncKeyState(key)<0;
        bool edge=now&&!before; before=now; return edge;
    }
    void Awake(){
        self=this;
        string stage="game types";
        try {
            var game=Assembly.Load("Assembly-CSharp");
            menuType=game.GetType("UI.UIMainMenu",true);
            compatible=game.ManifestModule.ModuleVersionId.ToString()==PeerProfile.GameId;
            playerType=game.GetType("WorldObjects.Player.Player",true);
            initialized=AccessTools.PropertyGetter(game.GetType("Service.Backend.Steam.SteamManager",true),"Initialized");
            if(!compatible){status="Unsupported game build | Co-op disabled"; Logger.LogWarning("Different game build. Co-op disabled. Game MVID "+game.ManifestModule.ModuleVersionId); return; }
            healthType=game.GetType("WorldObjects.Health",true);
            kindType=game.GetType("WorldObjects.Health+ChangeHealthType",true);
            getAsset=AccessTools.Method(healthType,"GetAssetID");
            getHealth=AccessTools.PropertyGetter(healthType,"CurrentHealth");
            change=AccessTools.Method(healthType,"ChangeHealth");
            var use=AccessTools.Method(game.GetType("WorldObjects.Items.ItemActions.ChangeTargetHealth",true),"Use");
            var harmony=new Harmony("local.choptogether");
            stage="tool and health";
            harmony.Patch(use,prefix:new HarmonyMethod(typeof(Plugin),"BeginUse"),finalizer:new HarmonyMethod(typeof(Plugin),"EndUse"));
            harmony.Patch(change,prefix:new HarmonyMethod(typeof(Plugin),"Damage"),postfix:new HarmonyMethod(typeof(Plugin),"HealthResult"));
            stage="scene"; InstallScene(game,harmony);
            stage="mission tracker"; InstallObjectives(game,harmony);
            stage="world"; InstallWorld(game,harmony);
            stage="shared dialogue"; InstallDialogue(game,harmony);
            stage="guest save guard"; InstallGuestGuard(harmony);
            stage="build sites"; InstallBuildSites(game,harmony);
            stage="shared missions"; InstallJointProgress(game,harmony);
            stage="workbench"; InstallBench(game,harmony);
            stage="pause menu";
            pauseMenu=game.GetType("UI.UIIngameMenu",true);
            InstallMotion(game,harmony);
            SweepCheckpoints();
            Logger.LogInfo("Chop Together "+PeerProfile.ModVersion+" startup complete. World and crafting hooks registered.");
        } catch(Exception ex){
            broken=true;
            startupStage=stage;
            Logger.LogError("Co-op startup stopped at "+stage+" · "+ex);
            try{new Harmony("local.choptogether").UnpatchSelf();}catch(Exception err){Logger.LogWarning(err);}
            status="Startup stopped ("+stage+") | "+ex.GetBaseException().Message+" | See BepInEx/LogOutput.log";
        }
    }
    [ThreadStatic] static GameObject target;
    static void BeginUse(GameObject __1,Component __instance){ target=__1; toolAction=__instance; }
    static void EndUse(){ target=null;toolAction=null; }
    bool Live { get { return link!=null && link.Ready && Time.unscaledTime-lastSeen<3f; } }
    // Same freshness budget as native mission checks. Never authorize a
    // spatial action from a stale pose while the link is still timing out.
    bool FreshPose {get{return Live && Time.unscaledTime-lastSeen<=.85f;}}
    Packet NewPacket(Vector3 v){
        return new Packet{session=link.Local,echo=link.Peer,sequence=++sequence,
            x=v.x,y=v.y,z=v.z,yaw=player.transform.eulerAngles.y};
    }
    float PoseInterval {get{return wire!=null?.05f:.08f;}}
    void Receive(Packet p){
        if(wire!=null && (p==null || p.session!=wire.Remote))return;
        if(!link.Accept(p,0) || p.Hit) return;
        var pos=new Vector3(p.x,p.y,p.z);
        remote=pos; heading=p.yaw; lastSeen=Time.unscaledTime;poses.Push(lastSeen,p,PoseInterval);
    }
    Steam draining;
    bool closeConfirmed;
    partial void DrainPeer(Wire session,ref bool deferred){
#if !CT_HARNESS || CT_STEAM_LAB
        closeConfirmed=false;
        steam.BeginClose(session,Time.realtimeSinceStartup);
        draining=steam;
        deferred=true;
#endif
    }
    partial void PeerClosing(ref bool busy){busy=draining!=null || finishingSave!=null;}
    partial void MissingHooks(ref bool missing){missing=!storyReady;}
    // An alt-tabbed host must still answer a joining friend.
    bool backgroundHeld,backgroundBefore;
    void HoldBackground(bool hold){
        if(hold==backgroundHeld)return;
        backgroundHeld=hold;
        if(hold){backgroundBefore=Application.runInBackground;Application.runInBackground=true;}
        else Application.runInBackground=backgroundBefore;
    }
    void PumpClose(bool force){
        if(draining==null)return;
        try{
            if(!force && !draining.CloseReady(Time.realtimeSinceStartup))return;
            closeConfirmed=draining.ConfirmedClose;
            if(!closeConfirmed)Logger.LogWarning("Disconnect acknowledgement timed out");
        }catch(Exception e){Logger.LogWarning(e);}
        try{draining.Close();}catch(Exception e){Logger.LogWarning(e);}
        draining=null;
    }
    partial void ResetPeerView(){
        ResetMotion();
        ClearMenu();ClearHud();ResetBench();ResetObjectives();ExtraDisconnect();
        if(avatar) Destroy(avatar);
        ReleaseVisual();nextShaderCheck=0;
    }
    void Disconnect(){
        ResetLobby();
        ResetPeerView();
        StopWorld();
        link=null;
        if(steam==draining)steam=null;
        if(steam!=null) { try{steam.Close();}catch(Exception e){Logger.LogWarning(e);} steam=null; }
        status=guestLock?"Guest ended | Restart game to restore saving":"Offline | F6 host | F7 join";
    }
    void Fail(Exception ex){
#if CT_HARNESS
#if CT_STEAM_LAB
        if(!LabExpectedLoss(ex))
#endif
            LabFailure(ex);
#endif
        bool hosting=wire!=null && wire.Host;
        Disconnect(); Logger.LogError(ex);
        // The host keeps playing and the world reopens. Leave their menu alone.
        if(hosting)HostFailed(ex,Time.unscaledTime);
        else{openLobby=true;hidden=false;}
        lobbyInfo=ex is CompatibilityException?ex.Message:
            ex.Message=="Host did not acknowledge join request"?"No answer from the host · try again":ex is TimeoutException?"Connection timed out · try again":ex.Message=="Partner disconnected"?"Partner disconnected":"Session stopped · check log";
        status="Stopped: "+ex.GetBaseException().Message+" | See BepInEx/LogOutput.log";
    }
    void OpenSteam(){
        if(!FinishCheckpoint()){status="Waiting for previous checkpoint";return;}
        if(draining!=null){status="Finishing disconnect | retry in a moment";return;}
#if CT_HARNESS && !CT_STEAM_LAB
        if(labPipe==null || !labPipe.Ready)throw new InvalidOperationException("Missing loopback peer");
        partnerId=labHost?2UL:1UL;
        steam=new Steam(labPipe);
        return;
#else
        if(!(bool)initialized.Invoke(null,null)){status="Steam not initialized | retry connection";return;}
        var file=Path.Combine(Paths.GameRootPath,"ChopPartner.txt");
        ulong id;
        if(!File.Exists(file) || !ulong.TryParse(File.ReadAllText(file).Trim(),out id) || id==0){
            status="No friend chosen yet | Join a friend from the Co-op menu";
            return;
        }
        if(invites!=null && id!=invites.Id){status="Steam partner changed · try again";refreshFriend=0;return;}
#if CT_STEAM_LAB
        if(id.ToString()!=Env("FRIEND") || new Steam(0).Me!=Env("ACCOUNT"))
            throw new InvalidOperationException("Unexpected Steam account or partner");
#endif
        var connection=new Steam(id);
        if(myId!="" && connection.Me!=myId){status="Steam account changed · restart";return;}
        steam=connection;partnerId=id;
#endif
    }
    void StartPlay(Link session){
        link=session; sent=applied=sequence=0;
        lastSeen=-100; nextSend=heartbeat=0;poses.Reset();
        nextStatus=0;
    }
    // Native async loading spends a main-thread integration budget each frame.
    // Leave vsync and all gameplay caps alone. Respect changes made mid-load.
    bool fastLoading;
    float loadDeadline;
    int priorCap;
    UnityEngine.ThreadPriority priorPriority;
    partial void StartLoadBudget(){
        if(fastLoading)return;
        priorCap=Application.targetFrameRate;
        priorPriority=Application.backgroundLoadingPriority;
        loadDeadline=Time.realtimeSinceStartup+90;
        fastLoading=true;
        Application.backgroundLoadingPriority=UnityEngine.ThreadPriority.High;
        if(priorCap>0 && priorCap<120)Application.targetFrameRate=120;
    }
    partial void RestoreLoadBudget(){
        if(!fastLoading)return;
        fastLoading=false;
        if(Application.backgroundLoadingPriority==UnityEngine.ThreadPriority.High)
            Application.backgroundLoadingPriority=priorPriority;
        if(priorCap>0 && priorCap<120 && Application.targetFrameRate==120)
            Application.targetFrameRate=priorCap;
    }
    string startupStage;
    void Update(){
        FinishCheckpoint();
        PumpClose(false);
        HoldBackground(KeepsOpen || (wire!=null && wire.Host));
        if(fastLoading && Time.realtimeSinceStartup>=loadDeadline)RestoreLoadBudget();
#if CT_HARNESS
        if(!LabEnabled)return;
        hidden=true;
#endif
        if(broken || !compatible){
#if CT_HARNESS
            LabFailure(new InvalidOperationException("Incompatible or incomplete plugin startup"));
            return;
#else
            if(menuType==null)return;
            float tick=Time.unscaledTime;
            if(tick>=scanMenu){scanMenu=tick+.5f;atMenu=Object.FindObjectOfType(menuType);}
            MenuTick(tick);
            return;
#endif
        }
        try{
            float now=Time.unscaledTime;
            if(!player && link!=null) Disconnect();
            if(!player && now>=nextScan){ nextScan=now+1; player=Object.FindObjectOfType(playerType) as Component; }
#if CT_HARNESS
            if(!LabTick(now))return;
            if(Press(0x79,ref f10))hidden=!hidden;
#else
            if(Press(0x79,ref f10)) hidden=!hidden;
            SessionKeys(now);
            LobbyTick(now);ExtrasTick(now);MenuTick(now);HudTick(now);TableTick(now);
            MeasureFrames(now);
#endif
            if(wire!=null){
                long start=stats==null?0:System.Diagnostics.Stopwatch.GetTimestamp();
                WorldTick(now);
                if(stats!=null)stats.WorldSample(start);
            }
            if(queuedDrop!=null)CompleteDrop();
            if(Playing){ObjectiveTick(now);BenchTick(now);}
            if(link==null)return;
            if(now>=nextSend){
                var current=player.transform.position;
                float yaw=player.transform.eulerAngles.y;
                if(!Live || now>=heartbeat || (sentPosition-current).sqrMagnitude>.000025f || Mathf.Abs(Mathf.DeltaAngle(yaw,sentYaw))>.4f){
                    if(steam.Send(NewPacket(current))){heartbeat=now+.24f;sentPosition=current;sentYaw=yaw;}
                    else heartbeat=0;
                }
                nextSend=PoseBuffer.NextSend(now,PoseInterval);
            }
            steam.Read(Receive);
            if(!Live){
                if(avatar) avatar.SetActive(false);
                status="Waiting for partner | F8 disconnect";
                return;
            }
            ShowPartner();
            // Diagnostic text need not allocate a new string every render frame.
            if(now<nextStatus)return;
            nextStatus=now+.2f;
            status=(wire==null?"Connected":wire.Host?"Host":"Guest (saving off)")+" | "+(Playing?"Live world":"Connecting")+" | Sent "+sent+" Applied "+applied+" | F8 disconnect";
        }catch(Exception e){ Fail(e); }
    }
    Worker worker;
    void ReleaseVisual(){
        if(worker!=null)worker.Release();
        worker=null;
    }
    float nextShaderCheck;
    void ShowPartner(){
        if(!avatar){
            if(Time.unscaledTime<nextShaderCheck)return;
            nextShaderCheck=Time.unscaledTime+5;
            var shader=Worker.FindShader();
            if(!shader){Logger.LogWarning("No supported partner shader. Using label only.");return;}
            ReleaseVisual();
            avatar=new GameObject("Chop Together - partner");
            avatar.transform.position=remote;
            Logger.LogInfo("Partner material: "+shader.name);
            try{worker=new Worker(avatar.transform,shader,wire!=null && wire.Host);}
            catch(Exception e){Logger.LogWarning("Partner model unavailable. Using label only. "+e);}
        }
        var sample=poses.Display(Time.unscaledTime);
        var shown=new Vector3(sample.x,sample.y,sample.z);
        avatar.transform.SetPositionAndRotation(shown,Quaternion.Euler(0,sample.yaw,0));
        var camera=Camera.main;
        bool visible=!camera || (camera.transform.position-shown-Vector3.up*1.45f).sqrMagnitude>.47f*.47f;
        if(avatar.activeSelf!=visible)avatar.SetActive(visible);
        if(worker==null)return;
        bool synced=motionSnap!=null && Time.unscaledTime<motionFresh;
        worker.Animate(Time.unscaledDeltaTime,synced,synced && motionSnap.run,synced && motionSnap.air);
    }
    void OnDestroy(){ guestOrphan|=guestLock; RestoreLoadBudget();HoldBackground(false);ExtrasShutdown();Disconnect();DropTable();PumpClose(true); if(invites!=null)invites.Dispose(); if(door!=null)door.Dispose(); ReleaseGuestGuard(); self=null; }
}
