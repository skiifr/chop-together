using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Collections.Generic;
using UnityEngine;
using HarmonyLib;
using Object=UnityEngine.Object;

public partial class Plugin {
    partial void ObjectivePacket(BinaryReader r);
    partial void StoryPacket(BinaryReader r);
    partial void DialoguePacket(BinaryReader r);
    partial void DialogueTick(float now);
    partial void ClearDialogue();
    partial void CityPacket(BinaryReader r);
    partial void AchievementPacket(BinaryReader r);
    partial void InstallTriggerTypes(Assembly game);
    partial void TriggerPacket(BinaryReader r);
    partial void TriggerTick(float now);
    partial void ClearTriggers();
    partial void ForgetStoryServices();
    PeerProfile peerProfile;
    bool sentProfile,matched;
    bool peerStory;
    bool DeltaEnabled {get;set;}
    partial void ActionFeedback(Op op,int state);
    partial void ReadBench(BinaryReader r);
    partial void ReadBuildSite(BinaryReader r);
    Wire wire;
    Link pending;
    Checkpoint checkpoint;
    Type menuType,inventoryType,crafterType,autoType,collectType;
    Task saving,finishingSave;
    string tempPath, note="";
    bool f6,f7,guestLock,loadingGuest,loaded,inWorld,statePending,receivedState,readCheckpoint;
    float lastWorld,nextHello,nextState,stateFloor,lastProgress,nextBlock;
    bool stagedFile,authorizingGuestLoad;
    // The guest's own Join click covers one session. StopWorld ends it.
    Wire joinConsent;
    string cancelledLoad;
    // A session ended while its native load may still be running. That world
    // closing again, the main menu coming back, or a restart ends it.
    bool abandonedLoad;
    // A native load the guest flow did not start, until it opens or the game
    // returns to its main menu. The old menu can stay visible meanwhile.
    bool soloLoading,soloChosen;
    // For opening a finished transfer, and again for loading it. Far beyond a
    // slow PC with a large save. Only frees a waiting host.
    const float GuestLoadLimit=600;
    float guestLoadBy;
    int snapshots,skips;
    const string HostSlot="ChopTogether_Temporary";
    static bool Guest {get{return self && self.guestLock && self.loaded;}}
    bool Playing {get{return wire!=null && link!=null;}}
    // Reflection is restricted to the main game thread. Resolve each member once per runtime type.
    static class Members<T> where T:class {
        static readonly Dictionary<Type,Dictionary<string,T>> table=new Dictionary<Type,Dictionary<string,T>>();
        public static T Resolve(object obj,string name,Func<Type,string,T> lookup){
            var type=obj.GetType();Dictionary<string,T> map;
            if(!table.TryGetValue(type,out map))table[type]=map=new Dictionary<string,T>();
            T value;
            if(!map.TryGetValue(name,out value)){
                value=lookup(type,name);
                if(value==null)throw new MissingMemberException(type.FullName,name);
                map.Add(name,value);
            }
            return value;
        }
    }
    static object Field(object obj,string name){
        return Members<FieldInfo>.Resolve(obj,name,(t,n)=>AccessTools.Field(t,n)).GetValue(obj);
    }
    static object Call(object obj,string method,params object[] args){
        return Members<MethodInfo>.Resolve(obj,method,(t,n)=>AccessTools.Method(t,n)).Invoke(obj,args);
    }
    // Station scans touch several getters per machine. Bind once per concrete
    // type, avoiding Invoke, getter-name concatenation and params arrays per read.
    static Func<object,object> BindGetter(Type type,string name){
        var getter=AccessTools.Method(type,"get_"+name);
        if(getter==null)throw new MissingMemberException(type.FullName,name);
        if(!type.IsValueType && !getter.IsStatic){
            try{
                var instance=System.Linq.Expressions.Expression.Parameter(typeof(object),"instance");
                var call=System.Linq.Expressions.Expression.Call(
                    System.Linq.Expressions.Expression.Convert(instance,type),getter);
                return System.Linq.Expressions.Expression.Lambda<Func<object,object>>(
                    System.Linq.Expressions.Expression.Convert(call,typeof(object)),instance).Compile();
            }catch(NotSupportedException){}catch(MemberAccessException){}
        }
        return obj=>getter.Invoke(obj,null);
    }
    static readonly Func<Type,string,Func<object,object>> getterFactory=BindGetter;
    static object Prop(object obj,string name){
        return Members<Func<object,object>>.Resolve(obj,name,getterFactory)(obj);
    }
    static void Set(object obj,string name,object value){Call(obj,"set_"+name,value);}
    static uint Id(Component c){var wo=Prop(c,"WorldObject");return wo==null?0:(uint)Call(wo,"GetWorldObjectID");}
    static int Model(Component c){return (int)Call(c,"GetAssetID");}

