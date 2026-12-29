using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

public partial class Plugin {
    object storyRecipes,storyBoard;
    object cityService;
    float nextCityRefresh;
    byte[] previousCity;
    bool cityWarning;
    bool storyReady,replayingStory,storyWarning;
    float nextStory,nextStoryRefresh,nextStoryProbe,nextCity;
    int storyMark;
    bool hasStory,hasCity,storyFailed,cityFailed;
    float storyAt,cityAt;
    const float StoryTimeout=10f; // three missed refreshes
    partial void FlushGuestVisits(float now);
    string lastMilestone;
    // Keep diagnostics out of the HUD. Counts and IDs are enough to compare
    // progression on two PCs without logging personal settings or save data.
    void TraceStory(StoryState state){
        string summary="missions "+string.Join(",",state.Running.Select(m=>m.World+"/"+m.Asset+
            "["+string.Concat(m.Checks.Select(c=>c.Solved?"1":"0").ToArray())+"]").ToArray())+
            " recipes "+state.Recipes.Count+" shop "+state.Items.Count+" board "+state.Available.Count;
        if(lastMilestone==summary)return;
        lastMilestone=summary;
        Logger.LogInfo("Story "+(wire.Host?"host sent ":"guest applied ")+summary);
    }
    uint nextStoryId=0x80000000;
    readonly Dictionary<Component,uint> hostMissions=new Dictionary<Component,uint>();
    byte[] previousStory;
    readonly Dictionary<uint,Component> storyInstances=new Dictionary<uint,Component>();

    partial void InstallStory(Assembly game,Harmony harmony){
        try{
            var board=game.GetType("Service.MissionBoard.MissionBoardServiceImpl",true);
            var recipe=game.GetType("Service.Recipe.RecipeServiceImpl",true);
            var mission=game.GetType("Service.Mission.Mission",true);
            foreach(string name in new[]{"OnNewSession","OnSaveGameLoaded"}){
                harmony.Patch(AccessTools.Method(board,name),prefix:new HarmonyMethod(typeof(Plugin),"StoryBoard"));
                harmony.Patch(AccessTools.Method(recipe,name),prefix:new HarmonyMethod(typeof(Plugin),"StoryRecipes"));
            }
            // In this game build the base initial-data hook is empty. The
            // Mission override only triggers start actions. Tick is the sole
            // caller of OnSolve and OnFail (and their reward actions).
            harmony.Patch(AccessTools.Method(mission,"OnInitialComponentSaveDataSet"),prefix:new HarmonyMethod(typeof(Plugin),"AllowStoryStart"));
            harmony.Patch(AccessTools.Method(mission,"Tick"),prefix:new HarmonyMethod(typeof(Plugin),"AllowStoryTick"));
            // Both new games and completed asynchronous save loads call this
            // after binding the session's audience data.
            var city=game.GetType("Service.TargetAudience.TargetAudienceServiceImpl",true);
            harmony.Patch(AccessTools.Method(city,"SetupAudiences"),postfix:new HarmonyMethod(typeof(Plugin),"CityReady"));
            InstallAchievements(game,harmony);
            storyReady=true;
        }catch(Exception e){StoryError(e);}
    }
    static void CityReady(object __instance){
        if(!self)return;
        self.cityService=__instance;
        self.previousCity=null;self.hasCity=false;
    }
    static void StoryBoard(object __instance){if(self)self.storyBoard=__instance;}
    static void StoryRecipes(object __instance){if(self)self.storyRecipes=__instance;}
    // Keep mission rewards host-only from consent through native session
    // exit, including a disconnected guest still in the host's world and a
    // cancelled load whose world has not opened yet. The native checkpoint
    // data loaders themselves remain untouched.
    bool FollowingStory {
        get{return abandonedLoad || (loadingGuest && peerStory) || (Guest && (!Playing || (!wire.Host && peerStory)));}
    }
    bool StoryCurrent(float now){
        return CanSyncStory && hasStory && !storyFailed && now-storyAt<=StoryTimeout;
    }
    static bool AllowStoryTick(){return !self || (!self.replayingStory && !self.FollowingStory);}
    static bool AllowStoryStart(){return AllowStoryTick();}

