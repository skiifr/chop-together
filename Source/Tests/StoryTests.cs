// Standalone fixture for the production StorySync / StoryCodec partial.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
namespace UnityEngine {
    public class Component{
        public uint World;public int Asset;public Component WorldObject{get{return this;}}
        public Transform transform=new Transform();
        public static implicit operator bool(Component c){return c!=null;}
        public int GetAssetID(){return Asset;}
    }
    public class Transform{public Vector3 position,eulerAngles;}
    public struct Vector3 {
        public float x,y,z;
        public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
    }
    public struct Quaternion {public static Quaternion Euler(float x,float y,float z){return new Quaternion();}}
    public static class Time{public static float unscaledTime;}
}
// Stand-ins with the game's names, so the production patches install on them.
// "Steam" is a list. Nothing here can reach a real account.
namespace Service.Achievement {
    public enum Achievement{None,FinishedTutorial,BuiltHouse,GotWoodenAxe,KilledChickenKing}
    public class AchievementServiceImpl {
        public HashSet<Achievement> stored=new HashSet<Achievement>();
        public Action<Achievement> unlocked;
        [MethodImpl(MethodImplOptions.NoInlining)] public void OnNewSession(){stored=new HashSet<Achievement>();}
        [MethodImpl(MethodImplOptions.NoInlining)] public void OnSaveGameLoaded(){foreach(var a in stored)unlocked(a);}
        [MethodImpl(MethodImplOptions.NoInlining)] public void Unlock(Achievement a){
            if(!IsAchievementUnlocked(a)){stored.Add(a);unlocked(a);}
        }
        public bool IsAchievementUnlocked(Achievement a){return stored.Contains(a);}
    }
}
namespace Service.Backend {
    public class SteamBackendServiceImpl {
        public readonly List<string> steam=new List<string>();
        public SteamBackendServiceImpl(Service.Achievement.AchievementServiceImpl service){service.unlocked+=OnAchievementUnlocked;}
        [MethodImpl(MethodImplOptions.NoInlining)] void OnAchievementUnlocked(Service.Achievement.Achievement a){if(a!=0)steam.Add(a.ToString());}
    }
}
public partial class Plugin:Component{
    class CheckData{
        public bool done;
        public int currentCount;
        public void SetIsSolved(bool value){done=value;}
    }
    class MissionCheck_DespawnedWorldObject {
        public int currentCount,count=1,groupID;
        public List<Component> worldObjects=new List<Component>();
        public CheckData saveData=new CheckData();
        public ulong GetID(){return 42UL;}
        public CheckData GetSaveData(){return saveData;}
        public bool IsSolved(){return saveData.done;}
        public string text;
        public bool HasUI{get{return true;}}
        public void UpdateLocaOverride(int index,string s){text=s;}
        public void UpdateUI(){}
    }
    class Mission:Component{
        public MissionCheck_DespawnedWorldObject check=new MissionCheck_DespawnedWorldObject();
        public MissionCheck_DespawnedWorldObject[] Checks{get{return new[]{check};}}
        public Services owner;
        public void DeleteMission(){owner.stops++;owner.running.Remove(this);}
    }
    class Audience {
        public int assetID,value;
        public Audience(int id,int amount){assetID=id;value=amount;}
    }
    class Services {
        public Dictionary<int,Audience> targetAudiences=new Dictionary<int,Audience>();
        public int updates,displayedTotal;
        public bool refuseProgress;
        public void ChangeAudienceValue(int id,int delta){
            if(refuseProgress)return;
            targetAudiences[id].value+=delta;
            displayedTotal=targetAudiences.Values.Sum(row=>Math.Min(100,Math.Max(0,row.value)));
            updates++;
        }
        public Services serviceData{get{return this;}}
        public Services missionService{get{return this;}}
        public HashSet<int> unlockedMissionIDs=new HashSet<int>(),availableMissionIDs=new HashSet<int>(),
            unlockedItems=new HashSet<int>(),unlockedRecipes=new HashSet<int>();
        public int recipeEvents,starts,rewards,stops;
        public HashSet<uint> fish=new HashSet<uint>();
        public HashSet<uint> GetWorldObjectIDsForAssetID(int asset){
            if(asset!=-148143538)throw new Exception("wrong plaque target");
            return fish.Count==0?null:fish;
        }
        public List<Mission> running=new List<Mission>();
        public virtual Mission GetMissionPrefab(int id){return id==999?null:new Mission{Asset=id};}
        public Component GetItemPrefab(int id){return new Component{Asset=id};}
        public Component GetRecipe(int id){return new Component{Asset=id};}
        public void UnlockRecipe(Component r){unlockedRecipes.Add(r.Asset);recipeEvents++;}
        public void LockRecipe(Component r){unlockedRecipes.Remove(r.Asset);recipeEvents++;}
        public void LockMission(int id){unlockedMissionIDs.Remove(id);}
        public void UnlockMission(int id){unlockedMissionIDs.Add(id);availableMissionIDs.Add(id);}
        public void MakeMissionAvailable(int id,bool v){if(v)availableMissionIDs.Add(id);else availableMissionIDs.Remove(id);}
        public void UnLockItem(int id,bool v,bool trigger){if(v)unlockedItems.Add(id);else unlockedItems.Remove(id);}
        public List<Mission> GetAllRunningMissions(){return running;}
        public virtual Mission StartMission(Mission prefab,Vector3 p,Quaternion q){
            if(AllowStoryStart())rewards++;
            starts++;var m=new Mission{World=(uint)(1000+starts),Asset=prefab.Asset,owner=this};
            m.transform.position=p;running.Add(m);return m;
        }
    }
    enum Op{Story,City,Achievement}
    class Wire{public bool Host;}
    Wire wire=new Wire();
    static Plugin self;
    bool Playing=true,receivedState=true,peerStory=true,Live=true;
    bool loaded=true,loadingGuest,abandonedLoad,guestLock;
    static bool guestOrphan;
    int snapshots=1; // states the guest has confirmed
    static bool Guest{get{return self.loaded && !self.wire.Host;}}
    object world;
    bool indexDirty;
    System.Collections.IDictionary registry=new Dictionary<uint,Component>();
    object assets,shop;readonly Dictionary<uint,Component> checkpointObjects=new Dictionary<uint,Component>();
    static uint Id(Component c){return c.World;}
    static int Model(Component c){return c.Asset;}
    static object Field(object o,string n){
        if(n=="serviceData" || n=="missionService")return o;
        return AccessTools.Field(o.GetType(),n).GetValue(o);
    }
    static object Call(object o,string n,params object[] args){return AccessTools.Method(o.GetType(),n).Invoke(o,args);}
    static object Prop(object o,string n){return Call(o,"get_"+n);}
    static class Logger {
        public static int lines;
        public static void LogInfo(string msg){lines++;}
        public static void LogWarning(string msg){Console.WriteLine("Story warning: "+msg);}}
    partial void InstallStory(Assembly game,Harmony harmony);
    partial void ClearStory();
    partial void ForgetStoryServices();
    partial void StoryTick(float now);
    partial void StoryPacket(BinaryReader r);
    partial void CityPacket(BinaryReader r);
    partial void AchievementPacket(BinaryReader r);
    // Stand-ins for the scene code, which owns the names of a quest's objects.
    readonly Dictionary<Component,uint[]> questParts=new Dictionary<Component,uint[]>();
    readonly List<string> bound=new List<string>(),started=new List<string>();
    void QuestIds(Component quest,out uint[] names,out int[] models){
        models=null;
        if(questParts.TryGetValue(quest,out names))models=names.Select(id=>(int)(id%100)).ToArray();
    }
    void QuestStarted(Component quest){if(questParts.ContainsKey(quest))started.Add(quest.Asset+"@"+sent);}
    void BindQuest(Component quest,uint[] names,int[] models){bound.Add(quest.Asset+":"+string.Join(",",names)+":"+string.Join(",",models));}
    static void QuestObjectTests(){
        var a=new Services();var b=new Services();
        var host=self=new Plugin(a,true);var guest=new Plugin(b,false);
        var old=new Mission{World=5,Asset=17,owner=a};
        host.checkpointObjects[5]=old;a.running.Add(old);b.running.Add(new Mission{World=5,Asset=17,owner=b});
        host.StoryTick(1);guest.Receive(host.bytes);
        Assert(guest.bound.Count==0 && host.started.Count==0,"a quest from the save brings no object names");
        var live=new Mission{World=6,Asset=18,owner=a};
        a.running.Add(live);host.questParts[live]=new uint[]{0x80000004,0,0x80000009};
        self=host;host.StoryTick(2);
        Assert(host.started.SequenceEqual(new[]{"18@"+host.sent}),"the state of the objects follows the message that starts the quest");
        guest.Receive(host.bytes);guest.Receive(host.bytes);
        Assert(guest.bound.SequenceEqual(new[]{"18:2147483652,0,2147483657:52,0,57"}) && b.starts==1 && !guest.storyFailed,
            "the guest names the objects of a quest once, when it starts");
        Assert(Enumerable.Range(0,host.bytes.Length).All(n=>Bad(host.bytes.Take(n).ToArray())),"truncated object names rejected");
    }
    readonly List<byte[]> medals=new List<byte[]>();
    bool refuseSend;
    byte[] cityBytes;
    int citySent;
    byte[] bytes;
    int sent;
    void Send(Op op,Action<BinaryWriter> write){
        using(var s=new MemoryStream())using(var w=new BinaryWriter(s)){
            write(w);
            if(op==Op.Achievement){if(refuseSend)throw new IOException("send");medals.Add(s.ToArray());return;}
            if(op==Op.City){cityBytes=s.ToArray();citySent++;return;}
            bytes=s.ToArray();sent++;
        }
    }
    public void Receive(byte[] packet){
        self=this;
        using(var r=new BinaryReader(new MemoryStream(packet)))StoryPacket(r);
    }
    void ReceiveCity(byte[] packet){
        self=this;
        using(var r=new BinaryReader(new MemoryStream(packet)))CityPacket(r);
    }
    Plugin(Services services,bool host){
        storyRecipes=storyBoard=assets=shop=services;
        wire.Host=host;storyReady=true;
    }
    static void Assert(bool ok,string label){
        if(!ok)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    static bool Bad(byte[] packet){
        try{using(var r=new BinaryReader(new MemoryStream(packet)))StoryState.Read(r);}
        catch(EndOfStreamException){return true;}
        catch(InvalidDataException){return true;}
        return false;
    }
    // Runs the host at 60 FPS and applies one step at every phase of the
    // half-second capture. Returns the longest and average wait for the send.
    static void StepDelay(string label,Action<Services,int> change,float limit){
        var a=new Services();var host=self=new Plugin(a,true);
        a.running.Add(new Mission{World=5,Asset=17,owner=a});
        int frame=0;float worst=0,total=0;
        const int phases=31;
        Action tick=()=>host.StoryTick(1+ ++frame/60f);
        for(int i=0;i<phases;i++){
            for(int k=0;k<60+i;k++)tick();
            change(a,i);
            int before=host.sent,start=frame;
            var old=host.bytes;
            // The 3 s refresh can be due first, so wait for the new content.
            while(host.sent==before || host.bytes.SequenceEqual(old)){tick();if(frame-start>300)throw new Exception("Lost "+label);}
            float wait=(frame-start)/60f;
            worst=Math.Max(worst,wait);total+=wait;
        }
        Console.WriteLine(label+" delay, longest "+worst.ToString("0.000")+" s, average "+(total/phases).ToString("0.000")+" s");
        Assert(worst<=limit,label+" leaves the host within "+limit+" s");
    }
    static void PromptTests(){
        const float prompt=.12f; // one 0.1 s look plus a frame
        StepDelay("solved check",(a,i)=>a.running[0].check.saveData.done=i%2==0,prompt);
        StepDelay("next mission",(a,i)=>{
            a.running.Clear();a.running.Add(new Mission{World=5,Asset=17,owner=a});
            a.running[0].Asset=20+i;
        },prompt);
        StepDelay("second mission",(a,i)=>a.running.Add(new Mission{World=(uint)(6+i),Asset=17,owner=a}),prompt);
        StepDelay("recipe unlock",(a,i)=>a.unlockedRecipes.Add(i),prompt);
        StepDelay("shop unlock",(a,i)=>a.unlockedItems.Add(i),prompt);
        StepDelay("board unlock",(a,i)=>a.unlockedMissionIDs.Add(i),prompt);
        StepDelay("board availability",(a,i)=>a.availableMissionIDs.Add(i),prompt);
        // Counts alone keep the regular pace. The tracker shows them sooner.
        StepDelay("counter",(a,i)=>a.running[0].check.saveData.currentCount=i+1,.52f);
        FloodTests();
    }
    // Everything flips on every frame for ten seconds, far beyond real play.
    static void FloodTests(){
        var a=new Services();var host=self=new Plugin(a,true);
        var m=new Mission{World=5,Asset=17,owner=a};
        a.running.Add(m);a.targetAudiences[8]=new Audience(8,0);CityReady(a);
        Func<float,float,int> flood=(from,seconds)=>{
            host.sent=0;
            for(int i=0;i<seconds*60;i++){
                m.check.saveData.done=!m.check.saveData.done;m.check.saveData.currentCount=i;
                a.targetAudiences[8].value++;
                // An odd pause keeps samples from always seeing the same flag.
                if(i%7==0)m.check.saveData.done=!m.check.saveData.done;
                host.StoryTick(from+i/60f);
            }
            return host.sent;
        };
        int small=flood(1,10);
        Assert(small>20 && small<=51 && host.citySent>=19 && host.citySent<=21,"constant changes send at most five small stories and two city tables a second");
        for(int id=0;id<4096;id++)a.unlockedItems.Add(id);
        int large=flood(20,10);
        Assert(host.bytes.Length>16000 && large<=22,"a large snapshot never sends more often than the regular pace");
        // The same burst within one look costs one message.
        host.StoryTick(40);host.StoryTick(40.3f);host.sent=0;
        a.running.Clear();a.running.Add(new Mission{World=6,Asset=18,owner=a});a.unlockedRecipes.Add(1);a.unlockedMissionIDs.Add(2);
        for(int i=0;i<24;i++)host.StoryTick(40.31f+i/60f);
        Assert(host.sent==1,"mission change, unlock and board update share one message");
        host.sent=0;for(int i=0;i<60*9;i++)host.StoryTick(41+i/60f);
        Assert(host.sent>=2 && host.sent<=3,"an unchanged story only repeats every three seconds");
    }
    // One quest line with every kind of progress the story stream carries.
    // The host's copy pays out. A guest's copy must never do so.
    class Flag{
        public bool done;
        public void SetIsSolved(bool value){done=value;}
    }
    class Tally:Flag{public int currentCount;}
    class OrderTally:Flag{public int currentOrderAmount;}
    class Goal{
        public ulong id;public int need,count;
        public Flag saveData=new Tally();
        public string text;
        public ulong GetID(){return id;}
        public Flag GetSaveData(){return saveData;}
        public bool IsSolved(){return saveData.done;}
        public bool HasUI{get{return true;}}
        public void UpdateLocaOverride(int index,string s){text=s;}
        public void UpdateUI(){}
        public int Amount{
            get{var f=StoryCounter(saveData);return f==null?0:(int)f.GetValue(saveData);}
            set{StoryCounter(saveData).SetValue(saveData,value);}
        }
        public void Copy(Goal from){
            saveData.done=from.saveData.done;
            if(StoryCounter(saveData)!=null)Amount=from.Amount;
        }
    }
    static class Kind{
        public class MissionCheck_DespawnedWorldObject:Goal{public int currentCount;}
        public class MissionCheck_SpawnedWorldObject:Goal{public int currentCount;}
        public class MissionCheck_WorldObjectGroupCount:Goal{}
        public class MissionCheck_Collect:Goal{}
        public class MissionCheck_ShopOrder:Goal{public MissionCheck_ShopOrder(){saveData=new OrderTally();}}
        public class MissionCheck_PlayerPosition:Goal{public MissionCheck_PlayerPosition(){saveData=new Flag();}}
        public class MissionCheck_InventoryAmount:Goal{public MissionCheck_InventoryAmount(){saveData=new Flag();}}
    }
    class Quest:Mission{
        public Goal[] goals;
        public new Goal[] Checks{get{return goals;}}
    }
    class World:Services{
        public readonly List<int> paid=new List<int>(),begun=new List<int>();
        public World(){for(int id=1;id<4;id++)targetAudiences.Add(id,new Audience(id,0));}
        static Goal[] Goals(int asset){
            Goal[] all=
                asset==101?new Goal[]{new Kind.MissionCheck_DespawnedWorldObject{need=2}}:
                asset==102?new Goal[]{new Kind.MissionCheck_PlayerPosition(),new Kind.MissionCheck_PlayerPosition()}:
                asset==103?new Goal[]{new Kind.MissionCheck_ShopOrder{need=2},new Kind.MissionCheck_Collect{need=3,count=3},
                    new Kind.MissionCheck_WorldObjectGroupCount{need=2},new Kind.MissionCheck_InventoryAmount()}:
                asset==17?new Goal[]{new Kind.MissionCheck_SpawnedWorldObject{need=2}}:
                asset==120?new Goal[]{new Kind.MissionCheck_PlayerPosition()}:new Goal[0];
            for(int i=0;i<all.Length;i++)all[i].id=(ulong)(asset*10+i);
            return all;
        }
        public override Mission GetMissionPrefab(int id){return new Quest{Asset=id,goals=Goals(id)};}
        // The game hands a freed native ID straight to the next object.
        uint FreeId(){uint id=5;while(running.Any(m=>m.World==id))id++;return id;}
        public override Mission StartMission(Mission prefab,Vector3 p,Quaternion q){
            if(AllowStoryStart())begun.Add(prefab.Asset);
            starts++;
            var m=new Quest{World=FreeId(),Asset=prefab.Asset,goals=Goals(prefab.Asset),owner=this};
            running.Add(m);return m;
        }
        void Begin(int asset){StartMission(GetMissionPrefab(asset),new Vector3(),new Quaternion());}
        public void Open(){Begin(101);}
        public Goal At(int asset,int i){return ((Quest)running.Single(m=>m.Asset==asset)).goals[i];}
        public void Tick(){
            foreach(Quest m in running.ToArray()){
                if(!AllowStoryTick())continue;
                foreach(var g in m.goals)if(g.need>0)g.saveData.done=g.Amount>=g.need;
                if(m.goals.All(g=>g.IsSolved()))Solve(m);
            }
        }
        void Solve(Quest m){
            bool again=paid.Contains(m.Asset);
            paid.Add(m.Asset);running.Remove(m);targetAudiences[1+paid.Count%3].value+=10;
            switch(m.Asset){
                case 101:unlockedRecipes.Add(8);Begin(102);break;
                case 102:unlockedItems.Add(6);UnlockMission(17);Begin(103);break;
                case 103:unlockedRecipes.Remove(8);unlockedRecipes.Add(9);MakeMissionAvailable(17,false);Begin(17);break;
                case 17:Begin(again?120:17);break; // the same prefab twice in a row
                case 120:UnlockMission(31);break;
            }
        }
        // What the native save keeps: running missions with their IDs and
        // check data, unlocks and city progress. Never the payout record.
        public World Saved(){
            var copy=new World();
            foreach(Quest m in running){
                var goals=Goals(m.Asset);
                for(int i=0;i<goals.Length;i++)goals[i].Copy(m.goals[i]);
                copy.running.Add(new Quest{World=m.World,Asset=m.Asset,goals=goals,owner=copy});
            }
            copy.unlockedRecipes.UnionWith(unlockedRecipes);copy.unlockedItems.UnionWith(unlockedItems);
            copy.unlockedMissionIDs.UnionWith(unlockedMissionIDs);copy.availableMissionIDs.UnionWith(availableMissionIDs);
            foreach(var row in targetAudiences)copy.targetAudiences[row.Key].value=row.Value.value;
            return copy;
        }
    }
    // Each entry is one thing either player can do to the running quest.
    static readonly Action<World>[] Moves={
        w=>w.At(101,0).Amount=1,w=>w.At(101,0).Amount=2,             // despawned objects, then the next mission
        w=>w.At(102,1).saveData.done=true,w=>w.At(102,1).saveData.done=false, // a stay marker entered and left
        w=>w.At(102,0).saveData.done=true,w=>w.At(102,1).saveData.done=true,  // one-shot marker, then both
        w=>w.At(103,0).Amount=1,w=>w.At(103,0).Amount=2,             // shop orders
        w=>w.At(103,1).Amount=1,w=>w.At(103,1).Amount=5,             // collected, past the goal
        w=>w.At(103,2).Amount=2,w=>w.At(103,2).Amount=1,w=>w.At(103,2).Amount=2, // group count that drops again
        w=>w.At(103,3).saveData.done=true,                           // items held, replaces the mission
        w=>w.At(17,0).Amount=1,w=>w.At(17,0).Amount=2,
        w=>w.At(17,0).Amount=1,w=>w.At(17,0).Amount=2,               // the repeated prefab
        w=>w.At(120,0).saveData.done=true                            // the end, no mission left
    };
    class Visit{
        internal readonly World a=new World();
        internal World b;
        readonly Plugin host,guest;
        internal int next;
        float now=1;
        int stories,cities;
        internal Visit(){
            host=self=new Plugin(a,true);guest=new Plugin(new World(),false);
            CityReady(a);a.Open();
            End();
        }
        internal void Move(int count){
            for(;count>0 && next<Moves.Length;count--){self=host;Moves[next++](a);a.Tick();}
        }
        internal void Run(float seconds){
            for(float end=now+seconds;now<end;){
                now+=.05f;Time.unscaledTime=now;
                self=host;a.Tick();host.StoryTick(now);
                if(host.sent!=stories){stories=host.sent;guest.Receive(host.bytes);}
                if(host.citySent!=cities){cities=host.citySent;guest.ReceiveCity(host.cityBytes);}
                Meddle();
            }
        }
        // Local callbacks still reach the guest's own checks. They may never
        // solve a mission there, whatever part of the session it is in.
        void Meddle(){
            if(b==null)return;
            self=guest;b.Tick();
        }
        void Drift(){
            foreach(Quest m in b.running)foreach(var g in m.goals){g.saveData.done=true;if(g.need>0)g.Amount=g.need;}
            Meddle();
        }
        void End(){
            host.ClearStory();host.checkpointObjects.Clear();host.Playing=host.peerStory=false;
            self=guest;guest.ClearStory();guest.Playing=guest.peerStory=guest.receivedState=false;
        }
        internal void Leave(){
            End();
            Drift(); // still standing in the host's world
            guest.ForgetStoryServices();guest.loaded=false;b=null;
        }
        // The windows of a join in order. Every one lets the host move on.
        internal void Join(Action away,Action transfer,Action load,Action state){
            away();
            host.peerStory=true;host.snapshots=0;
            var file=a.Saved();
            foreach(var m in a.running)host.checkpointObjects[m.World]=m;
            var original=a.running.ToArray();var loaded=file.running.ToArray();
            transfer();
            b=file;guest.storyRecipes=guest.storyBoard=guest.assets=guest.shop=b;
            self=guest;CityReady(b);
            guest.peerStory=guest.loadingGuest=true;
            Meddle();Drift();
            load();
            guest.loadingGuest=false;guest.loaded=guest.Playing=host.Playing=true;
            // A large world needs several pages before the first state applies.
            Run(.4f);state();Run(.4f);
            guest.receivedState=true;host.snapshots=1;
            Run(.3f);
            // Keep a loaded mission only while the host still runs that very
            // one, even if its successor reuses the same prefab and native ID.
            for(int i=0;i<loaded.Length;i++)
                if(b.running.Contains(loaded[i])!=a.running.Contains(original[i]))
                    throw new Exception("Rejoin confused mission "+original[i].Asset+" with another");
        }
        internal void Check(string where){
            Func<World,string> text=w=>string.Join(",",w.unlockedRecipes.OrderBy(x=>x))+"|"+string.Join(",",w.unlockedItems)+"|"+
                string.Join(",",w.unlockedMissionIDs.OrderBy(x=>x))+"|"+string.Join(",",w.availableMissionIDs.OrderBy(x=>x))+"|"+
                string.Join(",",w.targetAudiences.OrderBy(x=>x.Key).Select(x=>x.Value.value));
            Func<World,string> steps=w=>string.Join(" ",w.running.Cast<Quest>().OrderBy(m=>m.Asset).Select(m=>m.Asset+":"+
                string.Join(",",m.goals.Select(g=>g.Amount+(g.IsSolved()?"!":"")))));
            string real=steps(a)+" "+text(a),seen=steps(b)+" "+text(b);
            if(real!=seen)throw new Exception("Rejoin "+where+", host "+real+", guest "+seen);
            foreach(Quest m in b.running)foreach(var goal in m.goals)if(goal.text!=null && goal.text!=(goal.count>0?Math.Min(goal.Amount,goal.count):goal.Amount).ToString())
                throw new Exception("Rejoin "+where+", tracker shows "+goal.text+" for "+goal.Amount);
            if(b.paid.Count!=0 || b.begun.Count!=0)throw new Exception("Rejoin "+where+", guest ran a reward or start action");
            if(guest.storyFailed || guest.cityFailed || host.storyFailed)throw new Exception("Rejoin "+where+", sync failed");
        }
    }
    static void RejoinTests(){
        Action none=()=>{};
        string[] windows={"without a change","after a change while away","after a change during the transfer",
            "after a change while loading","after a change before the first live state","after changes in every window"};
        for(int w=0;w<windows.Length;w++){
            foreach(int count in new[]{1,2,3})for(int point=0;point<=Moves.Length;point++){
                var v=new Visit();
                string where=windows[w]+" at step "+point+", "+count+" at once";
                Action change=()=>v.Move(count);
                v.Join(none,none,none,none);v.Check("first join");
                for(int i=0;i<point;i++){v.Move(1);v.Run(.6f);v.Check("live step "+i);}
                v.Leave();
                v.Join(w==1||w==5?change:none,w==2||w==5?change:none,w==3||w==5?change:none,w==4||w==5?change:none);
                v.Check(where);
                while(v.next<Moves.Length){v.Move(1);v.Run(.6f);v.Check(where+", then step "+v.next);}
                if(!v.a.paid.SequenceEqual(new[]{101,102,103,17,17,120}) || !v.a.begun.SequenceEqual(v.a.paid))
                    throw new Exception(where+" paid "+string.Join(",",v.a.paid));
            }
            Assert(true,"rejoin at every step "+windows[w]+" keeps both quests equal and pays once");
        }
    }
    // One PC's game: its service, its Steam list and its mod.
    class Pc{
        public readonly Service.Achievement.AchievementServiceImpl game=new Service.Achievement.AchievementServiceImpl();
        public readonly Service.Backend.SteamBackendServiceImpl backend;
        public readonly Plugin mod;
        public Pc(bool host){backend=new Service.Backend.SteamBackendServiceImpl(game);mod=new Plugin(new Services(),host);}
        public string Steam{get{return string.Join(",",backend.steam);}}
        public void Load(params Service.Achievement.Achievement[] past){
            self=mod;game.stored=new HashSet<Service.Achievement.Achievement>(past);game.OnSaveGameLoaded();
        }
        public void Earn(Service.Achievement.Achievement a){self=mod;game.Unlock(a);}
        public void Tick(float now){self=mod;mod.StoryTick(now);}
        public void Receive(byte[] packet){
            self=mod;
            using(var r=new BinaryReader(new MemoryStream(packet)))mod.AchievementPacket(r);
        }
    }
    static void AchievementTests(){
        InstallAchievements(typeof(Plugin).Assembly,new Harmony("test.achievements"));
        const Service.Achievement.Achievement tutorial=Service.Achievement.Achievement.FinishedTutorial,
            house=Service.Achievement.Achievement.BuiltHouse,axe=Service.Achievement.Achievement.GotWoodenAxe,
            king=Service.Achievement.Achievement.KilledChickenKing;
        var host=new Pc(true);var guest=new Pc(false);
        host.mod.Playing=host.mod.peerStory=false;
        host.Load(tutorial);host.Earn(house);host.Tick(1);
        Assert(host.Steam=="FinishedTutorial,BuiltHouse" && host.mod.earned.Count==0,"playing alone keeps the game's own achievements and queues nothing");
        // The guest opens the host's checkpoint.
        guest.mod.guestLock=guest.mod.loadingGuest=true;guest.mod.Playing=guest.mod.loaded=guest.mod.receivedState=false;
        guest.Load(tutorial,house);
        Assert(guest.Steam=="","loading the host's world gives the guest none of its past achievements");
        self=null;guestOrphan=true;bool leaked=AllowAchievement();guestOrphan=false;
        Assert(!leaked && AllowAchievement(),"removing the plugin in the host's world keeps achievements blocked, a normal game is free");
        guest.mod.loadingGuest=false;guest.mod.loaded=guest.mod.Playing=true;
        host.mod.Playing=host.mod.peerStory=true;host.mod.snapshots=0;
        host.Tick(2);host.Earn(tutorial);host.Earn(house);host.Tick(3);
        Assert(host.mod.medals.Count==0 && host.mod.earned.Count==0,"an achievement this world already had is never sent");
        host.Earn(axe);host.Tick(4);
        Assert(host.mod.medals.Count==0 && host.mod.earned.Count==1 && host.Steam.EndsWith("GotWoodenAxe"),"one earned while the guest's first state is pending waits, the host keeps its own");
        guest.mod.receivedState=true;host.mod.snapshots=1;host.Tick(5);host.Tick(6);host.Earn(axe);host.Tick(7);
        Assert(host.mod.medals.Count==1,"a live achievement is sent once");
        var packet=host.mod.medals[0];
        foreach(Action<Plugin,bool> gate in new Action<Plugin,bool>[]{(p,on)=>p.receivedState=on,(p,on)=>p.peerStory=on,(p,on)=>p.Playing=on,(p,on)=>p.loaded=on}){
            gate(guest.mod,false);guest.Receive(packet);gate(guest.mod,true);
        }
        Assert(guest.Steam=="","only a guest in the live world accepts an achievement");
        guest.Receive(packet);guest.Receive(packet);
        Assert(guest.Steam=="GotWoodenAxe" && guest.game.stored.Contains(axe),"the guest's own game unlocks exactly the shared achievement, once");
        host.Receive(host.mod.medals[0]);guest.Receive(BitConverter.GetBytes(0));guest.Receive(BitConverter.GetBytes(99));guest.Receive(new byte[2]);
        Assert(guest.Steam=="GotWoodenAxe" && !guest.mod.sharingAchievement,"unknown, empty and truncated achievements unlock nothing");
        guest.Earn(king);
        Assert(guest.Steam=="GotWoodenAxe" && guest.mod.earned.Count==0 && guest.mod.medals.Count==0,"a guest can neither unlock one itself nor send one");
        // The session ends, but the guest still stands in the host's world.
        host.Earn(king);self=host.mod;host.mod.ClearStory();host.mod.Playing=host.mod.peerStory=false;host.Tick(8);
        Assert(host.mod.medals.Count==1 && host.mod.earned.Count==0,"an unsent achievement does not reach a later guest");
        guest.mod.Playing=guest.mod.peerStory=false;guest.Load(tutorial,house,king);
        Assert(guest.Steam=="GotWoodenAxe","the block outlasts the session until the game restarts");
        self=guest.mod;guest.mod.ForgetStoryServices();
        Assert(guest.mod.achievements==null,"leaving the world forgets its achievement service");
        guest.mod.Playing=guest.mod.peerStory=true;guest.Receive(packet);
        Assert(guest.Steam=="GotWoodenAxe" && guest.mod.storyWarning,"a missing achievement service is reported");
        var sender=new Pc(true);sender.Load();sender.mod.refuseSend=true;sender.Earn(house);
        bool failed=false;try{sender.Tick(9);}catch(IOException){failed=true;}
        Assert(sender.Steam=="BuiltHouse" && failed && sender.mod.earned.Count==1,"a failed send ends the session from the tick, after the host's own unlock");
    }
    static void PlaqueTests(){
        var service=new Services();
        var h=self=new Plugin(service,true);
        h.world=service;
        var step=new Mission{Asset=1002953178,World=66,owner=service};
        var target=new Component{Asset=-148143538,World=77};
        var check=step.check;
        check.worldObjects.Add(target);
        service.running.Add(step);
        h.registry[66u]=step;h.registry[77u]=target;
        service.fish.Add(77);
        Action<float> tick=t=>h.StoryTick(t);
        tick(1);tick(5);
        Assert(check.saveData.currentCount==0,"a live Sir still needs a hit");
        service.fish.Clear();tick(6);tick(10);
        Assert(check.saveData.currentCount==0,"a registry disagreement cannot finish the plaque");
        h.registry.Remove(77u);tick(11);
        Assert(check.saveData.currentCount==0,"a single missing sample cannot credit the hit");
        service.fish.Add(77);tick(12);service.fish.Clear();tick(15);
        Assert(check.saveData.currentCount==0,"Sir reappearing cancels a pending repair");
        tick(19);tick(23);
        Assert(check.saveData.currentCount==1 && !check.IsSolved() && service.rewards==0 && service.starts==0,
            "lost plaque removal restored once for native quest tick without replaying rewards");
        check.saveData.currentCount=0;
        Action<float> miss=t=>{tick(t);tick(t+4);};
        step.Asset=123;miss(25);step.Asset=1002953178;
        target.Asset=1;miss(30);target.Asset=-148143538;
        check.count=2;miss(35);check.count=1;
        check.groupID=1;miss(40);check.groupID=0;
        h.registry.Clear();miss(45);h.registry[66u]=step;
        h.wire.Host=false;miss(50);
        Assert(check.saveData.currentCount==0,"other missions, targets, layouts, detached steps and guests cannot get plaque credit");
        h.wire.Host=true;step.Asset=-420661529;tick(60);
        var g=new Plugin(new Services(),false);
        g.Receive(h.bytes);
        Assert(h.boardAssembly && g.boardAssembly,"same active board step selects shared station identity on both peers");
        service.running.Clear();self=h;tick(64);g.Receive(h.bytes);
        Assert(!h.boardAssembly && !g.boardAssembly,"finishing the board step restores normal station identities");
    }
    static void LargeWorld(){
        Func<int,byte[]> encode=n=>{
            var state=new StoryState{Recipes=new HashSet<int>(),Items=new HashSet<int>(),Unlocked=new HashSet<int>(),Available=new HashSet<int>()};
            for(uint i=1;i<=n;i++)state.Running.Add(new StoryState.Mission{World=i,Asset=7,Checks=new[]{new StoryState.Check{Id=i,Count=1}}});
            return state.Encode();
        };
        int read;using(var r=new BinaryReader(new MemoryStream(encode(300))))read=StoryState.Read(r).Running.Count;
        if(read!=300)throw new Exception("Large world lost missions");
        bool refused=false;try{encode(513);}catch(InvalidDataException){refused=true;}
        if(!refused)throw new Exception("Mission list has no limit");
        refused=false;
        try{
            var big=new StoryState{Recipes=new HashSet<int>(),Items=new HashSet<int>(),Unlocked=new HashSet<int>(),Available=new HashSet<int>()};
            for(uint i=1;i<=512;i++)big.Running.Add(new StoryState.Mission{World=i,Checks=new StoryState.Check[80]});
            big.Encode();
        }catch(InvalidDataException){refused=true;}
        if(!refused)throw new Exception("Story too large for one message");
        Console.WriteLine("PASS a world with 300 running missions still syncs its story");
    }
    static void Main(){
        LargeWorld();QuestObjectTests();Logger.lines=0;
        var a=new Services();var b=new Services();
        var host=self=new Plugin(a,true);var guest=new Plugin(b,false);
        var tent=new Mission{World=5,Asset=-77,owner=a};
        var copy=new Mission{World=5,Asset=-77,owner=b};
        tent.check.saveData.currentCount=1;tent.check.saveData.done=true;
        host.checkpointObjects[5]=tent;
        a.running.Add(tent);b.running.Add(copy);a.unlockedRecipes.Add(8);a.unlockedItems.Add(6);
        a.unlockedMissionIDs.Add(17);b.unlockedRecipes.Add(2);
        host.peerStory=false;host.StoryTick(1);
        Assert(host.sent==0 && AllowStoryTick(),"legacy peer and solo host retain vanilla logic");
        host.peerStory=true;host.StoryTick(2);host.StoryTick(3);
        Assert(host.sent==1 && host.bytes!=null,"stable snapshot coalesced");
        var packet=host.bytes;
        Assert(Enumerable.Range(0,packet.Length).All(n=>Bad(packet.Take(n).ToArray())) &&
            Bad(packet.Concat(new byte[]{0}).ToArray()),"truncated and trailing story frames rejected");
        var bad=(byte[])packet.Clone();bad[36]=2;Assert(Bad(bad),"bad solved bit rejected");
        bad=(byte[])packet.Clone();BitConverter.GetBytes(float.NaN).CopyTo(bad,10);
        Assert(Bad(bad) && Bad(new byte[]{255,255}),"invalid pose and mission cap rejected");
        guest.receivedState=false;guest.loaded=false;guest.Playing=false;guest.loadingGuest=true;guest.Receive(packet);
        Assert(!AllowStoryTick() && !AllowStoryStart(),"negotiated checkpoint load cannot run local mission rewards");
        guest.loadingGuest=guest.peerStory=false;guest.abandonedLoad=true;
        Assert(!AllowStoryTick() && !AllowStoryStart(),"cancelled load cannot run local mission rewards before its world opens");
        guest.abandonedLoad=false;guest.peerStory=true;
        guest.loaded=guest.Playing=true;guest.Receive(packet);
        Assert(!AllowStoryTick() && !AllowStoryStart() && !copy.check.IsSolved() && !guest.hasStory,
            "negotiated guest blocks rewards even before the first state without applying early data");
        guest.receivedState=true;guest.Receive(bad);
        Assert(!AllowStoryTick() && guest.storyFailed && !guest.StoryCurrent(0),"invalid first packet grants neither local authority nor readiness");
        guest.storyBoard=null;guest.Receive(packet);
        Assert(!guest.hasStory && !AllowStoryStart(),"missing services cannot enable guest rewards");
        guest.storyBoard=b;
        guest.receivedState=true;guest.Receive(packet);guest.Receive(packet);
        Assert(guest.StoryCurrent(0) && !AllowStoryTick() && copy.check.IsSolved() && copy.check.text=="1" && b.starts==0,
            "host tent credit reaches actual guest check and native row");
        Assert(a.unlockedRecipes.SetEquals(b.unlockedRecipes) && a.unlockedItems.SetEquals(b.unlockedItems) &&
            b.unlockedMissionIDs.Contains(17) && b.availableMissionIDs.Count==0 && b.recipeEvents==2,
            "recipes, shop and mission board reconcile once including automatic availability");
        copy.check.saveData.done=false;copy.check.currentCount=0;copy.check.text="wrong";host.StoryTick(6);guest.Receive(host.bytes);
        Assert(host.sent==2 && copy.check.IsSolved() && copy.check.currentCount==1 && copy.check.text=="1","heartbeat repairs guest drift");
        Assert(Logger.lines==2,"one native log entry per side, no repeated milestone logs on refresh");
        a.running.Clear();
        a.running.Add(new Mission{World=7,Asset=17,owner=a});
        a.running.Add(new Mission{World=8,Asset=17,owner=a});
        host.indexDirty=guest.indexDirty=false;
        host.StoryTick(7);guest.Receive(host.bytes);
        Assert(host.indexDirty,"host refreshes mission stations with the same story change");
        Assert(guest.indexDirty,"mission change invalidates guest station index before next state");
        guest.indexDirty=false;guest.Receive(host.bytes);
        Assert(!guest.indexDirty,"repeated mission state avoids a new scene scan");
        Assert(b.starts==2 && b.stops==1 && b.rewards==0 && b.running.Count==2 &&
            guest.storyInstances[0x80000001]!=guest.storyInstances[0x80000002],"tent stops once, repeated house assets retain separate local identities without rewards");
        a.running.RemoveAt(0);host.StoryTick(8);guest.Receive(host.bytes);
        Assert(guest.indexDirty,"removed quest stations cannot stay cached");
        Assert(b.stops==2 && b.running.Single()==guest.storyInstances[0x80000002],"correct duplicate removed");
        a.running.Clear();a.running.Add(new Mission{World=9,Asset=999,owner=a});
        host.StoryTick(9);guest.Receive(host.bytes);
        Assert(b.running.Count==1 && b.stops==2 && !guest.replayingStory && !guest.StoryCurrent(9),"missing prefab leaves existing mission intact");
        Time.unscaledTime=11;
        Assert(!AllowStoryTick() && !AllowStoryStart(),"a stalled story stream cannot restart local payouts");
        var first=b.running.Single();
        a.running.Clear();a.running.Add(new Mission{World=8,Asset=17,owner=a});
        host.Live=false;host.StoryTick(9.5f);guest.Receive(host.bytes);
        Assert(b.running.Count==1 && b.running.Single()!=first && b.stops==3 && b.rewards==0,
            "recycled native ID never reuses the old mission, even without movement traffic");
        a.running.Clear();host.StoryTick(10);guest.Receive(host.bytes);
        Assert(b.running.Count==0 && !AllowStoryTick(),"empty authoritative mission set clears stale guest mission");
        a.targetAudiences[8]=new Audience(8,114);a.targetAudiences[-3]=new Audience(-3,22);
        b.targetAudiences[-3]=new Audience(-3,35);b.targetAudiences[8]=new Audience(8,0);
        self=host;CityReady(a);self=guest;CityReady(b);
        host.StoryTick(11);host.StoryTick(12);
        var city=host.cityBytes;
        Assert(host.citySent==1 && city.Length==16 && BitConverter.ToInt32(city,0)==-3,"city snapshots are sorted, coalesced and independent of mission changes");
        guest.receivedState=false;guest.ReceiveCity(city);guest.receivedState=true;
        guest.peerStory=false;guest.ReceiveCity(city);guest.peerStory=true;host.ReceiveCity(city);
        Assert(a.updates==0 && b.updates==0,"only a playing guest with story support and initial state accepts city rows");
        guest.ReceiveCity(city.Take(8).ToArray());
        foreach(int badId in new[]{-3,777}){
            var malformed=(byte[])city.Clone();BitConverter.GetBytes(badId).CopyTo(malformed,8);
            guest.ReceiveCity(malformed);
        }
        Assert(b.updates==0 && b.targetAudiences[-3].value==35,"missing, duplicate and unknown audiences reject the complete snapshot");
        b.refuseProgress=true;guest.ReceiveCity(city);
        Assert(guest.cityFailed && !guest.hasCity,"native callback rejection never announces successful city sync");
        b.refuseProgress=false;guest.ReceiveCity(city);guest.ReceiveCity(city);
        Assert(guest.hasCity && !guest.cityFailed && b.updates==2 && b.displayedTotal==122 && b.targetAudiences[8].value==114 && b.rewards==0,"city table refreshes once per change, preserving excess and avoiding rewards");
        a.targetAudiences[8].value=91;host.StoryTick(12.5f);guest.ReceiveCity(host.cityBytes);
        Assert(host.citySent==2 && b.updates==3 && b.displayedTotal==113,"host reductions reconcile from raw progress above the cap");
        b.targetAudiences[-3].value=0;host.StoryTick(16);guest.ReceiveCity(host.cityBytes);
        Assert(host.citySent==3 && b.updates==4 && b.displayedTotal==113,"unchanged host city heartbeat repairs local drift");
        host.ClearStory();host.StoryTick(16.5f);
        Assert(host.citySent==4,"reconnect sends the full city table immediately");
        Assert(guest.StoryCurrent(11) && !guest.StoryCurrent(22) && !AllowStoryTick(),"readiness expires without releasing authority");
        guest.ClearStory();guest.Playing=guest.peerStory=false;
        Assert(!AllowStoryTick() && !AllowStoryStart(),"disconnect cannot start local payouts in a loaded guest world");
        guest.loaded=false;guest.ForgetStoryServices();
        Assert(!guest.hasCity && !guest.hasStory && guest.cityService==null && guest.storyBoard==null && guest.storyRecipes==null,
            "native session exit clears stale city and mission bindings");
        Assert(AllowStoryTick() && guest.storyInstances.Count==0,"native session exit clears authority and identities");
        PromptTests();
        RejoinTests();
        AchievementTests();
        PlaqueTests();
    }
}