    void InstallWorld(Assembly game,Harmony harmony){
        InstallTriggerTypes(game);
        menuType=game.GetType("UI.UIMainMenu",true);
        inventoryType=game.GetType("WorldObjects.Inventory",true);
        crafterType=game.GetType("WorldObjects.Useables.Crafter",true);
        autoType=game.GetType("WorldObjects.AutomatedCrafter",true);
        collectType=game.GetType("WorldObjects.Items.Collectable",true);
        foreach(string row in Hooks){
            var a=row.Split(' ');
            var method=AccessTools.Method(game.GetType(a[0],true),a[1]);
            if(method==null)throw new MissingMethodException(row);
            harmony.Patch(method,prefix:a[2]=="-"?null:new HarmonyMethod(typeof(Plugin),a[2]),
                postfix:a.Length==4?new HarmonyMethod(typeof(Plugin),a[3]):null);
        }
    }
    // Register the craft request and completed product on one resolved method.
    // InstallScene runs before crafterType has been populated.
    internal static readonly string[] Hooks=HookManifest();
    static string[] HookManifest(){return new[]{
        "Service.SessionData.SessionDataServiceImpl GetFullPathToSavegame RouteSlot",
        "Service.SessionData.SessionDataServiceImpl Save ProtectSave",
        "WorldObjects.Player.CurrentItem SetItem PreserveHostTool",
        "UI.Player.UIPlayerInventory OnInventoryItemDrop - ReleasedInventoryItem",
        "UI.UIIngameMenu OnClose PauseClosing",
        "Service.UI.UIServiceImpl UIControlsActive - HoldControls",
        "Service.Mission.MissionChecks.MissionCheck_Collect OnInventoryChanged MissionPickup",
        "Service.WorldObject.WorldObjectServiceImpl Unregister Gone",
        "WorldObjects.Items.ItemActions.SpawnObjectAtHitPosition Use PlaceRequest",
        "WorldObjects.Items.ItemActions.ChangePlayerInventory Use PlacementDebit",
        "WorldObjects.Items.ItemActions.ChangeTargetInventory Use HeldEffect",
        "WorldObjects.Items.ItemActions.ChangePlayerHealth Use HeldEffect",
        "WorldObjects.Items.ItemActions.ChangePlayerStatValue Use HeldEffect",
        "WorldObjects.SpawnOnChangeHealth OnHealthChanged HostTick FinishedPiece",
        "WorldObjects.SpawnOnDestroy OnWorldObjectDestroy HostTick FinishedPiece",
        "WorldObjects.OnTrigger_StartMission TriggerEnter SharedTrigger",
        "WorldObjects.OnTrigger_ShowDialogue TriggerEnter SharedTrigger",
        "WorldObjects.OnTrigger_DestroyObject TriggerEnter SharedTrigger",
        "WorldObjects.OnTrigger_SpawnObject TriggerEnter SharedTrigger StoryProduct",
        "Service.Mission.MissionActions.MissionAction_SpawnObject Trigger - StoryProduct",
        "Service.Mission.MissionActions.MissionAction_SpawnRandomObject Trigger - StoryProduct",
        "WorldObjects.OnTrigger_PutItemInInventory TriggerEnter HostTick",
        "WorldObjects.OnTrigger_SellInventoryContent TriggerEnter HostTick",
        "WorldObjects.Spawner Tick HostTick",
        "WorldObjects.Inventory OnDestroy DisableGuestSpills",
        "Gamestate.MainMenuGS PreEnter EndFastLoad",
        "Gamestate.LoadSessionGS PreEnter BeginFastLoad",
        "Gamestate.CreateSessionGS PreEnter BeginFastLoad",
        "Gamestate.SessionGS PostEnter - Entered",
        "Service.SessionData.SessionDataServiceImpl OnExitSession Leaving",
        "Service.Shop.ShopServiceImpl OnNewSession CaptureShop",
        "Service.Shop.ShopServiceImpl OnSaveGameLoaded CaptureShop",
        "UI.Shop.UIShop TryToOrder Purchase",
        "Service.Inventory.Inventory ChangeAmount CaptureDelta",
        "UI.Inventory.UIInventoryTransferBuildObject TransferAllNeededResources BuildDeposit",
        "UI.Inventory.UIInventoryTransferBuildObject CheckIfEnoughResourcesToBuild - RefreshBuildRows",
        "UI.Inventory.UIInventoryTransfer OnOpen - StorageOpened",
        "UI.Inventory.UIInventoryTransfer OnClose StorageClosed",
        "UI.Inventory.UIInventoryTransfer MoveAllToOtherInventory MoveWhole EndMove",
        "UI.Inventory.UIInventoryTransfer MoveHalfToOtherInventory MoveHalf EndMove",
        "UI.Inventory.UIInventoryTransfer OpenTransferUI OpenStack EndMove",
        "UI.Inventory.UIInventoryTransferLogic <InitialSetup>b__13_5 ConfirmStack EndMove",
        "Service.Inventory.Inventory TryToTransferAmount Transfer",
        "WorldObjects.Items.Collectable TryToCollect Collect Collected",
        "WorldObjects.Useables.Crafter Tick HostTick",
        "WorldObjects.AutomatedCrafter Tick HostTick",
        "WorldObjects.Useables.AutoInventoryCrafter Tick HostTick",
        "WorldObjects.Useables.AutoInventoryCrafter OnInventoryChanged HostTick",
        "WorldObjects.Useables.Crafter Craft CraftRequest CraftedProduct"
    };}
    static void DisableGuestSpills(Component __instance){
        if(Guest)AccessTools.Field(__instance.GetType(),"spawnItemsOnDestroy").SetValue(__instance,false);
    }
    partial void StartLoadBudget();
    partial void RestoreLoadBudget();
    static void EndFastLoad(){
        if(!self)return;
        self.soloLoading=false;self.RestoreLoadBudget();
        // The game enters the main menu only after the load state has returned.
        // A load cancelled before it read the save ends here, without a world.
        if(!self.inWorld && !self.loadingGuest)self.abandonedLoad=false;
    }
    static void BeginFastLoad(){
        if(!self)return;
        // After a visit every load is the guest's, even one that was cancelled.
        if(!self.guestLock)self.soloLoading=true;
        self.StartLoadBudget();
    }
    static void Entered(){
        if(!self)return;
        self.RestoreLoadBudget();
        self.inWorld=true;self.soloLoading=false;
        // Native async load can finish after F8 cancelled the transport.
        // Keep the late guest world isolated until it exits.
        if(self.guestLock && !self.loadingGuest)self.loaded=true;
    }
    static void Leaving(){
        if(!self)return;
        self.RestoreLoadBudget();
        if(self.inWorld)self.abandonedLoad=false;
        else if(self.loadingGuest){
            // Keep a late lookup away from the guest's own save.
            self.abandonedLoad=true;
            if(self.tempPath!=null)self.cancelledLoad=self.tempPath+".cancelled";
        }
        self.inWorld=false;
        self.ForgetStoryServices();self.shop=null;
        self.loadingGuest=false;self.loaded=false;
        if(self.steam!=null)self.Disconnect();
    }
    // The plugin was removed while the host's world was still loaded. Nothing
    // may write that world into a local slot until the game restarts.
    static bool guestOrphan;
    static bool ProtectSave(ref Task __result){
        if(!guestOrphan && (!self || !self.guestLock))return true;
        __result=Task.FromResult(false);return false;
    }
    static bool RouteSlot(string __0,ref string __result){
        // This reserved slot must never fall through into the native save folder,
        // including a late lookup after plugin teardown.
        if(__0==HostSlot){
            if(!self || self.tempPath==null)throw new IOException("Host checkpoint route unavailable");
            __result=self.tempPath;return false;
        }
        if(!self)return true;
        // The game yields before checking the selected slot. An F8 or
        // network disconnect during that yield must never load local save0.
        if(__0=="save0" && self.cancelledLoad!=null && !self.loadingGuest){
            __result=self.cancelledLoad;return false;
        }
        if(self.tempPath==null)return true;
        if(self.loadingGuest && __0=="save0" && !self.loaded){
            __result=self.tempPath;
            self.readCheckpoint=true;
            return false;
        }
        return true;
    }
    // A crash can leave the copy of a world behind. Another game may be running,
    // so keep anything from the last day.
    static readonly System.Text.RegularExpressions.Regex Leftover=new System.Text.RegularExpressions.Regex("^ChopTogether-[0-9a-f]{32}\\.sav$");
    static void SweepCheckpoints(){
        try{
            foreach(string file in Directory.GetFiles(Path.GetTempPath(),"ChopTogether-*.sav"))
                if(Leftover.IsMatch(Path.GetFileName(file)) && DateTime.UtcNow-File.GetLastWriteTimeUtc(file)>TimeSpan.FromDays(1))File.Delete(file);
        }catch(Exception){ /* Tried again at the next start. */ }
    }
    bool FinishCheckpoint(){
        if(finishingSave==null)return true;
        if(!finishingSave.IsCompleted)return false;
        try{finishingSave.GetAwaiter().GetResult();}
        catch(Exception e){Logger.LogWarning(e);}
        try{File.Delete(tempPath);}catch(Exception e){Logger.LogWarning(e.Message);}
        finishingSave=null;tempPath=null;
        return true;
    }
    void BeginWorld(bool host){
        if(!FinishCheckpoint()){status="Finishing previous checkpoint | retry shortly";return;}
        if(!compatible){status="World mode requires the supported game build";return;}
        if(host && guestLock){status="Restart before hosting";return;}
        if(host && (!inWorld || !player)){status="Load the host world first, then F6";return;}
        if(!host && (inWorld || player || !Object.FindObjectOfType(menuType))){
            status="Join from the main menu with F7";return;
        }
        if(!host && abandonedLoad){status="Last world may still be loading · restart the game to join";return;}
        if(!host){loaded=false;loadingGuest=false;}
#if !CT_TEST
        if(!storyReady)throw new CompatibilityException("Story hooks unavailable. Check the game build.");
#endif
        OpenSteam(); if(steam==null)return;
        StartHandshake(host);
    }
    void StartHandshake(bool host){
        peerProfile=PeerProfile.FromSteam();sentProfile=matched=false;
        ResetBuildingSync();DeltaEnabled=false;peerStory=false;pending=new Link();
        wire=new Wire(host,pending.Local);
        checkpoint=new Checkpoint();
        tempPath=Path.Combine(Path.GetTempPath(),"ChopTogether-"+Guid.NewGuid().ToString("N")+".sav");
        lastWorld=lastProgress=Time.unscaledTime;nextHello=nextState=stateFloor=nextBlock=guestLoadBy=0;
        snapshots=skips=0;statePending=receivedState=readCheckpoint=false;
        note="";status=host?"Host waiting for guest":"Joining host";
    }
    void LoadGuest(){
        if(loadingGuest || loaded || Playing ||  checkpoint==null || !checkpoint.Done || !File.Exists(tempPath))return;
        var menu=Object.FindObjectOfType(menuType);
        if(!menu || inWorld || player)throw new Exception("Join from the main menu");
        // Use the game's manual load button handler. Never overwrite either local slot.
        guestLock=true;loadingGuest=true;guestLoadBy=0;
        status="Loading host world | guest saves disabled";
        authorizingGuestLoad=true;
        try{Call(menu,"<Awake>b__16_3");}
        finally{authorizingGuestLoad=false;}
    }
    partial void DrainPeer(Wire session,ref bool deferred);
    partial void ResetPeerView();
    partial void VerifyPartner();
    partial void HoldGreeting(float now,ref bool silent);
    void StopWorld(bool reconnect=false){
        ActionFeedback(Op.Bye,3);
        if(!reconnect && wire!=null && wire.Paired && steam!=null){
            try{
                bool deferred=false;
                DrainPeer(wire,ref deferred);
                if(!deferred)Send(Op.Bye);
            }catch(Exception e){Logger.LogWarning(e.Message);}
        }
        // Save may yield before it resolves HostSlot, or still own the file.
        // Keep the original route through repeated disconnects and menu changes.
        if(saving!=null && !saving.IsCompleted)finishingSave=saving;
        if(tempPath!=null && finishingSave==null){
            if(loadingGuest && !loaded)cancelledLoad=tempPath+".cancelled";
            if(stagedFile || (wire!=null && wire.Host)){
                try{File.Delete(tempPath);}catch(Exception e){Logger.LogWarning(e.Message);}
            }
            tempPath=null;stagedFile=false;
        }
        if(loadingGuest && !loaded){
            abandonedLoad=true;
            // Entered ran before the player appeared. Isolate that world too.
            if(inWorld)loaded=true;
        }
        ClearDialogue();
        loadingGuest=false;CloseStorage();TradeStop();ClearTriggers();CloseScene();
        ResetBuildingSync();DeltaEnabled=false;peerStory=false;saving=null;wire=joinConsent=null;pending=null;checkpoint=null;
        peerProfile=null;sentProfile=matched=false;
        ClearFactory();
    }