    // Disconnecting the guest doesn't end the host's native save. Only
    // invalidate service bindings when the game actually exits that save.
    partial void ForgetStoryServices(){
        storyRecipes=storyBoard=cityService=achievements=null;
    }
    partial void ClearStory(){
        hasCity=cityFailed=storyFailed=false;storyAt=cityAt=0;
        previousCity=null;nextCityRefresh=0;cityWarning=false;
        missingPlaque=null;boardAssembly=false;
        storyInstances.Clear();previousStory=null;lastMilestone=null;earned.Clear();
        nextStory=nextStoryRefresh=nextStoryProbe=nextCity=0;hasStory=false;nextStoryId=0x80000000;hostMissions.Clear();
        replayingStory=storyWarning=false;
    }
    void StoryError(Exception e){
        if(!storyWarning)Logger.LogWarning("Story sync: "+e.GetBaseException().Message);
        storyWarning=true;
    }
    bool CanSyncStory {
        get{return storyReady && Playing && peerStory && shop!=null && storyBoard!=null && storyRecipes!=null && assets!=null;}
    }
    static HashSet<int> StoryIds(object service,string field){
        return (HashSet<int>)Field(Field(service,"serviceData"),field);
    }
    StoryState StoryUnlocks(){
        return new StoryState{
            Recipes=StoryIds(storyRecipes,"unlockedRecipes"), Items=StoryIds(shop,"unlockedItems"),
            Unlocked=StoryIds(storyBoard,"unlockedMissionIDs"), Available=StoryIds(storyBoard,"availableMissionIDs")
        };
    }
    static List<Component> RunningStory(object service){
        return ((IEnumerable)Call(service,"GetAllRunningMissions")).Cast<Component>().Where(m=>m).ToList();
    }
    static FieldInfo StoryCounter(object data){
        const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
        var field=data.GetType().GetField("currentCount",flags) ?? data.GetType().GetField("currentOrderAmount",flags);
        return field!=null && field.FieldType==typeof(int)?field:null;
    }
    static Array StoryChecks(Component mission){
        return Prop(mission,"Checks") as Array ?? new Component[0];
    }
    uint StoryIdentity(Component m){
        uint key;Component original;
        if(hostMissions.TryGetValue(m,out key))return key;
        key=Id(m);
        // Free IDs are immediately recycled by the vanilla service. Keep saved
        // identities only for exactly the instance that was in the checkpoint.
        if(key==0 || !checkpointObjects.TryGetValue(key,out original) ||
           !ReferenceEquals(original,Prop(m,"WorldObject")))key=checked(++nextStoryId);
        indexDirty=true;
        hostMissions.Add(m,key);
        return key;
    }
    // Sir Worcestershire 05 requires this exact destructible to spawn. Step
    // 06 listens only for its removal, so a hit during the handoff can leave
    // an impossible objective. Reconcile only this one counter on the host.
    const int SmackOffBoard=1002953178,SmackTarget=-148143538;
    // The station may be detached from the mission's transform on spawn.
    bool boardAssembly;
    void BoardState(StoryState state){
        bool active=state.Running.Count(row=>row.Asset==-420661529)==1;
        if(active!=boardAssembly){boardAssembly=active;indexDirty=true;}
    }
    Component missingPlaque;
    float missingSince;
    void CheckPlaque(List<Component> running,float now){
        var previous=missingPlaque;missingPlaque=null;
        if(!Live || world==null || registry==null)return;
        Component step=null;
        foreach(var mission in running){
            if(Model(mission)!=SmackOffBoard)continue;
            if(step)return; // ambiguous mission instances
            step=mission;
        }
        if(!step || !ReferenceEquals(registry[Id(step)],Prop(step,"WorldObject")))return;
        var checks=StoryChecks(step);
        if(checks.Length!=1)return;
        var check=checks.GetValue(0);
        if(check.GetType().Name!="MissionCheck_DespawnedWorldObject" || (bool)Call(check,"IsSolved") ||
            (int)Field(check,"count")!=1 || Convert.ToInt32(Field(check,"groupID"))!=0)return;
        var targets=(IList)Field(check,"worldObjects");
        if(targets.Count!=1 || Model((Component)targets[0])!=SmackTarget)return;
        var data=Call(check,"GetSaveData");
        var counter=StoryCounter(data);
        if(counter==null || (int)counter.GetValue(data)!=0)return;
        var ids=(HashSet<uint>)Call(world,"GetWorldObjectIDsForAssetID",SmackTarget);
        if(ids!=null && ids.Count!=0)return;
        foreach(var entry in registry.Values){
            var obj=entry as Component;
            if(!obj || Model(obj)==SmackTarget)return;
        }
        if(!ReferenceEquals(previous,step))missingSince=now;
        if(now-missingSince<2f){missingPlaque=step;return;}
        // The game's next Tick owns solving, dialogue and the next mission.
        counter.SetValue(data,1);
        Logger.LogInfo("Restored missing Sir Worcestershire board removal");
    }
    StoryState CaptureStory(float now){
        var state=StoryUnlocks();
        var running=RunningStory(Field(shop,"missionService"));
        try{CheckPlaque(running,now);}
        catch(Exception e){StoryError(e);}
        foreach(var stale in hostMissions.Keys.Where(m=>!m || !running.Contains(m)).ToArray()){
            hostMissions.Remove(stale);indexDirty=true;
        }
        foreach(var m in running){
            var p=m.transform.position;var a=m.transform.eulerAngles;
            var checks=StoryChecks(m);
            var row=new StoryState.Mission{
                World=StoryIdentity(m),Asset=Model(m),Pose=new[]{p.x,p.y,p.z,a.x,a.y,a.z},
                Checks=new StoryState.Check[checks.Length]
            };
            for(int i=0;i<checks.Length;i++){
                var check=checks.GetValue(i);var data=Call(check,"GetSaveData");
                var counter=StoryCounter(data);
                row.Checks[i]=new StoryState.Check{
                    Id=(ulong)Call(check,"GetID"),Solved=(bool)Call(check,"IsSolved"),
                    Count=counter==null?StoryState.NoCount:(int)counter.GetValue(data)
                };
            }
            uint[] parts;int[] models;
            QuestIds(m,out parts,out models);
            if(parts!=null){row.Parts=parts;row.Models=models;}
            state.Running.Add(row);
        }
        BoardState(state);
        return state;
    }
    // Mission solve actions run on the host only. The progress table reads
    // a separate service, so replay its values without firing reward actions.
    IDictionary CityRows(){
        var rows=(IDictionary)Field(Field(cityService,"serviceData"),"targetAudiences");
        if(rows.Count<1 || rows.Count>4096)throw new InvalidDataException("Invalid city row count");
        return rows;
    }
    static int CityValue(IDictionary rows,int id){
        var row=rows[id];
        if(row==null || (int)Field(row,"assetID")!=id)throw new InvalidDataException("City audience mismatch");
        return (int)Field(row,"value");
    }
    void CityError(Exception e){
        if(!cityWarning)Logger.LogWarning("City progress: "+e.GetBaseException().Message);
        cityWarning=cityFailed=true;
    }
    void CityTick(float now){
        if(cityService==null)return;
        byte[] current;
        try{
            var rows=CityRows();
            using(var stream=new MemoryStream())
            using(var w=new BinaryWriter(stream)){
                foreach(int id in rows.Keys.Cast<int>().OrderBy(id=>id)){
                    w.Write(id);w.Write(CityValue(rows,id));
                }
                current=stream.ToArray();
            }
        }catch(Exception e){CityError(e);return;}
        if(!cityFailed && now<nextCityRefresh && previousCity!=null && previousCity.SequenceEqual(current))return;
        Send(Op.City,w=>w.Write(current));
        previousCity=current;nextCityRefresh=now+3;
        cityAt=now;hasCity=true;cityFailed=false;
    }
    partial void CityPacket(BinaryReader r){
        if(!Playing || !peerStory || wire.Host || !Guest || !receivedState || cityService==null)return;
        try{
            var rows=CityRows();
            if(r.BaseStream.Length-r.BaseStream.Position!=rows.Count*8)throw new InvalidDataException("City table size differs");
            // Validate every key and signed delta before mutating the local
            // table. Preserve excess above the UI cap for later reductions.
            var targets=new KeyValuePair<int,int>[rows.Count];
            var changes=new List<KeyValuePair<int,int>>();
            int last=0;
            for(int i=0;i<rows.Count;i++){
                int id=r.ReadInt32(),value=r.ReadInt32();
                if(i!=0 && id<=last)throw new InvalidDataException("Invalid city row order");
                last=id;
                targets[i]=new KeyValuePair<int,int>(id,value);
                int delta=checked(value-CityValue(rows,id));
                if(delta!=0)changes.Add(new KeyValuePair<int,int>(id,delta));
            }
            // Native code clamps, recalculates total progress and notifies
            // open row, percentage and sticky-note views.
            foreach(var change in changes)Call(cityService,"ChangeAudienceValue",change.Key,change.Value);
            // Native callbacks may reject or clamp a row. Do not report that
            // table as applied merely because its packet was well formed.
            foreach(var target in targets)
                if(CityValue(rows,target.Key)!=target.Value)throw new InvalidDataException("City progress did not apply");
            cityAt=Time.unscaledTime;hasCity=true;cityFailed=false;
        }catch(Exception e){CityError(e);}
    }
    // The full capture below reflects over every check, so it stays at twice a
    // second. Look more often at only what a finished step changes: which
    // missions run, their ticks and the number of unlocks. Counts can change
    // constantly, and the tracker already shows them to the guest sooner.
    int StoryMark(){
        unchecked{
            int mark=17;
            foreach(var m in RunningStory(Field(shop,"missionService"))){
                mark=mark*31+System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(m);
                foreach(object check in StoryChecks(m))mark=mark*31+((bool)Call(check,"IsSolved")?2:1);
            }
            var ids=StoryUnlocks();
            foreach(var set in new[]{ids.Recipes,ids.Items,ids.Unlocked,ids.Available})mark=mark*31+set.Count;
            return mark;
        }
    }
    bool StoryStepped(float now){
        if(now<nextStoryProbe || !CanSyncStory)return false;
        nextStoryProbe=now+.1f;
        int mark;
        // The regular capture reports a failure and retries at its own pace.
        try{mark=StoryMark();}catch(Exception){return false;}
        if(mark==storyMark)return false;
        storyMark=mark;
        return true;
    }
    partial void StoryTick(float now){
        if(!Playing || !peerStory)return;
        if(!wire.Host){FlushGuestVisits(now);return;}
        // The guest ignores quests until its first state applies. On a large
        // world an earlier message is lost and the repeat comes 3 s later.
        if(snapshots==0)return;
        SendAchievements();
        // The city keeps its own pace, so early story sends cannot flood its table.
        if(now>=nextCity){nextCity=now+.5f;CityTick(now);}
        // Look first, so a regular capture also counts as having seen the step.
        bool stepped=StoryStepped(now);
        if(!stepped && now<nextStory)return;
        nextStory=now+.5f;
        if(!CanSyncStory)return;
        byte[] current;StoryState state;
        try{state=CaptureStory(now);current=state.Encode();}
        catch(Exception e){storyFailed=true;StoryError(e);return;}
        bool same=previousStory!=null && previousStory.SequenceEqual(current);
        if(!storyFailed && now<nextStoryRefresh && same)return;
        Send(Op.Story,w=>w.Write(current));
        foreach(var m in hostMissions.Keys)QuestStarted(m);
        // A flapping check must not crowd the reliable channel. Early sends stop
        // at 5 a second or 20 KB/s. Past that the regular pace takes over.
        if(!same)nextStoryProbe=now+Math.Max(.2f,current.Length/20480f);
        previousStory=current;nextStoryRefresh=now+3;
        storyAt=now;hasStory=true;storyFailed=false;TraceStory(state);
    }
    partial void StoryPacket(BinaryReader r){
        if(!CanSyncStory || wire.Host || !Guest || !receivedState)return;
        try{
            var state=StoryState.Read(r);
            replayingStory=true;
            ApplyStory(state);
            storyAt=Time.unscaledTime;hasStory=true;storyFailed=false;
            TraceStory(state);
        }catch(Exception e){storyFailed=true;StoryError(e);}
        finally{replayingStory=false;}
    }
    Component StoryPrefab(int id){
        var lookup=AccessTools.Method(assets.GetType(),"GetMissionPrefab",new[]{typeof(int)});
        var prefab=lookup.Invoke(assets,new object[]{id}) as Component;
        if(!prefab || Model(prefab)!=id)throw new InvalidDataException("Missing mission "+id);
        return prefab;
    }
    void SyncStoryUnlocks(StoryState local,StoryState target){
        // Validate all additions before changing the guest's live services.
        foreach(int id in target.Unlocked.Except(local.Unlocked).Union(target.Available.Except(local.Available)))StoryPrefab(id);
        var recipes=new Dictionary<int,object>();
        foreach(int id in target.Recipes.Except(local.Recipes).Concat(local.Recipes.Except(target.Recipes))){
            var recipe=Call(assets,"GetRecipe",id);
            if(recipe==null || (int)Call(recipe,"GetAssetID")!=id)throw new InvalidDataException("Missing recipe "+id);
            recipes.Add(id,recipe);
        }
        foreach(int id in target.Items.Except(local.Items)){
            var item=Call(assets,"GetItemPrefab",id) as Component;
            if(!item || Model(item)!=id)throw new InvalidDataException("Missing item "+id);
        }
        StoryState.Reconcile(local.Recipes,target.Recipes,(id,on)=>Call(storyRecipes,on?"UnlockRecipe":"LockRecipe",recipes[id]));
        StoryState.Reconcile(local.Items,target.Items,(id,on)=>
            AccessTools.Method(shop.GetType(),"UnLockItem",new[]{typeof(int),typeof(bool),typeof(bool)}).Invoke(shop,new object[]{id,on,false}));
        StoryState.Reconcile(local.Unlocked,target.Unlocked,(id,on)=>Call(storyBoard,on?"UnlockMission":"LockMission",id));
        // UnlockMission can itself change availability, so compute the delta last.
        StoryState.Reconcile(local.Available,target.Available,(id,on)=>Call(storyBoard,"MakeMissionAvailable",id,on));
    }
    static void ApplyStoryChecks(Component mission,StoryState.Check[] expected){
        Array checks=StoryChecks(mission);
        if(checks.Length!=expected.Length)throw new InvalidDataException("Mission checks differ");
        for(int i=0;i<checks.Length;i++){
            var check=checks.GetValue(i);var data=Call(check,"GetSaveData");
            var counter=StoryCounter(data);var value=expected[i];
            // GetID is the same stable ID used by Mission.OnComponentSaveDataLoaded.
            if((ulong)Call(check,"GetID")!=value.Id)throw new InvalidDataException("Mission check identity differs");
            if((counter!=null)!=(value.Count!=StoryState.NoCount))throw new InvalidDataException("Mission counter differs");
            bool countChanged=counter!=null && (int)counter.GetValue(data)!=value.Count;
            bool solvedChanged=(bool)Call(check,"IsSolved")!=value.Solved;
            // Local event callbacks can update the saved value without the
            // cache or localization override while the guest tick is gated.
            if(counter==null && !solvedChanged)continue;
            // The native staySolved guard is local. A guest-only position hit
            // must also be reversible when the host never credited that hit.
            if(solvedChanged)Call(data,"SetIsSolved",value.Solved);
            if(countChanged)counter.SetValue(data,value.Count);
            if(counter!=null){
                // These five checks use the first localization override. Two
                // additionally cache the displayed value outside their save.
                int display=value.Count;
                switch(check.GetType().Name){
                    case "MissionCheck_DespawnedWorldObject":
                    case "MissionCheck_SpawnedWorldObject":
                        AccessTools.Field(check.GetType(),"currentCount").SetValue(check,value.Count);
                        Call(check,"UpdateLocaOverride",0,display.ToString());
                        break;
                    case "MissionCheck_Collect":
                        display=Math.Min(Math.Abs(display),Math.Abs((int)Field(check,"count")));
                        goto case "MissionCheck_WorldObjectGroupCount";
                    case "MissionCheck_ShopOrder":
                    case "MissionCheck_WorldObjectGroupCount":
                        Call(check,"UpdateLocaOverride",0,display.ToString());
                        break;
                }
            }
            if((bool)Prop(check,"HasUI"))Call(check,"UpdateUI");
            if((bool)Call(check,"IsSolved")!=value.Solved || (counter!=null && (int)counter.GetValue(data)!=value.Count))
                throw new InvalidDataException("Mission check did not apply");
        }
    }
    void ApplyStory(StoryState state){
        object service=Field(shop,"missionService");
        var unmatched=RunningStory(service);
        var next=new Dictionary<uint,Component>();
        var prefabs=new Dictionary<int,Component>();
        // First reserve all known and checkpoint identities. Never reassign a
        // live instance simply because two missions share the same prefab.
        foreach(var row in state.Running){
            Component current;
            if(!storyInstances.TryGetValue(row.World,out current) || !current || !unmatched.Contains(current) || Model(current)!=row.Asset)
                current=row.World>=0x80000000?null:unmatched.FirstOrDefault(m=>Id(m)==row.World && Model(m)==row.Asset && !storyInstances.ContainsValue(m));
            if(!current)continue;
            if(StoryChecks(current).Length!=row.Checks.Length)throw new InvalidDataException("Mismatched mission layout");
            unmatched.Remove(current);next.Add(row.World,current);
        }
        foreach(var row in state.Running)
            if(!next.ContainsKey(row.World) && !prefabs.ContainsKey(row.Asset))prefabs.Add(row.Asset,StoryPrefab(row.Asset));
        // Mission prefabs can contain their own crafting stations (Sir's
        // replacement board). Refresh before the next machine snapshot.
        if(prefabs.Count!=0 || unmatched.Count!=0)indexDirty=true;
        SyncStoryUnlocks(StoryUnlocks(),state);
        foreach(var row in state.Running){
            Component current;
            if(!next.TryGetValue(row.World,out current)){
                var prefab=prefabs[row.Asset];var p=row.Pose;
                var start=AccessTools.Method(service.GetType(),"StartMission",new[]{prefab.GetType(),typeof(Vector3),typeof(Quaternion)});
                current=start.Invoke(service,new object[]{prefab,new Vector3(p[0],p[1],p[2]),Quaternion.Euler(p[3],p[4],p[5])}) as Component;
                if(!current)throw new InvalidOperationException("Unable to start mission "+row.Asset);
                // Reserve immediately so a failed check update cannot spawn a
                // second copy on retry. Local world IDs are assigned by Unity.
                storyInstances[row.World]=current;
                next.Add(row.World,current);
                if(row.Parts.Length!=0)BindQuest(current,row.Parts,row.Models);
            }
            ApplyStoryChecks(current,row.Checks);
        }
        // DeleteMission only stops/unregisters the instance. Calling OnSolve,
        // OnFail or Trigger here would distribute rewards a second time.
        foreach(var old in unmatched)if(old)Call(old,"DeleteMission");
        storyInstances.Clear();
        foreach(var pair in next)storyInstances.Add(pair.Key,pair.Value);
        var live=RunningStory(service);
        var unlocked=StoryUnlocks();
        if(live.Count!=next.Count || next.Values.Any(m=>!m || !live.Contains(m)) ||
            !unlocked.Recipes.SetEquals(state.Recipes) || !unlocked.Items.SetEquals(state.Items) ||
            !unlocked.Unlocked.SetEquals(state.Unlocked) || !unlocked.Available.SetEquals(state.Available))
            throw new InvalidDataException("Mission state did not apply");
        BoardState(state);
    }
}
