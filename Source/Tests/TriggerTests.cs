// In-memory host and guest fixtures. No actual Unity callbacks or game files.
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
namespace UnityEngine {
    public class GameObject {
        public int position;
        public bool activeInHierarchy=true;
        public List<Component> parts=new List<Component>();
        public T Add<T>() where T:Component,new(){
            var c=new T{gameObject=this};parts.Add(c);return c;
        }
        public Component GetComponent(Type t){return parts.FirstOrDefault(t.IsInstanceOfType);}
        public Component GetComponentInParent(Type t){return GetComponent(t);}
        public static implicit operator bool(GameObject o){return o!=null;}
    }
    public class Component {
        public GameObject gameObject;
        public GameObject transform{get{return gameObject;}}
        public Component GetComponent(Type t){return gameObject.GetComponent(t);}
        public Component[] GetComponents(Type t){return gameObject.parts.Where(t.IsInstanceOfType).ToArray();}
        public T[] GetComponents<T>(){return gameObject.parts.OfType<T>().ToArray();}
        public static implicit operator bool(Component o){return o!=null;}
    }
    public class Behaviour:Component {public bool isActiveAndEnabled=true;}
    public class Transform:Component{}
    public class Collider:Component {public bool inside;}
    public static class Time {public static float unscaledTime=1,timeScale=1;}
}
public partial class Plugin:Component {
    partial void TriggerPacket(BinaryReader r);
    partial void TriggerTick(float now);
    partial void FlushGuestVisits(float now);
    partial void InstallTriggerTypes(System.Reflection.Assembly game);
    partial void ClearTriggers();
    partial void RemoveSceneMission(Component wo,ref bool handled);
    class Wire {public bool Host;}
    class Player:Component{}
    class Root:Component { public uint id;public int asset=92; }
    class Sensor:Behaviour {public int triggerObjectType;}
    class Mission:Component {public bool stopped;public void DeleteMission(){stopped=true;}}
    class ActionBase:Component{
        public Sensor trigger;
        public int runs;
        public void TriggerEnter(GameObject who){if(SharedTrigger(this,who))runs++;}
    }
    class Start:ActionBase{
        public Start missionService{get{return this;}}
        public Mission mission=new Mission();
        public bool active;
        public bool IsAtLeastOneMissionActive(Mission m){return active;}
    }
    class Destroy:ActionBase {public List<GameObject> objectsToDestroy=new List<GameObject>();}
    class Talk:ActionBase{public object dialogue=new object();}
    class Spawn:ActionBase {public GameObject prefab;public Transform targetPosition;}
    enum Op{Trigger}
    static Plugin self;
    Wire wire=new Wire();
    bool peerStory=true,CanSyncStory=true,FollowingStory=true,CanRequest=true,Playing=true,Live=true,recording=true;
    bool replayingStory,replaying,loadingGuest,abandonedLoad,receivedState=true;
    bool StoryCurrent(float now){return CanSyncStory;}
    static bool Guest{get{return !self.wire.Host && !self.loadingGuest;}}
    float lastSeen=1;
    int remote,outputs;
    Component player=new GameObject().Add<Player>();
    Type playerType=typeof(Player),woType=typeof(Root);
    HashSet<Component> destroying=new HashSet<Component>(),waiting=new HashSet<Component>();
    Dictionary<uint,Root> roots=new Dictionary<uint,Root>();
    Component Lookup(uint id){Root o;return roots.TryGetValue(id,out o)?o:null;}
    uint NetworkId(Component wo){return ((Root)wo).id;}
    static int Model(Component wo){return ((Root)wo).asset;}
    static object Field(object o,string name){
        if(name=="missionService")return o;
        return AccessTools.Field(o.GetType(),name).GetValue(o);
    }
    static void Call(object o,string name,params object[] args){AccessTools.Method(o.GetType(),name).Invoke(o,args);}
    void StoryError(Exception e){throw e;}
    void MarkProduct(GameObject prefab){outputs++;}
    bool InZone(Collider c,int pos){return c.inside;}
    byte[] wireBytes;
    void Request(Op op,Action<BinaryWriter> write){
        using(var stream=new MemoryStream())using(var w=new BinaryWriter(stream)){write(w);wireBytes=stream.ToArray();}
    }
    void Receive(Plugin guest){
        self=this;
        using(var r=new BinaryReader(new MemoryStream(guest.wireBytes)))TriggerPacket(r);
    }
    Plugin(bool host){
        wire.Host=host;
        startTrigger=typeof(Start);destroyTrigger=typeof(Destroy);spawnTrigger=typeof(Spawn);dialogueTrigger=typeof(Talk);sceneMission=typeof(Mission);
    }
    T Add<T>(uint id)where T:ActionBase,new(){
        var obj=new GameObject();
        var root=obj.Add<Root>();root.id=id;roots.Add(id,root);
        var a=obj.Add<T>();a.trigger=obj.Add<Sensor>();obj.Add<Collider>().inside=true;return a;
    }
    void VisitForTest(ActionBase a){self=this;a.TriggerEnter(player.gameObject);}
    static void Assert(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
    static void Main(){
        // A host fixture is not a guest, so only the abandoned load can block it.
        var late=new Plugin(true);var trap=late.Add<Start>(8);
        late.Playing=late.peerStory=false;late.abandonedLoad=true;late.VisitForTest(trap);
        Assert(trap.runs==0,"cancelled load cannot run a trigger before its world opens");
        late.abandonedLoad=false;late.VisitForTest(trap);
        Assert(trap.runs==1,"solo play keeps native triggers");
        var g=new Plugin(false);var h=new Plugin(true);
        var early=g.Add<Start>(8);var delayed=h.Add<Start>(8);
        g.CanSyncStory=g.CanRequest=g.Playing=g.receivedState=false;g.loadingGuest=true;
        g.VisitForTest(early);g.VisitForTest(early);
        g.Playing=true;g.loadingGuest=false;g.FlushGuestVisits(18);
        g.receivedState=true;g.FlushGuestVisits(25);
        g.CanRequest=true;g.FlushGuestVisits(26);
        Assert(g.pendingVisits.Count==1 && early.runs==0 && g.wireBytes==null,"enter during load waits once for state, pose and a successful story apply");
        g.CanSyncStory=true;g.FlushGuestVisits(27);h.Receive(g);h.TriggerTick(1);
        Assert(g.pendingVisits.Count==0 && early.runs==0 && delayed.runs==1,"first valid sync forwards the held visit through host validation");
        g.wireBytes=null;g.CanRequest=false;
        var gone=g.Add<Start>(9);g.VisitForTest(gone);
        gone.GetComponents<Collider>()[0].inside=false;g.CanRequest=true;g.FlushGuestVisits(1);
        Assert(g.pendingVisits.Count==0 && g.wireBytes==null,"leaving a zone before readiness drops a queued visit");
        g.CanRequest=false;g.VisitForTest(gone);g.FlushGuestVisits(12);
        Assert(g.pendingVisits.Count==0 && g.wireBytes==null && g.triggerNoticeUntil>12,
            "visits expire visibly if host readiness stalls after state");
        for(uint i=10;i<33;i++)g.VisitForTest(g.Add<Start>(i));
        Assert(g.pendingVisits.Count==16,"guest early visit queue is bounded");
        g.ClearTriggers();g.CanRequest=true;g.FlushGuestVisits(1);
        Assert(g.pendingVisits.Count==0 && g.wireBytes==null && g.triggerNotice==null,"no pending visit survives disconnect");
        gone.trigger.triggerObjectType=1;g.VisitForTest(gone);
        Assert(gone.runs==0 && g.wireBytes==null,"unsupported sensors cannot execute guest-only actions");
        g.Playing=false;g.peerStory=false;g.VisitForTest(gone);
        Assert(gone.runs==0 && g.wireBytes==null,"a disconnected guest cannot mutate a loaded world via trigger");
        g.Playing=g.peerStory=true;
        var start=g.Add<Start>(1);var local=h.Add<Start>(1);
        var zone=local.GetComponents<Collider>()[0];zone.inside=false;
        g.VisitForTest(start);h.Receive(g);h.Receive(g);
        Assert(start.runs==0 && h.visits.Count==1,"guest requests one host trigger without local mission actions");
        h.TriggerTick(1);Assert(local.runs==0,"no remote mission start without host collider overlap");
        zone.inside=true;h.TriggerTick(1.2f);h.VisitForTest(local);h.Receive(g);h.TriggerTick(1.3f);
        Assert(local.runs==1 && h.visits.Count==0,"delayed pose completes once even if host enters the same trigger");
        h.ClearTriggers();local.active=true;h.Receive(g);h.TriggerTick(1.4f);
        Assert(local.runs==1,"already running mission cannot be duplicated");
        local.active=false;local.trigger.triggerObjectType=1;h.Receive(g);h.TriggerTick(1.5f);h.TriggerTick(2.1f);
        Assert(local.runs==1 && h.visits.Count==0,"non-player trigger rejected and request expires");
        local.trigger.triggerObjectType=0;h.lastSeen=-2;h.Receive(g);h.TriggerTick(1.1f);h.TriggerTick(2);
        Assert(local.runs==1 && h.visits.Count==0,"stale guest pose cannot activate a host action");
        h.lastSeen=1;h.roots[1].asset++;h.Receive(g);
        Assert(h.visits.Count==0,"mismatched trigger object asset rejected");
        var del=g.Add<Destroy>(2);var remove=h.Add<Destroy>(2);remove.objectsToDestroy.Add(h.player.gameObject);
        g.VisitForTest(del);h.Receive(g);h.TriggerTick(1);
        Assert(remove.runs==0 && del.runs==0,"unregistered destruction target cannot be selected by guest");
        remove.objectsToDestroy[0]=local.gameObject;h.Receive(g);h.TriggerTick(1);
        Assert(remove.runs==1,"registered host-owned removal uses native callback");
        var sp=g.Add<Spawn>(3);var spawn=h.Add<Spawn>(3);spawn.prefab=local.gameObject;
        g.VisitForTest(sp);h.Receive(g);h.TriggerTick(1);
        Assert(spawn.runs==0,"guest spawning at implicit host position refused");
        spawn.targetPosition=new Transform();h.Receive(g);h.TriggerTick(1);h.waiting.Add(local);StoryProduct(spawn);
        Assert(spawn.runs==1 && h.outputs==1,"fixed registered output enters host's scene journal path");
        var mission=local.gameObject.Add<Mission>();bool stopped=false;
        h.RemoveSceneMission(h.roots[1],ref stopped);
        Assert(stopped && mission.stopped,"native mission stop runs before scene destruction");
        var talk=g.Add<Talk>(57);var speech=h.Add<Talk>(57);
        var spot=speech.GetComponents<Collider>()[0];spot.inside=false;
        g.VisitForTest(talk);h.Receive(g);h.TriggerTick(1);
        Assert(talk.runs==0 && speech.runs==0,"guest dialogue visit waits for actual host-side overlap");
        spot.inside=true;h.TriggerTick(1.1f);h.Receive(g);h.TriggerTick(1.2f);
        Assert(speech.runs==1 && talk.runs==0,"guest triggers the host dialogue exactly once");
        g.peerStory=false;g.VisitForTest(start);
        Assert(start.runs==1,"legacy peer preserves vanilla trigger");
        // A guest leaves with a visit on the way, then loads back inside the
        // same marker while the host has already moved on.
        g.peerStory=true;g.ClearTriggers();h.ClearTriggers();h.lastSeen=1;
        var marker=g.Add<Start>(40);var real=h.Add<Start>(40);
        var realZone=real.GetComponents<Collider>()[0];realZone.inside=false;
        g.VisitForTest(marker);h.Receive(g);h.TriggerTick(1);
        Assert(h.visits.Count==1 && real.runs==0,"a visit waits for the guest's position");
        g.ClearTriggers();h.ClearTriggers();realZone.inside=true;h.TriggerTick(1.1f);
        Assert(real.runs==0,"a visit from before leaving cannot start a mission afterwards");
        Action load=()=>{
            g.wireBytes=null;g.CanSyncStory=g.CanRequest=g.Playing=g.receivedState=false;g.loadingGuest=true;
            g.VisitForTest(marker);
        };
        Action enter=()=>{
            g.loadingGuest=false;g.CanSyncStory=g.CanRequest=g.Playing=g.receivedState=true;
            self=g;g.FlushGuestVisits(1);
        };
        load();
        h.VisitForTest(real);real.active=true;
        h.recentTrigger.Clear(); // well past the two second repeat guard
        enter();
        Assert(g.wireBytes!=null && g.pendingVisits.Count==0,"loading inside a marker reports the visit once");
        h.Receive(g);h.TriggerTick(1.2f);
        Assert(real.runs==1 && marker.runs==0 && h.visits.Count==0,"mission the host started during the load is not started again");
        g.ClearTriggers();h.ClearTriggers();load();
        h.roots.Remove(40); // used up while the guest was loading
        enter();h.Receive(g);h.TriggerTick(1.2f);
        Assert(real.runs==1 && marker.runs==0 && h.visits.Count==0,"marker used up during the load cannot run from the old checkpoint");
        h.ClearTriggers();Assert(h.recentTrigger.Count==0 && h.visits.Count==0,"disconnect clears all trigger state");
    }
}