    void WorldTick(float now){
        if(wire.Host && (!inWorld || !player)){Disconnect();return;}
        // A session that loaded its own world has no checkpoint left. Otherwise
        // an earlier cancelled load finished late, so this join cannot use it.
        if(!wire.Host && !loadingGuest && (!loaded || checkpoint!=null) && (inWorld || player)){Disconnect();return;}
        bool silent=false;
        HoldGreeting(now,ref silent);
        if(!silent && now>=nextHello){
            // A waiting peer may be offline. Retry greetings without abandoning
            // the lobby on a single send failure. Gameplay sends still fail closed.
            bool queued=steam.TryWorldSend(wire.Write(Op.Hello));
            nextHello=now+(!queued || wire.Paired || now-lastWorld>8f?2f:.5f);
        }
        StorageTick(now);
        wire.StartPoll();
        bool waitingForHandshake=!wire.Paired;
        steam.WorldRead(wire,WorldMessage);
        if(waitingForHandshake && wire.Paired)lastProgress=now;
        // A crash cannot send Bye. A replacement can request discovery but
        // cannot evict a live guest or inherit its wire, bag handles or deltas.
        // Wait for any native save still using the old temporary slot.
        float quiet=now-lastWorld;
        if(wire.Host && wire.Paired && (wire.ReplacementProbe && quiet>5f ||
           quiet>(Playing?20f:checkpoint.Done?120f:12f)) && (saving==null || saving.IsCompleted)){
            if(saving!=null)saving.GetAwaiter().GetResult();
            // The peer may have paused during transfer rather than crashed.
            // Keep the channel open for discovery, but retire the old nonce
            // explicitly so a resumed guest can leave its stale loading screen.
            try{
                if(!steam.TryWorldSend(wire.Write(Op.Bye)))Logger.LogWarning("Guest expiry notice refused");
            }catch(Exception e){Logger.LogWarning(e.Message);}
            Logger.LogInfo("Guest lost. Waiting for a fresh handshake.");
            ResetPeerView();
            StopWorld(true);
            link=null;
            StartHandshake(true);
            return;
        }
        if((now-lastWorld>120f && (!wire.Host || wire.Paired)) || (Playing && now-lastWorld>20f))
            throw new TimeoutException("Partner stopped responding");
        if(!wire.Paired){
            // A discovery broadcast can update lastWorld without acknowledging
            // our nonce. It must not keep a guest stuck on Joining forever.
            if(wire.LegacyPeer && now-lastProgress>6f)
                throw new CompatibilityException(PeerProfile.Gap("Your friend",""));
            if(!wire.Host && now-lastProgress>120f)
                throw new TimeoutException("Host did not acknowledge join request");
            return;
        }
        // Receiving heartbeats alone must not mask a stalled world stream.
        if(Playing && now-lastProgress>30f)
            throw new TimeoutException("World updates stopped. Rejoin from the main menu.");
        // A guest considering a fully staged checkpoint has its own, longer
        // limit below.
        // A transfer with no new bytes or ACKs must eventually fail even if
        // the partner keeps sending heartbeats.
        if(!Playing && now-lastProgress>120f &&
           (!checkpoint.Done || (wire.Host && checkpoint.Confirmed<checkpoint.Length)))
            throw new TimeoutException("Host save transfer stopped");
        SendProfile();
        if(!matched){status="Checking game, DLC and mod versions";return;}
        if(wire.Host && !Playing){
            if(saving==null){
                VerifyPartner();
                AttachGuestBag();
                Send(Op.Hello);
                var service=Field(Field(Prop(player,"WorldObject"),"worldObjectService"),"sessionDataService");
                saving=(Task)Call(service,"Save",HostSlot);OpenScene();
            }
            if(!saving.IsCompleted)return;
            if(checkpoint.Length==0){
                saving.GetAwaiter().GetResult();
                if(new FileInfo(tempPath).Length>Checkpoint.Limit)throw new CompatibilityException("This world is larger than the 128 MiB limit for guests");
                checkpoint.Start(File.ReadAllBytes(tempPath));
                lastProgress=now;
                File.Delete(tempPath);
            }
            while(checkpoint.CanSend && now>=nextBlock){
                if(checkpoint.TryQueue(wire,steam.TryWorldSend))continue;
                nextBlock=now+.25f;break;
            }
            status=checkpoint.Confirmed==checkpoint.Length?"Host | waiting for guest to load":"Sending host world";
        }
        if(!wire.Host && loadingGuest && !loaded && player && inWorld){
            if(!readCheckpoint)throw new InvalidOperationException("Guest checkpoint was not opened");
            loaded=true;loadingGuest=false;cancelledLoad=null;checkpoint=null;OpenScene();
            Send(Op.Joined);
            lastProgress=now;
            StartPlay(pending);
        }
        if(!wire.Host && !loadingGuest && !loaded && checkpoint.Done){
            // The guest never opened the world. Free the host here as well.
            if(guestLoadBy==0)guestLoadBy=now+GuestLoadLimit;
            if(now>=guestLoadBy)throw new TimeoutException("Host world was not opened in time. Join again.");
        }
        if(!wire.Host && loadingGuest && !loaded){
            if(guestLoadBy==0)guestLoadBy=now+GuestLoadLimit;
            // The player object can appear shortly after the world does.
            // Ending the session leaves the native load and save lock alone.
            // Entered isolates the world if it still finishes.
            if(now>=guestLoadBy+(inWorld?30:0))
                throw new TimeoutException("Host world took too long to load");
        }
        if(Playing && peerStory && wire.Host)TriggerTick(now);
        if(Playing && peerStory)DialogueTick(now);
        if(Playing)HelpTick(now);
        if(Playing && wire.Host && PumpStatePages(now))return;
        if(Playing && wire.Host && BuildingSync)QueueBuildingRepairs();
        SceneTick(now);
        if(Playing && wire.Host && !statePending && now>=nextState && now>=stateFloor){
            if(ProbeDue(now))PrepareProbe(now);
            SendState(now);statePending=true;nextState=now+.35f;stateFloor=now+.12f;ProbeBuildings(now);
        }
    }
    void SendProfile(){
        if(!sentProfile){
            // Acknowledge their nonce first. An unpaired receiver discards all other packets.
            Send(Op.Hello);Send(Op.Install,peerProfile.Write);sentProfile=true;
        }
    }
    void WorldMessage(Op op,BinaryReader r){
        lastWorld=Time.unscaledTime;
        if(op==Op.Hello || op==Op.ByeAck)return;
        if(op==Op.Install){
            if(!matched){
                SendProfile();
                peerProfile.Match(r);
                matched=BuildingSync=DeltaEnabled=peerStory=true;
                lastProgress=lastWorld;
            }
            return;
        }
        if(op==Op.Bye)throw new IOException("Partner disconnected");
        if(!matched)throw new CompatibilityException("Installation check incomplete");
        if(!Playing){
            if(wire.Host){
                if(op==Op.Ack){
                    int before=checkpoint.Confirmed;
                    checkpoint.Ack(r.ReadInt32());
                    if(checkpoint.Confirmed>before)lastProgress=lastWorld;
                    if(checkpoint.Confirmed==checkpoint.Length)checkpoint.Release();
                }
                if(op==Op.Joined && checkpoint.Done && checkpoint.Confirmed==checkpoint.Offset){
                    checkpoint=null;lastProgress=lastWorld;StartPlay(pending);
                }
            }else if(op==Op.Chunk && !checkpoint.Done){
                checkpoint.Receive(r);
                lastProgress=lastWorld;
                status="Receiving host world";
                if(checkpoint.Done){
                    using(var f=new FileStream(tempPath,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        stagedFile=true;
                        f.Write(checkpoint.Data,0,checkpoint.Offset);
                    }
                    checkpoint.Release();
                    status="World ready | F7 to load trusted host save | F8 cancel";
                }
                // Do not acknowledge the final block until staging succeeded.
                Send(Op.Ack,w=>w.Write(checkpoint.Offset));
            }
            return;
        }
        if(HandleStatePage(op,r))return;
        if(op==Op.BuildFrame){
            if(!BuildingSync || wire.Host)return;
            ulong revision=r.ReadUInt64();
            if(revision<=buildRevision)return;
            if(revision!=buildRevision+1)throw new InvalidDataException("Missing building frame. Rejoin the host.");
            op=(Op)r.ReadByte();
            if(!BuildingLedger.Frame(op))throw new InvalidDataException("Invalid building frame");
            ApplyHostFrame(op,r);
            if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Incomplete building frame");
            buildRevision=revision;
            return;
        }
        if(op==Op.BuildDigest){if(BuildingSync && !wire.Host)ReadBuildingDigest(r);return;}
        if(op==Op.BuildReply){if(BuildingSync && wire.Host)ReadBuildingReply(r);return;}
        if(BuildingLedger.Frame(op)){
            if(!wire.Host && !BuildingSync)ApplyHostFrame(op,r);
            return;
        }
        if(op==Op.Ping){ReadPing(r);return;}
        if(op==Op.Bench){ReadBench(r);return;}
        if(op==Op.BuildHelp){ReadBuildHelp(r);return;}
        if(wire.Host){
            if(op==Op.Trigger){if(peerStory)TriggerPacket(r);return;}
            if(op==Op.Drag){if(FreshPose)HostDrag(r);return;}
            if(op==Op.StateAck){
                if(statePending){
                    sceneWindow.Acknowledge();
                    statePending=false;lastProgress=lastWorld;snapshots++;
                }
                return;
            }
            bool ok;
            switch(op){
                case Op.Trade:ok=HostTrade(r);break;
                case Op.Tool:ok=FreshPose && HostTool(r);break;
                case Op.Drop:ok=FreshPose && HostDrop(r);break;
                case Op.Place:ok=FreshPose && HostPlace(r);break;
                case Op.Use:ok=FreshPose && HostUse(r);break;
                case Op.Move: ok=FreshPose && HostMove(r);break;
                case Op.Buy:HostBuy(r);return;
                case Op.BuildDeposit:ok=FreshPose && HostBuildDeposit(r);break;
                case Op.Craft: ok=FreshPose && HostCraft(r);break;
                case Op.Pickup: ok=FreshPose && HostPickup(r);break;
                default:return;
            }
            note=op+(ok?" accepted":" rejected");nextState=0;
            Send(Op.Result,w=>{w.Write((byte)op);w.Write(ok);});
        }else{
            switch(op){
                case Op.BuyReceipt:ReadBuyReceipt(r);break;
                case Op.Result:{
                    Op result=(Op)r.ReadByte();bool ok=r.ReadBoolean();
#if CT_HARNESS
                    LabResult(result,ok);
#endif
                    ActionFeedback(result,ok?1:2);
                    note=result+(ok?" accepted":" rejected");
                    if(result==Op.BuildDeposit)DepositReply(ok);
                    if(result==Op.Use)UseReply(ok);
                    if(result==Op.Trade || result==Op.Drop)TradeReply(result,ok);
                    if(result==Op.Move){
                        if(ok)RestoreStorage();
                        else{MoveNotice("Move rejected");Logger.LogWarning("Storage move rejected by host");}
                    }
                    break;
                }
                case Op.Removed:RemovePickup(r);break;
                case Op.Story:if(peerStory)StoryPacket(r);break;
                case Op.Dialogue:if(peerStory)DialoguePacket(r);break;
                case Op.City:if(peerStory)CityPacket(r);break;
                case Op.Achievement:AchievementPacket(r);break;
                case Op.Objectives:ObjectivePacket(r);break;
            }
        }
    }
    void ApplyHostFrame(Op op,BinaryReader r){
        switch(op){
            case Op.State:
                ValidateState(r);
                ReadState(r);receivedState=true;lastProgress=lastWorld;snapshots++;Send(Op.StateAck);break;
            case Op.Scene:ScenePacket(r);break;
            case Op.BuildSite:ReadBuildSite(r);break;
        }
    }
}
