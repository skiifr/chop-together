// Offline fixture only. Compile with LiveScene.cs and WorldProtocol.cs in isolation.
using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UnityEngine {
    public partial class Object {
        public bool deleted;
        public static implicit operator bool(Object o){return o!=null && !o.deleted;}
        public static Object[] FindObjectsOfType(Type t){return new Object[0];}
    }
    public partial class GameObject:Object {
        public List<Component> parts=new List<Component>();
        public bool activeInHierarchy=true;
        public Transform transform=new Transform();
        public Component GetComponent(Type t){return parts.FirstOrDefault(t.IsInstanceOfType);}
        public T Add<T>() where T:Component,new(){
            T c=new T{gameObject=this};parts.Add(c);return c;
        }
    }
    public partial class Component:Object{
        public GameObject gameObject;
        public Transform transform {get{return gameObject.transform;}}
        public Component GetComponent(Type t){return gameObject.GetComponent(t);}
        public T GetComponent<T>()where T:Component{return (T)GetComponent(typeof(T));}
    }
    public partial struct Vector3 {
        public float x,y,z;
        public Vector3(float a,float b,float c){x=a;y=b;z=c;}
        public float sqrMagnitude {get{return x*x+y*y+z*z;}}
        public static Vector3 operator-(Vector3 a,Vector3 b){return new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);}
        public static float Distance(Vector3 a,Vector3 b){return (float)Math.Sqrt((a-b).sqrMagnitude);}
    }
    public partial struct Quaternion {
        public Vector3 eulerAngles;
        public static Quaternion Euler(Vector3 a){return new Quaternion{eulerAngles=a};}
        public static float Angle(Quaternion a,Quaternion b){return Vector3.Distance(a.eulerAngles,b.eulerAngles);}
    }
    public partial class Transform:Component{
        public Vector3 position,lossyScale=new Vector3(1,1,1);
        public Quaternion rotation;
        public Vector3 eulerAngles{get{return rotation.eulerAngles;}}
        public Transform parent;
        public bool IsChildOf(Transform t){for(var p=this;p!=null;p=p.parent)if(p==t)return true;return false;}
        public void SetPositionAndRotation(Vector3 v,Quaternion q){position=v;rotation=q;}
    }
    public class Rigidbody:Component{
        public bool delayed,isKinematic;
        public Vector3 velocity,angularVelocity;
        Vector3 pending;
        public Vector3 position{get{return delayed?pending:transform.position;}set{if(delayed)pending=value;else transform.position=value;}}
        public Quaternion rotation{get{return transform.rotation;}set{transform.rotation=value;}}
    }
}

public partial class Plugin:Component {
    static Plugin self;
    Wire wire;
    Component player;
    Type collectType=typeof(StackItem),playerType=typeof(Player),healthType=typeof(Health),
         inventoryType=typeof(Storage),crafterType=typeof(Machine),kindType=typeof(Kind);
    MethodInfo getHealth=typeof(Health).GetProperty("CurrentHealth").GetGetMethod();
    bool indexDirty,Playing=true,Live=true,BuildingSync=true;
    partial void ScenePressure(ref bool busy);
    partial void PrepareProbe(float now);
    partial void HoldingRoot(ref bool holding);
    partial void SceneRoom(ref int frames);
    int sceneRoom=28;
    // Off here so the older checks keep asserting direct placement. GlideTests turns it on.
    bool smooth;
    partial void SmoothItems(ref bool on){on=smooth;}
    partial void SceneRoom(ref int frames){frames=sceneRoom;}
    partial void GuestDragged(uint id,bool released);
    readonly List<string> guestDrags=new List<string>();
    partial void GuestDragged(uint id,bool released){guestDrags.Add(id+(released?" released":" held"));}
    bool CanRequest{get{return Playing && !wire.Host;}}
    Vector3 remote=new Vector3();
    
    static object Call(object o,string name,params object[] args){return AccessTools.Method(o.GetType(),name).Invoke(o,args);}
    static object Field(object o,string name){return AccessTools.Field(o.GetType(),name).GetValue(o);}
    static object Prop(object o,string name){return AccessTools.PropertyGetter(o.GetType(),name).Invoke(o,null);}
    static void Set(object o,string name,object value){AccessTools.PropertySetter(o.GetType(),name).Invoke(o,new[]{value});}
    static uint Id(Component c){return c.GetComponent<WorldObject>().id;}
    static int Model(Component c){return c.GetComponent<WorldObject>().asset;}
    static void WritePosition(BinaryWriter w,Vector3 v){w.Write(v.x);w.Write(v.y);w.Write(v.z);}
    static Vector3 ReadPosition(BinaryReader r){
        var p=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
        if(!(p.sqrMagnitude<1e11f))throw new InvalidDataException();
        return p;
    }
    partial class Log{
        public int rejected;
        public Func<string,bool> quiet;
        public void LogWarning(string message){
            if(quiet!=null && quiet(message))return;
            if(message.StartsWith("Drop rejected:"))return;
            if(message.StartsWith("Placement rejected: ")){rejected++;return;}
            throw new Exception(message);
        }
    }
    Log Logger=new Log();
    partial class WorldObject:Component{
        public uint id;
        public int asset;
        public uint GetWorldObjectID(){return id;}
        public List<WorldObject> childWorldObjects=new List<WorldObject>();
        public Scene worldObjectService=new Scene();
    }
    class Player:Component{public WorldObject WorldObject{get{return GetComponent<WorldObject>();}}}
    class StackItem:Component{public static bool throwSet;int n;public int Amount{get{return n;}set{n=value;if(throwSet)throw new Exception("amount listener");}}}
    class Storage:Component{public Bag inventory=new Bag();}
    class Machine:Component{}
    class Product {public GameObject[] outputGameObject=new[]{Make(9,0)};}
    partial class Item:Component{}
    class Furniture:Component{public List<Machine> subFurnitureSlots=new List<Machine>();}
    class Drag:Component{
        bool dragging;
        public bool IsDragging{
            get{return dragging;}
            set{dragging=value;DragChanged(this,value);}
        }
    }
    enum Kind{Standard,Other}
    partial class Health:Component{
        public int CurrentHealth{get;set;}
        public Action onZero;
        public void SetHealth(int value,Kind kind){CurrentHealth=value;if(value==0 && onZero!=null)onZero();}
    }
    static GameObject Make(int asset,uint id){
        var obj=new GameObject();
        var wo=obj.Add<WorldObject>();wo.asset=asset;wo.id=id;
        if(asset==1){obj.Add<Item>();obj.Add<StackItem>();obj.Add<Drag>();obj.Add<Rigidbody>();}
        if(asset==2){obj.Add<Machine>();obj.Add<Storage>();}
        if(asset==1 || asset==2)obj.Add<BoxCollider>().center=new Vector3(0,.5f,0);
        if(asset==3)obj.Add<Player>();
        if(asset==10)obj.Add<BoxCollider>();
        if(asset==11){
            var child=Make(2,id+1000);
            obj.Add<Furniture>().subFurnitureSlots.Add((Machine)child.GetComponent(typeof(Machine)));
        }
        if(asset!=9 && asset!=10)obj.Add<Health>().CurrentHealth=10;
        return obj;
    }
    partial class Scene{
        public Hashtable worldObjectsDict=new Hashtable();
        public Scene assetService;
        public Scene(){assetService=this;}
        public GameObject GetWorldObjectPrefab(int asset){return Make(asset,0);}
        public WorldObject CreateWorldObjectInstance(int asset,Vector3 v,Quaternion q,Vector3 scale,object parent,bool save,object mods){
            // Guest's native ID intentionally differs from the host's and is reused after removal.
            var obj=Make(asset,81);obj.transform.SetPositionAndRotation(v,q);obj.transform.lossyScale=scale;
            if(asset==2)obj.transform.position=new Vector3(0,10,0); // simulate snap during Awake
            var wo=obj.GetComponent(typeof(WorldObject)) as WorldObject;
            worldObjectsDict[wo.id]=wo;Spawned(wo);return wo;
        }
        public bool badDrop;
        public Item CreateItemInstance(int asset,Vector3 v,Quaternion q,Vector3 scale,object parent,bool saved,bool collect,object mods){
            var item=CreateWorldObjectInstance(asset,v,q,scale,parent,saved,mods).GetComponent<Item>();
            if(badDrop)throw new Exception("spawn listener");return item;
        }
        public bool deferred;
        public int despawnCount;
        readonly Queue<GameObject> pending=new Queue<GameObject>();
        public void DestroyInstance(GameObject obj){
            Component entered=null;
            if(!BeginDespawn(this,obj,ref entered))return;
            // The game fires onWorldObjectDespawned now and unregisters at
            // OnDestroy later. Simulate both immediate and frame-end variants.
            despawnCount++;
            pending.Enqueue(obj);
            EndDespawn(null,entered);
            if(!deferred)Flush();
        }
        public void Flush(){while(pending.Count!=0)Unregister(pending.Dequeue());}
        void Unregister(GameObject obj){
            var wo=obj.GetComponent(typeof(WorldObject)) as WorldObject;
            Gone(wo);worldObjectsDict.Remove(wo.id);obj.deleted=true;
            foreach(var c in obj.parts)c.deleted=true;
        }
    }
    Plugin(bool host){
        self=this;wire=new Wire(host,host?1:2);
        woType=typeof(WorldObject);itemType=typeof(Item);dragType=typeof(Drag);furnitureType=typeof(Furniture);
        player=(Player)Make(3,100).GetComponent(typeof(Player));
        createWorld=typeof(Scene).GetMethod("CreateWorldObjectInstance");
        OpenScene();indexDirty=false;
    }
    readonly Queue<byte[]> outbox=new Queue<byte[]>();
    static byte[] Encode(Action<BinaryWriter> write){
        using(var m=new MemoryStream())using(var w=new BinaryWriter(m)){write(w);return m.ToArray();}
    }
    bool refuseScene;
    bool TrySceneFrame(Action<BinaryWriter> write){
        var bytes=Encode(write);
        if(refuseScene)return false;
        outbox.Enqueue(bytes);return true;
    }
    void Send(Op op,Action<BinaryWriter> write){
        if(op==Op.BuildSite){sitePackets.Enqueue(Encode(write));return;}
        if(op==Op.Use){uses.Enqueue(Encode(write));return;}
        if(op!=Op.Scene && op!=Op.Drag)throw new Exception("Unexpected message");
        outbox.Enqueue(Encode(write));
    }
    void Request(Op op,Action<BinaryWriter> write){Send(op,write);}
    void Pump(Plugin other,float now){
        self=this;SceneTick(now);Deliver(other);
    }
    void Deliver(Plugin other){
        self=other;
        while(sitePackets.Count>0)using(var r=new BinaryReader(new MemoryStream(sitePackets.Dequeue())))other.ReadBuildSite(r);
        while(outbox.Count>0){
            using(var r=new BinaryReader(new MemoryStream(outbox.Dequeue()))){
                if(wire.Host)other.ScenePacket(r);else other.HostDrag(r);
                if(r.BaseStream.Position!=r.BaseStream.Length)throw new Exception("Trailing bytes");
            }
        }
    }
    static void Assert(bool valid,string test){if(!valid)throw new Exception(test);Console.WriteLine("PASS "+test);}
    static void Reject(SceneChange e){
        try{using(var r=new BinaryReader(new MemoryStream(Encode(e.Write))))SceneChange.Read(r);}
        catch(InvalidDataException){return;}
        throw new Exception("Invalid scene event accepted");
    }
    static void LifecycleTests(){
        var h=new Plugin(true);var g=new Plugin(false);
        var host=(Scene)h.world;var guest=(Scene)g.world;
        var tent=Make(4,41);var wo=tent.GetComponent(typeof(WorldObject));
        var plain=Make(9,42);var remotePlain=Make(9,42);
        guest.worldObjectsDict[41u]=wo;
        host.worldObjectsDict[42u]=plain.GetComponent(typeof(WorldObject));
        guest.worldObjectsDict[42u]=remotePlain.GetComponent(typeof(WorldObject));
        self=h;h.CloseScene();h.OpenScene();self=g;g.CloseScene();g.OpenScene();
        guest.deferred=true;
        wo.GetComponent<Health>().onZero=()=>guest.DestroyInstance(tent);
        var removal=new SceneChange{op=Change.Remove,id=41,asset=4};
        g.ApplyScene(new SceneChange{op=Change.Health,id=41,asset=4,health=0});
        g.ApplyScene(removal);guest.DestroyInstance(tent);
        Assert(guest.despawnCount==1 && wo && g.destroying.Count==1,"tent destruction by zero health plus removal dispatches once before OnDestroy");
        guest.Flush();
        Assert(!wo && !g.Lookup(41) && g.destroying.Count==0,"end-of-frame unregistration retires the tent");
        var replacement=Make(4,41).GetComponent(typeof(WorldObject));
        guest.worldObjectsDict[41u]=replacement;
        g.ApplyScene(removal);
        Assert(replacement && g.NetworkId(replacement)==0 && guest.despawnCount==1,"stale removal cannot delete a replacement with the same asset and native ID");
        self=h;host.DestroyInstance(plain);h.Pump(g,1);guest.Flush();
        Assert(!remotePlain && guest.despawnCount==2,"trigger removal reaches plain saved scenery without health");
        var spawn=new SceneChange{op=Change.Spawn,id=Dynamic+1,asset=1,health=10,amount=1,scale=new Vector3(1,1,1)};
        g.ApplyScene(spawn);var pick=g.Lookup(spawn.id);
        guest.DestroyInstance(pick.gameObject);
        Assert(g.Despawning(pick.GetComponent<StackItem>()) && !g.Despawning(replacement),
               "despawn gate resolves the exact WorldObject from another component on the same object");
        g.ApplyScene(new SceneChange{op=Change.Remove,id=spawn.id,asset=1});
        guest.Flush();g.ApplyScene(spawn);
        Assert(guest.despawnCount==3 && !pick && !g.Lookup(spawn.id),"pickup plus removal cannot double-despawn or resurrect a consumed drop");
        spawn.id++;g.ApplyScene(spawn);var next=g.Lookup(spawn.id);
        Assert(next && Id(next)==81 && g.NetworkId(next)==spawn.id,"fresh drop can reuse a retired native slot");
        Component token=null;
        bool entered=BeginDespawn(guest,next.gameObject,ref token);var error=new Exception();
        Assert(entered && token==next && EndDespawn(error,token)==error && !g.destroying.Contains(next),"failed despawn preserves the exception and permits retry");
        guest.DestroyInstance(next.gameObject);guest.Flush();
        Assert(guest.despawnCount==4,"next lifetime can be removed once");
        self=h;
        var transient=Make(1,94);var transientWO=transient.GetComponent(typeof(WorldObject));
        host.worldObjectsDict[94u]=transientWO;Spawned(transientWO);
        Assert(h.NetworkId(transientWO)==0 && !h.Lookup(94),"unpublished pickup never uses a host-only native ID");
        host.DestroyInstance(transient);h.Pump(g,2);
        Assert(h.serial==Dynamic && g.latestSpawn==Dynamic+2,"pickup removed before first tick cannot leak a spawn");
        var unrelated=Make(4,93);
        Assert(BeginDespawn(guest,unrelated,ref token) && token==null &&
            BeginDespawn(guest,unrelated,ref token) && token==null,"untracked despawns are untouched");
        g.CloseScene();h.CloseScene();
        Assert(BeginDespawn(guest,replacement.gameObject,ref token) && token==null && g.retiredNative.Count==0 &&
            g.latestSpawn==0,"solo play bypasses guard and scene reset clears retired IDs");
    }
    // A quest that starts during the visit brings its own objects, detached and
    // with native IDs that differ between the two PCs.
    static void QuestTests(){
        var h=new Plugin(true);var g=new Plugin(false);
        h.questType=g.questType=typeof(Mission);
        Func<Plugin,uint,WorldObject> start=(peer,first)=>{
            var quest=Make(9,first);quest.Add<Mission>();
            var root=(WorldObject)quest.GetComponent(typeof(WorldObject));
            foreach(int asset in new[]{4,1,9,2}){
                var part=(WorldObject)Make(asset,++first).GetComponent(typeof(WorldObject));
                root.childWorldObjects.Add(part);peer.registry[part.id]=part;
            }
            peer.registry[root.id]=root;return root;
        };
        self=h;var a=start(h,500);Spawned(a);
        var tree=a.childWorldObjects[0];var crate=a.childWorldObjects[1];
        Assert(a.childWorldObjects.All(x=>h.NetworkId(x)>Dynamic && h.Lookup(h.NetworkId(x))==x),"objects of a quest that starts during the visit get shared names at once");
        // The guest has not heard of the quest yet.
        tree.GetComponent<Health>().CurrentHealth=7;HealthResult(tree.GetComponent<Health>(),7,0);crate.transform.position=new Vector3(4,5,6);
        ((Scene)h.world).DestroyInstance(a.childWorldObjects[2].gameObject);h.Pump(g,1);
        uint[] names;int[] models;
        h.QuestIds(a.GetComponent<Mission>(),out names,out models);
        Assert(names.Length==4 && names[2]==0 && names[0]==h.NetworkId(tree) && models[0]==4 && models[3]==2,"the start message names what is left of the quest, in prefab order");
        self=g;var b=start(g,300);Spawned(b);
        Assert(g.NetworkId(b.childWorldObjects[0])==301,"before that the guest only has its own native IDs");
        g.BindQuest(b.GetComponent<Mission>(),names,models);
        Assert(g.sceneMiss==0,"nothing about these objects is sent before the guest can know them");
        self=h;h.QuestStarted(a.GetComponent<Mission>());h.QuestStarted(a.GetComponent<Mission>());
        Assert(h.journal.Count==4,"their present state is sent once");
        h.Pump(g,2);self=g;
        Assert(new[]{0,1,3}.All(i=>g.NetworkId(b.childWorldObjects[i])==h.NetworkId(a.childWorldObjects[i]) && g.Lookup(names[i])==b.childWorldObjects[i]) && !b.childWorldObjects[2],
            "both PCs name the same quest objects alike, and one that is already gone goes on the guest too");
        Assert(b.childWorldObjects[0].GetComponent<Health>().CurrentHealth==7 && b.childWorldObjects[1].transform.position.y==5,"damage and moves from before the guest had them arrive");
        self=h;((Scene)h.world).DestroyInstance(tree.gameObject);h.Pump(g,3);
        Assert(!b.childWorldObjects[0],"a later removal reaches the guest's copy");
        // The removal can arrive before the message that starts the quest.
        self=h;var c=start(h,600);Spawned(c);h.QuestIds(c.GetComponent<Mission>(),out names,out models);
        ((Scene)h.world).DestroyInstance(c.childWorldObjects[0].gameObject);h.Pump(g,4);
        self=g;var d=start(g,400);g.BindQuest(d.GetComponent<Mission>(),names,models);
        Assert(!d.childWorldObjects[0] && g.Lookup(names[1])==d.childWorldObjects[1],"an object removed in the meantime does not come back");
        int warned=0;g.Logger.quiet=m=>{warned++;return m.StartsWith("Quest objects differ");};
        var e=start(g,700);models[1]=77;g.BindQuest(e.GetComponent<Mission>(),names,models);
        g.BindQuest(e.GetComponent<Mission>(),names.Take(2).ToArray(),models.Take(2).ToArray());
        Assert(warned==2 && e.childWorldObjects.All(x=>x && !g.ids.ContainsKey(x)),"a quest with other objects is left alone");
        self=h;var saved=start(h,800);h.QuestIds(saved.GetComponent<Mission>(),out names,out models);
        Assert(names==null && models==null,"a quest from the save keeps its native IDs");
        h.CloseScene();g.CloseScene();
        Assert(h.questSent.Count==0,"the next visit starts without old quests");
    }
    static void JoinDuringBuild(){
        var h=new Plugin(true);
        h.Playing=false;
        var machine=Make(2,71).GetComponent(typeof(WorldObject));
        machine.transform.position=new Vector3(2,1,3);
        Spawned(machine);h.SceneTick(1);
        uint id=h.NetworkId(machine);
        machine.GetComponent<Health>().CurrentHealth=7;
        h.journal.Enqueue(new SceneChange{op=Change.Health,id=id,asset=2,health=7,kind=1});
        Assert(h.outbox.Count==0 && h.journal.Count==2,"construction and damage queued while checkpoint loads");
        var g=new Plugin(false);
        h.Playing=true;h.Pump(g,2);
        var replica=g.Lookup(id);
        Assert(replica && replica.GetComponent<Machine>() && replica.transform.position.x==2 &&
            replica.GetComponent<Health>().CurrentHealth==7 && g.sceneMiss==0,
            "late join replays building pose and subsequent health in order");
        h.CloseScene();g.CloseScene();
    }
    static ulong SceneDigest(Plugin peer){
        var ledger=new BuildingLedger();
        peer.AddSceneHashes(ledger);return ledger.Digest();
    }
    static void RepairTests(){
        var h=new Plugin(true);var g=new Plugin(false);
        var saved=Make(2,39).GetComponent(h.woType);
        var target=Make(2,39).GetComponent(g.woType);
        h.registry[39u]=saved;g.registry[39u]=target;
        h.CloseScene();h.OpenScene();g.CloseScene();g.OpenScene();
        saved.transform.SetPositionAndRotation(new Vector3(7,8,9),Quaternion.Euler(new Vector3(0,70,0)));
        saved.GetComponent<Health>().CurrentHealth=6;
        Assert(SceneDigest(h)!=SceneDigest(g),"saved root drift changes the applied scene digest");
        h.RepairScene(38);Assert(h.journal.Count==0,"unaffected bucket stays idle");
        h.RepairScene(39);h.Pump(g,1);
        Assert(SceneDigest(h)==SceneDigest(g) && target.GetComponent<Health>().CurrentHealth==6,
            "saved structure health and pose reconcile");
        ((Scene)g.world).DestroyInstance(target.gameObject);
        h.RepairScene(39);h.Pump(g,2);
        var restored=g.Lookup(39);
        Assert(restored && restored!=target && g.NetworkId(restored)==39 && SceneDigest(h)==SceneDigest(g),
            "missing saved structure rehydrates under its original key");
        self=h;var box=Make(10,90).GetComponent(h.woType);
        var ignored=Make(10,91).GetComponent(h.woType);ignored.GetComponent<BoxCollider>().isTrigger=true;
        Spawned(box);Spawned(ignored);h.SceneTick(3);h.outbox.Clear();
        uint id=h.NetworkId(box);
        Assert(id==Dynamic+1 && !h.ids.ContainsKey(ignored),"unmarked solid box gets an alias while a trigger does not");
        var machine=Make(2,92).GetComponent(h.woType);Spawned(machine);h.Pump(g,4);
        uint high=g.latestSpawn;
        Assert(!g.Lookup(id) && high>id && SceneDigest(h)!=SceneDigest(g),"missing older spawn detected after newer alias");
        h.RepairScene((int)(id%64));h.Pump(g,5);
        var guestBox=g.Lookup(id);
        Assert(guestBox && g.latestSpawn==high && SceneDigest(h)==SceneDigest(g),"restore fills gap without rewinding spawn sequence");
        var old=h.ObserveRoot(id,box);
        guestBox.transform.position=new Vector3(7,0,0);
        g.BuildingSync=false;g.ApplyScene(old);
        Assert(guestBox.transform.position.x==7,"unnegotiated absolute records ignored");
        g.BuildingSync=true;g.ApplyScene(old);g.ApplyScene(old);
        Assert(g.Lookup(id)==guestBox && SceneDigest(h)==SceneDigest(g),"duplicate restore corrects in place without cloning");
        self=h;((Scene)h.world).DestroyInstance(box.gameObject);h.SceneTick(6);h.outbox.Clear();
        var guest=(Scene)g.world;guest.deferred=true;
        h.RepairScene((int)(id%64));h.Pump(g,7);
        guestBox.transform.position=new Vector3(9,0,0);g.ApplyScene(old);
        Assert(guestBox && guestBox.transform.position.x==9 && g.destroying.Contains(guestBox),
            "stale restore cannot mutate a pending destruction");
        guest.Flush();guest.deferred=false;g.ApplyScene(old);
        Assert(!guestBox && !g.Lookup(id) && SceneDigest(h)==SceneDigest(g),"tombstone heals a missed removal and rejects stale resurrection");
        self=h;var table=Make(11,93).GetComponent(h.woType);
        h.Playing=h.BuildingSync=false;Spawned(table);h.SceneTick(7.5f);
        Assert(h.pendingFurniture.Count==1 && h.journal.Count==1,"loading host defers slot binding until capability negotiation");
        h.Playing=h.BuildingSync=true;h.Pump(g,8);
        uint parent=h.NetworkId(table);
        var slot=h.SlotObject(h.FurnitureSlots(table),0);
        var local=g.SlotObject(g.FurnitureSlots(g.Lookup(parent)),0);
        Assert(h.NetworkId(slot)>=Dynamic && h.NetworkId(slot)==g.NetworkId(local) && SceneDigest(h)==SceneDigest(g),
            "detached crafter inherits a stable host alias through its furniture slot");
        slot.transform.position=new Vector3(7,4,3);slot.GetComponent<Health>().CurrentHealth=2;
        Assert(SceneDigest(h)!=SceneDigest(g),"detached slot pose and health are read back independently");
        h.RepairScene((int)(parent%64));h.Pump(g,9);
        Assert(SceneDigest(h)==SceneDigest(g) && local.transform.position.y==4 && local.GetComponent<Health>().CurrentHealth==2,
            "parent bucket reconciles child pose and health");
        Reject(new SceneChange{op=Change.Slot,id=10,parent=10,asset=2,parentAsset=2});
        Reject(new SceneChange{op=Change.Restore,id=10,asset=2,scale=new Vector3(float.NaN,1,1)});
        h.CloseScene();g.CloseScene();
    }
    // Host work for one tick in which a building probe is due.
    void Probe(Plugin guest,float now){self=this;SceneTick(now);PrepareProbe(now);Deliver(guest);}
    bool Idle(){bool busy=false;ScenePressure(ref busy);return !busy;}
    static Component[] MovingPair(Plugin h,Plugin g,uint id,int asset){
        var pair=new Component[2];
        for(int i=0;i<2;i++){
            var p=i==0?h:g;var obj=Make(asset,id);
            if(asset!=1){obj.Add<Drag>();obj.Add<Rigidbody>();}
            pair[i]=obj.GetComponent(p.woType);p.registry[id]=pair[i];
            self=p;p.CloseScene();p.OpenScene();p.Watch(pair[i],id);
        }
        return pair;
    }
    static void MovingCheckTests(){
        float clock=Time.unscaledTime;
        foreach(int asset in new[]{2,10}){
            string kind=asset==2?"crafter":"solid structure";
            foreach(float fps in new[]{30f,60f,90f,144f}){
                var h=new Plugin(true);var g=new Plugin(false);
                var pair=MovingPair(h,g,50,asset);var host=pair[0];
                self=h;host.GetComponent<Drag>().IsDragging=true;
                int probes=0,bad=0;float next=2;
                for(int f=1;f<fps*60;f++){
                    float now=1+f/fps;Time.unscaledTime=now;
                    host.transform.SetPositionAndRotation(new Vector3((float)(3*Math.Sin(now*1.07)),1,0),
                        Quaternion.Euler(new Vector3(0,now*40%360,0)));
                    if(now<next){h.Pump(g,now);continue;}
                    h.Probe(g,now);next=now+2;
                    if(!h.Idle())continue;
                    probes++;if(SceneDigest(h)!=SceneDigest(g))bad++;
                }
                Assert(probes>=28 && bad==0,"moving "+kind+" matches every building check at "+fps+" FPS, "+probes+" checks");
                h.CloseScene();g.CloseScene();
            }
        }
        var a=new Plugin(true);var b=new Plugin(false);
        var both=MovingPair(a,b,50,10);var source=both[0];var target=both[1];
        a.Pump(b,1);
        source.transform.position=new Vector3(.015f,0,0);a.Pump(b,1.1f);
        Assert(target.transform.position.x==0,"ordinary scan still ignores a 15 mm move");
        a.Probe(b,1.2f);
        Assert(target.transform.position.x==.015f && SceneDigest(a)==SceneDigest(b),"check publishes a move below the scan threshold");
        self=a;a.PrepareProbe(1.3f);
        Assert(a.journal.Count==0 && a.outbox.Count==0,"unchanged structure adds no traffic before a check");
        // The independent guest readback must keep detecting real faults.
        target.transform.position=new Vector3(.065f,0,0);
        self=a;a.PrepareProbe(1.35f);
        Assert(a.outbox.Count==0 && SceneDigest(a)!=SceneDigest(b),"5 cm guest drift at rest is still detected");
        a.RepairScene(50);a.Pump(b,1.4f);
        source.transform.position=new Vector3(1,0,0);a.Probe(b,1.5f);
        target.transform.position=new Vector3(.95f,0,0);
        Assert(SceneDigest(a)!=SceneDigest(b),"guest script override during host motion is still detected");
        a.RepairScene(50);a.Pump(b,1.6f);
        // Unity exposes the written body pose through Transform one step later.
        var body=target.GetComponent<Rigidbody>();body.delayed=true;
        source.transform.position=new Vector3(2,0,0);a.Probe(b,1.7f);
        Assert(target.transform.position.x==1 && SceneDigest(a)==SceneDigest(b),"check reads an applied body pose before the physics step");
        target.transform.position=body.position;body.delayed=false;
        Assert(SceneDigest(a)==SceneDigest(b),"check still matches after the physics step");
        self=b;var drag=target.GetComponent<Drag>();bool holding=false;b.HoldingRoot(ref holding);
        Assert(!holding,"idle structure is not reported as held");
        drag.IsDragging=true;target.transform.position=new Vector3(2.5f,0,0);
        b.HoldingRoot(ref holding);b.Pump(a,2);
        Assert(holding && a.guestDrags.Last()=="50 held","guest hold is known to both peers");
        drag.IsDragging=false;b.Pump(a,2.1f);
        holding=false;b.HoldingRoot(ref holding);
        Assert(holding && a.guestDrags.Last()=="50 released","guest waits for the host's release reply");
        a.Probe(b,2.2f);holding=false;b.HoldingRoot(ref holding);
        Assert(!holding && SceneDigest(a)==SceneDigest(b),"released structure is checked again after the reply");
        // A refusal in the same frame must return the body pose, not the old Transform.
        body=source.GetComponent<Rigidbody>();float old=source.transform.position.x;body.delayed=true;
        body.position=new Vector3(old+.3f,0,0);
        a.remote=new Vector3(99,0,0);
        self=b;drag.IsDragging=true;b.Pump(a,2.4f);a.remote=new Vector3();
        Assert(a.journal.Last().op==Change.Motion && a.journal.Last().pos.x==old+.3f,"refused drag returns the current body pose");
        Assert(a.guestDrags.Last()=="50 held","refused drag still counts as held by the guest");
        drag.deleted=true;b.draggable[drag].release=0;holding=false;b.HoldingRoot(ref holding);
        Assert(!holding,"destroyed drag component is not reported as held");
        a.CloseScene();b.CloseScene();
        a=new Plugin(true);b=new Plugin(false);both=MovingPair(a,b,51,1);
        both[0].transform.position=new Vector3(.015f,0,0);self=a;a.PrepareProbe(1);
        Assert(a.journal.Count==0 && a.outbox.Count==0,"loose items stay outside the building check");
        a.CloseScene();b.CloseScene();
        // Hundreds of moved structures and a churn of loose items must neither
        // leave poses unsent nor postpone the check.
        a=new Plugin(true);b=new Plugin(false);
        foreach(var p in new[]{a,b}){
            for(uint id=1;id<=300;id++){
                var obj=Make(id<=200?10:1,id);if(id<=200)obj.Add<Drag>();
                p.registry[id]=obj.GetComponent(p.woType);
            }
            self=p;p.CloseScene();p.OpenScene();
            for(uint id=1;id<=300;id++)p.Watch(p.Lookup(id),id);
        }
        bool ready=true;
        for(int round=1;round<=5;round++){
            for(uint id=1;id<=300;id++)a.Lookup(id).transform.position=new Vector3(id<=200?round*.015f:round,id,0);
            a.Probe(b,round*2);
            ready&=a.Idle() && SceneDigest(a)==SceneDigest(b);
        }
        Assert(ready,"200 moving structures and 100 loose items match at every due check");
        a.Lookup(7).transform.position=new Vector3(9,0,0);a.refuseScene=true;a.Probe(b,20);
        Assert(!a.Idle() && a.journal.Count<=64,"full send window postpones the check without an unbounded queue");
        a.refuseScene=false;a.Probe(b,21);
        Assert(a.Idle() && SceneDigest(a)==SceneDigest(b),"postponed check completes when the window drains");
        for(uint id=1;id<=200;id++)a.Lookup(id).transform.position=a.Lookup(id).transform.position+new Vector3(0,0,.015f);
        a.sceneRoom=2;a.Probe(b,23);
        Assert(a.Idle() && SceneDigest(a)!=SceneDigest(b) && b.Lookup(128).transform.position.z==.015f && b.Lookup(129).transform.position.z==0,
            "movement beyond the window is reported for repair instead of postponing the check");
        a.CloseScene();b.CloseScene();
        a=new Plugin(true);b=new Plugin(false);
        foreach(var p in new[]{a,b}){
            var obj=Make(10,77);obj.Add<Rigidbody>();p.registry[77u]=obj.GetComponent(p.woType);
            self=p;p.CloseScene();p.OpenScene();
        }
        a.Lookup(77).transform.position=new Vector3(3,0,0);a.Probe(b,1);
        Assert(SceneDigest(a)==SceneDigest(b) && b.Lookup(77).transform.position.x==3,"saved physical structure without a drag component is tracked from load");
        a.CloseScene();b.CloseScene();
        Time.unscaledTime=clock;
    }
    // One host item carried around a corner over a jittery ordered channel.
    // Returns the largest guest step, worst distance from the real path, the
    // largest display age and the final error.
    static float[] Carry(bool smooth,float hostFps,float guestFps,float rtt,int loss,uint seed){
        var h=new Plugin(true);var g=new Plugin(false);g.smooth=smooth;
        Component a=null,b=null;
        foreach(var p in new[]{h,g}){
            var wo=Make(1,50).GetComponent(p.woType);p.registry[50u]=wo;
            self=p;p.CloseScene();p.OpenScene();p.Watch(wo,50);
            if(p==h)a=wo;else b=wo;
        }
        uint state=seed;Func<int,int> random=n=>{unchecked{state=state*1664525+1013904223;}return (int)((state>>8)%n);};
        Func<float,Vector3> path=t=>{float s=Math.Min(3.2f*t,12);return s<6?new Vector3(s-6,0,0):new Vector3(0,0,s-6);};
        var wire=new Queue<KeyValuePair<float,byte[]>>();
        self=h;a.transform.position=path(0);b.transform.position=path(0);a.GetComponent<Drag>().IsDragging=true;
        float step=0,off=0,age=0,due=0,nextHost=0;var last=path(0);
        for(int f=0;f<guestFps*6;f++){
            float now=10+f/guestFps,t=now-10;
            while(nextHost<=t){
                Time.unscaledTime=10+nextHost;self=h;a.transform.position=path(nextHost);h.SceneTick(10+nextHost);
                while(h.outbox.Count!=0){
                    float delay=rtt/2+random(26)/1000f;
                    while(random(100)<loss)delay+=.05f+rtt*1.25f;
                    due=Math.Max(due,10+nextHost+delay);
                    wire.Enqueue(new KeyValuePair<float,byte[]>(due,h.outbox.Dequeue()));
                }
                nextHost+=1/hostFps;
            }
            Time.unscaledTime=now;self=g;
            while(wire.Count!=0 && wire.Peek().Key<=now)
                using(var r=new BinaryReader(new MemoryStream(wire.Dequeue().Value)))g.ScenePacket(r);
            g.SceneTick(now);
            var seen=b.transform.position;
            step=Math.Max(step,Vector3.Distance(seen,last));last=seen;
            off=Math.Max(off,Math.Min(Math.Abs(seen.z)+Math.Max(0,seen.x),Math.Abs(seen.x)));
            float progress=seen.x<-.001f?seen.x+6:6+seen.z;
            if(t<3.7f)age=Math.Max(age,t-progress/3.2f);
        }
        var result=new[]{step,off,age,Vector3.Distance(last,path(9))};
        h.CloseScene();g.CloseScene();return result;
    }
    static void GlideTests(){
        float clock=Time.unscaledTime;
        foreach(var fps in new[]{new[]{60f,120f},new[]{30f,144f},new[]{144f,30f},new[]{60f,60f}})
            foreach(int loss in new[]{0,3}){
                float rough=0,step=0,off=0,age=0,end=0,late=0;
                for(uint seed=1;seed<=10;seed++){
                    var direct=Carry(false,fps[0],fps[1],.1f,loss,seed);var glide=Carry(true,fps[0],fps[1],.1f,loss,seed);
                    rough=Math.Max(rough,direct[0]);late=Math.Max(late,direct[2]);
                    step=Math.Max(step,glide[0]);off=Math.Max(off,glide[1]);age=Math.Max(age,glide[2]);end=Math.Max(end,glide[3]);
                }
                Console.WriteLine("GLIDE host {0} guest {1} loss {2}%: step {3:0.0} to {4:0.0} cm, age {5:0} to {6:0} ms, off path {7:0.0} cm",
                    fps[0],fps[1],loss,rough*100,step*100,late*1000,age*1000,off*100);
                Assert(step<rough*(fps[1]<60?.95f:.6f) && off<.09f && age<late+.2f && end<.0001f,
                    "smoothed item takes smaller steps, keeps the host path and ends exactly");
            }
        var g=new Plugin(false){smooth=true};
        Component wo=null;
        Func<uint,int,Component> add=(id,asset)=>{
            var c=Make(asset,id).GetComponent(g.woType);g.registry[id]=c;g.Watch(c,id);return c;
        };
        Action<uint,int,float> motion=(id,asset,x)=>g.ApplyScene(new SceneChange{op=Change.Motion,id=id,asset=asset,pos=new Vector3(x,0,0)});
        Action<float> tick=now=>{Time.unscaledTime=now;self=g;g.SceneTick(now);};
        wo=add(60,1);var body=wo.GetComponent<Rigidbody>();
        tick(20);motion(60,1,.2f);
        Assert(wo.transform.position.x==0 && g.glides.Count==1,"received pose does not jump");
        body.velocity=new Vector3(0,-9,0);tick(20.01f);tick(20.06f);
        Assert(wo.transform.position.x>.05f && wo.transform.position.x<.15f && body.velocity.y==0,"item glides without building up fall speed");
        tick(20.2f);body.velocity=new Vector3(0,-1,0);tick(20.3f);
        Assert(wo.transform.position.x==.2f && body.velocity.y==-1 && !body.isKinematic,"native physics resumes at the exact pose");
        tick(21.5f);Assert(g.glides.Count==0,"finished glide is released");
        motion(60,1,.2f);Assert(g.glides.Count==0,"refresh of a resting item starts nothing");
        body.isKinematic=true;body.velocity=new Vector3(1,0,0);motion(60,1,.4f);tick(21.6f);tick(21.65f);
        Assert(body.isKinematic && body.velocity.x==1,"kinematic item keeps its own settings");
        body.isKinematic=false;
        // A background scan of a crowded world revisits an unheld item slowly.
        float fastest=0,slowest=1,before=wo.transform.position.x;
        for(int f=0;f<600;f++){
            float now=23+f/120f;
            if(f%48==0)motion(60,1,.4f+f/120f);
            tick(now);
            if(f>120){fastest=Math.Max(fastest,wo.transform.position.x-before);slowest=Math.Min(slowest,wo.transform.position.x-before);}
            before=wo.transform.position.x;
        }
        Assert(fastest<2.2f/120 && slowest>=0 && before>4.2f,"slowly sampled item moves steadily instead of dashing");
        tick(28.5f);
        Assert(Math.Abs(wo.transform.position.x-(.4f+576/120f))<.0001f,"slowly sampled item reaches its last pose");
        // A flood of poses keeps the newest, a fixed queue and a fixed delay.
        for(int f=0;f<120;f++){for(int i=0;i<40;i++)motion(60,1,5.2f+(f*40+i)*.0002f);tick(28.6f+f/120f);}
        Assert(g.glides[60].Queued<=96,"flood cannot grow the queue");
        tick(28.6f+119/120f+.451f);
        Assert(Math.Abs(wo.transform.position.x-(5.2f+4799*.0002f))<.0001f,"newest pose arrives within the delay ceiling after a flood");
        tick(29.99f);
        tick(30);motion(60,1,60);
        Assert(wo.transform.position.x==60 && g.glides.Count==0,"large correction is immediate");
        motion(60,1,61);tick(30.01f);tick(30.05f);motion(60,1,90);
        Assert(wo.transform.position.x==90 && g.glides.Count==0,"large correction cancels a running glide");
        motion(60,1,91);tick(31);tick(31.05f);
        var drag=wo.GetComponent<Drag>();float grabbed=wo.transform.position.x;
        drag.IsDragging=true;tick(31.1f);
        Assert(grabbed>90 && grabbed<91 && wo.transform.position.x==grabbed && g.glides.Count==0,"local grab takes over at the displayed pose");
        drag.IsDragging=false;tick(31.2f);var track=g.draggable[drag];
        motion(60,1,95);tick(31.25f);
        Assert(wo.transform.position.x==grabbed && g.glides.Count==0,"pending release still ignores ordinary motion");
        body.delayed=true;
        g.ApplyScene(new SceneChange{op=Change.DragReply,id=60,asset=1,release=track.release,pos=new Vector3(92,0,0)});
        Assert(wo.transform.position.x==92 && g.glides.Count==0,"release reply is applied at once");
        motion(60,1,92.1f);tick(31.3f);
        Assert(wo.transform.position.x>=92,"motion after a reply starts from the corrected pose");
        tick(31.5f);wo.transform.position=new Vector3(92.1f,0,0);body.delayed=false;
        // A quick grab and release inside one frame also ends the glide.
        motion(60,1,92.5f);tick(31.6f);tick(31.62f);drag.IsDragging=true;drag.IsDragging=false;
        Assert(g.glides.Count==0,"short grab ends the glide at once");
        g.activeDrags.Clear();track.priority=false;track.release=0;
        // Two waypoints around a corner, then a 300 ms guest stall.
        wo.transform.position=new Vector3(92,0,0);
        motion(60,1,93);tick(32);
        g.ApplyScene(new SceneChange{op=Change.Motion,id=60,asset=1,pos=new Vector3(93,0,1)});tick(32.3f);
        Assert(wo.transform.position.x==92 && wo.transform.position.z==0,"stall resumes from the displayed pose");
        bool corner=true;
        for(int f=1;f<=12;f++){tick(32.3f+f*.026f);var at=wo.transform.position;corner&=at.z<.001f || at.x>92.999f;}
        Assert(corner && wo.transform.position.x==93 && wo.transform.position.z==1,"stall does not cut the corner");
        // Idle, then moved far away by local physics.
        wo.transform.position=new Vector3(80,0,0);motion(60,1,92);
        Assert(wo.transform.position.x==92 && g.glides.Count==0,"distant idle item jumps instead of sweeping across the world");
        motion(60,1,93);tick(32.7f);tick(32.72f);
        var holder=new Transform{position=new Vector3(5,0,0)};wo.transform.parent=holder;wo.transform.position=new Vector3(5,0,0);
        tick(32.75f);
        Assert(wo.transform.position.x==5 && g.glides.Count==0,"item attached by native code is left alone");
        wo.transform.parent=g.player.transform;motion(60,1,6);
        Assert(g.glides.Count==0,"item carried by the player never glides");
        // The item keeps its parent while a parent above it moves to the player.
        holder=new Transform();wo.transform.parent=holder;wo.transform.position=new Vector3(6,0,0);
        motion(60,1,7);tick(32.76f);Assert(g.glides.Count==1,"parented loose item glides");
        holder.parent=g.player.transform;wo.transform.position=new Vector3(5,0,0);tick(32.78f);
        Assert(wo.transform.position.x==5 && g.glides.Count==0,"item attached through its parent is left alone");
        // One frame per received pose, each later than the planned arrival.
        wo.transform.parent=null;wo.transform.position=new Vector3(0,0,0);
        float behind=0;
        for(int f=1;f<=40;f++){motion(60,1,f*.4f);tick(33+f*.13f);if(f>3)behind=Math.Max(behind,f*.4f-wo.transform.position.x);}
        Assert(behind<.81f,"frames slower than the poses still make progress");
        tick(38.7f);Assert(wo.transform.position.x==16,"slow frames still reach the last pose");tick(40);
        wo.transform.parent=null;wo.transform.position=new Vector3(92,0,0);
        // Body and Transform disagree until the next physics step.
        motion(60,1,93);tick(40.1f);tick(40.15f);body.delayed=true;
        g.ApplyScene(new SceneChange{op=Change.Motion,id=60,asset=1,pos=new Vector3(150,0,0)});
        Assert(wo.transform.position.x==150 && body.position.x==150,"jump during a glide leaves no older Transform to overwrite the body");
        wo.transform.position=body.position;body.delayed=false;
        motion(60,1,151);tick(41);g.smooth=false;tick(41.01f);
        Assert(wo.transform.position.x==151 && g.glides.Count==0,"switching off finishes at the newest pose");
        motion(60,1,152);Assert(wo.transform.position.x==152,"switched off means direct placement");
        g.smooth=true;
        motion(60,1,153);tick(42);var native=(Scene)g.world;
        native.DestroyInstance(wo.gameObject);tick(42.05f);
        Assert(!wo && g.glides.Count==0,"removed item drops its glide");
        var first=Make(1,62).GetComponent(g.woType);g.registry[62u]=first;motion(62,1,1);tick(42.06f);
        // Same ID and prefab, replaced before the next frame.
        var second=Make(1,62).GetComponent(g.woType);g.registry[62u]=second;second.transform.position=new Vector3(3,0,0);
        motion(62,1,4);
        Assert(second.transform.position.x==4 && !g.glides.ContainsKey(62),"replacement never inherits an older glide");
        motion(62,1,5);tick(42.1f);tick(42.15f);
        Assert(second.transform.position.x>4 && second.transform.position.x<5,"replacement glides from its own pose");
        var station=add(61,2);motion(61,2,1);
        Assert(station.transform.position.x==1 && !g.glides.ContainsKey(61),"checked structure is never delayed");
        g.CloseScene();Assert(g.glides.Count==0,"leaving the world clears every glide");
        self=g;g.OpenScene();
        for(uint id=100;id<400;id++){add(id,1);motion(id,1,1);}
        Assert(g.glides.Count==GlideLimit && g.Lookup(399).transform.position.x==1,"items beyond the limit fall back to direct placement");
        g.CloseScene();
        var h=new Plugin(true){smooth=true};self=h;
        var own=Make(1,70).GetComponent(h.woType);h.registry[70u]=own;h.Watch(own,70);
        h.ApplyScene(new SceneChange{op=Change.Motion,id=70,asset=1,pos=new Vector3(1,0,0)});
        Assert(h.glides.Count==0 && own.transform.position.x==1,"host never smooths its own world");
        h.CloseScene();
        Time.unscaledTime=clock;
    }
    // Simple motion model, not Unity physics. A wall stops sideways speed and the
    // floor either stops the item or lets it slide a little further.
    static void Fall(Component wo,float dt,float wall,float slide){
        var body=wo.GetComponent<Rigidbody>();var at=wo.transform.position;var v=body.velocity;
        v.y-=9.8f*dt;at=at+v*dt;
        if(at.x>wall){at.x=wall;v.x=0;}
        if(at.y<=0){at.y=0;v=new Vector3(v.x*slide,0,0);if(v.x<.05f)v.x=0;}
        wo.transform.position=at;body.velocity=v;
    }
    // A guest throws. Returns the host's flight distance, the guest's largest
    // backward step, largest step, the final gap, the time spent in flight and
    // the time until both sides agree within the 2 cm the scan ignores.
    static float[] Throw(bool smooth,float lag,float wall,float slide){
        var h=new Plugin(true);var g=new Plugin(false);g.smooth=smooth;
        var pair=MovingPair(h,g,50,1);
        var drag=pair[1].GetComponent<Drag>();
        var up=new Queue<KeyValuePair<float,byte[]>>();var down=new Queue<KeyValuePair<float,byte[]>>();
        const float dt=1/60f;
        float back=0,step=0,flown=0,flight=0,apart=0;Vector3 last=new Vector3();
        self=g;foreach(var c in pair)c.transform.position=new Vector3(0,1.5f,0);
        drag.IsDragging=true;last=pair[1].transform.position;
        for(int f=0;f<60*6;f++){
            float now=100+f*dt;Time.unscaledTime=now;
            if(drag.IsDragging){
                pair[1].transform.position=new Vector3(f*dt*3,1.5f,0);
                pair[1].GetComponent<Rigidbody>().velocity=new Vector3(6,3,0);
                if(f==31){self=g;drag.IsDragging=false;}
            }else Fall(pair[1],dt,99,0);
            Fall(pair[0],dt,wall,slide);
            foreach(var p in new[]{h,g}){
                var inbox=p==h?up:down;
                self=p;
                while(inbox.Count!=0 && inbox.Peek().Key<=now)
                    using(var r=new BinaryReader(new MemoryStream(inbox.Dequeue().Value)))if(p==h)p.HostDrag(r);else p.ScenePacket(r);
                p.SceneTick(now);
                while(p.outbox.Count!=0)(p==h?down:up).Enqueue(new KeyValuePair<float,byte[]>(now+lag,p.outbox.Dequeue()));
            }
            var seen=pair[1].transform.position;
            if(f<=31+60)back=Math.Max(back,last.x-seen.x);
            if(g.flights.Count!=0)flight+=dt;
            if(f>31 && Vector3.Distance(pair[0].transform.position,seen)>.021f)apart=(f-31)*dt;
            step=Math.Max(step,Vector3.Distance(seen,last));last=seen;
            flown=pair[0].transform.position.x-31*dt*3;
        }
        var result=new[]{flown,back,step,Vector3.Distance(pair[0].transform.position,last),flight,apart};
        Assert(g.flights.Count==0 && g.draggable[drag].flight==null,"flight ends by itself");
        h.CloseScene();g.CloseScene();return result;
    }
    static void ThrowTests(){
        float clock=Time.unscaledTime;
        foreach(float lag in new[]{.01f,.05f,.1f,.2f}){
            var r=Throw(true,lag,99,0);var rough=Throw(false,lag,99,0);
            Console.WriteLine("THROW one-way {0:0} ms: {1:0.00} m, backward step {2:0.0} cm, direct {3:0.0} cm",lag*1000,r[0],r[1]*100,rough[1]*100);
            Assert(r[0]>4 && r[1]<.0001f && r[2]<.25f && r[3]<.0001f,"guest throw flies on the host and never snaps back on the guest");
            Assert(rough[0]>4 && rough[3]<.0001f,"throw also works with smoothing off");
        }
        var slid=Throw(true,.05f,99,.8f);
        Assert(slid[1]<.0001f && slid[3]<.0001f && slid[2]<.25f && slid[5]<2.2f,"small difference at rest is corrected smoothly");
        Console.WriteLine("THROW settled after {0:0.00} s",slid[5]);
        var hit=Throw(true,.05f,2.6f,0);
        Assert(hit[0]<1.2f && hit[3]<.0001f && hit[2]<1 && hit[4]<1.2f,"guest leaves its own path when the host's item hits something");
        // One release, straight into the host.
        var h=new Plugin(true);var g=new Plugin(false);g.smooth=true;
        var pair=MovingPair(h,g,50,1);var body=pair[0].GetComponent<Rigidbody>();var mine=pair[1].GetComponent<Rigidbody>();
        var drag=pair[1].GetComponent<Drag>();var track=g.draggable[drag];
        float now=200;byte[] sent=null;
        Action<float,Vector3> release=(x,speed)=>{
            now+=1;Time.unscaledTime=now;self=g;drag.IsDragging=true;
            pair[1].transform.position=new Vector3(x,1,0);mine.velocity=speed;g.SceneTick(now);g.outbox.Clear();
            drag.IsDragging=false;now+=.06f;Time.unscaledTime=now;g.SceneTick(now);sent=g.outbox.Peek();
        };
        release(1,new Vector3(3,4,0));g.Deliver(h);
        Assert(body.velocity.x==3 && body.velocity.y==4 && pair[0].transform.position.x==1,"release carries the item's current speed");
        // The same packet again, after the item has flown.
        pair[0].transform.position=new Vector3(2,1,0);body.velocity=new Vector3(1,0,0);h.journal.Clear();
        g.outbox.Enqueue(sent);g.Deliver(h);
        Assert(pair[0].transform.position.x==2 && body.velocity.x==1 && h.journal.Count==0,"repeated release neither moves nor throws the item again");
        var first=sent;
        release(2,new Vector3(300,400,0));g.Deliver(h);
        Assert(Math.Abs(body.velocity.x-9)<.001f && Math.Abs(body.velocity.y-12)<.001f,"throw speed is capped and keeps its direction");
        g.outbox.Enqueue(first);g.Deliver(h);
        Assert(pair[0].transform.position.x==2 && Math.Abs(body.velocity.x-9)<.001f,"older release is ignored");
        foreach(float bad in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity}){
            release(2,new Vector3(3,0,0));g.outbox.Clear();
            var forged=(byte[])sent.Clone();Buffer.BlockCopy(BitConverter.GetBytes(bad),0,forged,forged.Length-8,4);
            body.velocity=new Vector3(1,0,0);bool refused=false;
            using(var r=new BinaryReader(new MemoryStream(forged)))try{self=h;h.HostDrag(r);}catch(InvalidDataException){refused=true;}
            Assert(refused && body.velocity.x==1,"host refuses a speed of "+bad);
            release(2,new Vector3(bad,0,0));
            Assert(sent.Length==first.Length-12,"guest never sends a speed of "+bad);
            body.velocity=new Vector3(5,0,0);g.Deliver(h);
            Assert(body.velocity.x==0 && !h.journal.Last().flies,"release without a speed drops the item");
        }
        body.velocity=new Vector3(1,0,0);h.remote=new Vector3(99,0,0);
        release(3,new Vector3(3,0,0));g.Deliver(h);
        Assert(body.velocity.x==1 && pair[0].transform.position.x==2 && g.flights.Count==1,"refused release applies no speed");
        h.remote=new Vector3();pair[1].transform.position=new Vector3(3.4f,1,0);
        h.Pump(g,now);
        Assert(pair[1].transform.position.x==2 && g.flights.Count==0,"refused throw returns to the host's position at once");
        Assert(mine.velocity.x==0,"refused throw loses its predicted speed");
        // Refused although the host's item is at the very same place.
        foreach(bool smooth in new[]{true,false}){
            g.smooth=smooth;Physics.overlap=new GameObject().Add<BoxCollider>();
            release(2,new Vector3(3,0,0));g.Deliver(h);Physics.overlap=null;h.Pump(g,now);
            Assert(g.flights.Count==0 && mine.velocity.x==0 && track.release==0 && pair[1].transform.position.x==2,"throw refused in place stops at once, smoothing "+smooth);
            release(2,new Vector3(3,0,0));g.Deliver(h);h.Pump(g,now);
            Assert(g.flights.Count==(smooth?1:0) && mine.velocity.x==3 && body.velocity.x==3,"accepted throw keeps its speed, smoothing "+smooth);
        }
        g.smooth=true;body.velocity=new Vector3();
        // The host's copy falls while the next pose is late.
        now+=1;Time.unscaledTime=now;self=g;drag.IsDragging=true;pair[1].transform.position=new Vector3(2,1,0);mine.velocity=new Vector3();
        g.SceneTick(now);g.Deliver(h);
        Assert(pair[0].transform.position.y==1 && h.draggable[pair[0].GetComponent<Drag>()].guestUntil>now,"guest holds the item on the host");
        pair[0].transform.position=new Vector3(2,-5,0);body.velocity=new Vector3(0,-3,0);
        self=g;pair[1].transform.position=new Vector3(2.5f,1,0);mine.velocity=new Vector3(3,0,0);
        drag.IsDragging=false;now+=.06f;Time.unscaledTime=now;g.SceneTick(now);g.Deliver(h);
        Assert(pair[0].transform.position.x==2.5f && pair[0].transform.position.y==1 && body.velocity.x==3 && h.journal.Last().flies,"a held item that sank on the host still follows the guest and flies");
        h.Pump(g,now);g.flights.Clear();h.journal.Clear();body.velocity=mine.velocity=new Vector3();
        // The same, but now something stands where the guest had it.
        now+=1;Time.unscaledTime=now;self=g;drag.IsDragging=true;pair[1].transform.position=new Vector3(2,1,0);
        g.SceneTick(now);g.Deliver(h);
        pair[0].transform.position=new Vector3(2,-1,0);body.velocity=new Vector3(0,-3,0);
        self=g;pair[1].transform.position=new Vector3(2.5f,1,0);drag.IsDragging=false;now+=.06f;Time.unscaledTime=now;g.SceneTick(now);
        Physics.overlap=new GameObject().Add<BoxCollider>();g.Deliver(h);Physics.overlap=null;
        Assert(pair[0].transform.position.y==-1 && body.velocity.y==-3,"a refused move leaves the host's item where it fell");
        h.Pump(g,now);g.flights.Clear();h.journal.Clear();body.velocity=mine.velocity=new Vector3();
        pair[0].transform.position=pair[1].transform.position=new Vector3(2.5f,1,0);
        // The guest held it first, so its release is accepted, but not thrown.
        self=g;drag.IsDragging=true;now+=1;Time.unscaledTime=now;pair[1].transform.position=new Vector3(2,1,0);g.SceneTick(now);g.Deliver(h);
        var other=pair[0].GetComponent<Drag>();self=h;other.IsDragging=true;
        self=g;drag.IsDragging=false;mine.velocity=new Vector3(3,0,0);now+=.06f;Time.unscaledTime=now;g.SceneTick(now);g.Deliver(h);
        h.Pump(g,now);
        Assert(g.flights.Count==0 && mine.velocity.x==0 && body.velocity.x==0,"release into the host's hand does not keep flying on the guest");
        self=h;other.IsDragging=false;now+=1;Time.unscaledTime=now;h.Pump(g,now);
        // An interpolated Transform trails the body that owns the speed.
        now+=1;Time.unscaledTime=now;self=g;drag.IsDragging=true;pair[1].transform.position=new Vector3(2,1,0);g.SceneTick(now);g.outbox.Clear();
        drag.IsDragging=false;mine.delayed=true;mine.position=new Vector3(2.3f,1,0);mine.velocity=new Vector3(3,0,0);
        now+=.06f;Time.unscaledTime=now;g.SceneTick(now);g.Deliver(h);h.Pump(g,now);
        Assert(pair[0].transform.position.x==2.3f && g.flights.Count==1 && track.flight.path[0].x==2.3f,"throw starts at the body pose its speed belongs to");
        mine.delayed=false;g.EndFlight(track);h.outbox.Clear();
        body.isKinematic=true;body.velocity=new Vector3(1,0,0);release(3,new Vector3(3,0,0));g.Deliver(h);
        Assert(!h.journal.Last().flies && body.velocity.x==1 && body.isKinematic && pair[0].transform.position.x==3,"kinematic item is placed, never thrown");
        body.isKinematic=false;body.velocity=new Vector3(0,-9,0);
        self=g;drag.IsDragging=true;now+=1;Time.unscaledTime=now;g.Pump(h,now);
        Assert(body.velocity.y==0,"item held by the guest builds up no fall speed on the host");
        self=g;drag.IsDragging=false;now+=.06f;Time.unscaledTime=now;mine.velocity=new Vector3(2,0,0);g.SceneTick(now);
        Assert(g.flights.Count==1,"released item starts its flight");
        drag.IsDragging=true;Assert(g.flights.Count==0 && track.flight==null,"grabbing again ends the flight");
        drag.IsDragging=false;now+=.06f;Time.unscaledTime=now;g.SceneTick(now);g.outbox.Clear();
        now+=1.1f;Time.unscaledTime=now;g.SceneTick(now);
        Assert(g.flights.Count==0,"lost release reply ends the flight within a second");
        release(3,new Vector3(3,0,0));g.outbox.Clear();((Scene)g.world).DestroyInstance(pair[1].gameObject);g.SceneTick(now+.01f);
        Assert(g.flights.Count==0,"removed item drops its flight");
        g.CloseScene();h.CloseScene();
        // Checked structures keep today's packet and today's immediate pose.
        h=new Plugin(true);g=new Plugin(false);g.smooth=true;
        pair=MovingPair(h,g,60,10);body=pair[0].GetComponent<Rigidbody>();mine=pair[1].GetComponent<Rigidbody>();
        drag=pair[1].GetComponent<Drag>();
        release(1,new Vector3(3,0,0));
        Assert(sent.Length==first.Length-12 && g.flights.Count==0,"structure is released without a speed");
        g.outbox.Clear();mine.delayed=true;mine.position=new Vector3(1.3f,1,0);release(1,new Vector3(3,0,0));
        Assert(BitConverter.ToSingle(sent,8)==1,"structure still sends the pose it always sent");
        mine.delayed=false;g.outbox.Clear();
        Physics.overlap=new GameObject().Add<BoxCollider>();release(1,new Vector3(3,0,0));g.Deliver(h);Physics.overlap=null;h.Pump(g,now);
        Assert(mine.velocity.x==3 && g.draggable[drag].release==0,"refused structure keeps today's handling");
        release(1,new Vector3(3,0,0));
        var extended=sent.Concat(first.Skip(first.Length-12)).ToArray();
        body.velocity=new Vector3(0,1,0);g.outbox.Clear();g.outbox.Enqueue(extended);g.Deliver(h);
        Assert(pair[0].transform.position.x==1 && body.velocity.x==0 && body.velocity.y==1,"host never throws a checked structure");
        h.Pump(g,now);
        Assert(pair[1].transform.position.x==1 && SceneDigest(h)==SceneDigest(g),"released structure matches the building check at once");
        h.CloseScene();g.CloseScene();
        Assert(h.lastRelease==0,"next session starts with a fresh release number");
        Time.unscaledTime=clock;
    }
    // Both players grab the same object. Each side's own drag script moves its
    // copy every frame, as the game's does.
    static void SharedHoldTests(){
        float clock=Time.unscaledTime,now=300;
        foreach(int asset in new[]{1,10}){
            string kind=asset==1?"item":"structure";
            var h=new Plugin(true);var g=new Plugin(false);g.smooth=true;
            var pair=MovingPair(h,g,50,asset);
            var a=pair[0].GetComponent<Drag>();var b=pair[1].GetComponent<Drag>();
            var hostTrack=h.draggable[a];var guestTrack=g.draggable[b];
            float hostHand=-1,guestHand=1;bool guestSends=true;float worst=0;
            // The guest's hand moves away slowly. Worst: host copy's distance from it.
            Action<float> run=seconds=>{
                worst=0;
                for(float t=0;t<seconds;t+=1/60f){
                    now+=1/60f;Time.unscaledTime=now;
                    if(b.IsDragging){guestHand+=.01f;pair[1].transform.position=new Vector3(guestHand,1,0);}
                    if(a.IsDragging)pair[0].transform.position=new Vector3(hostHand,2,0);
                    self=g;g.SceneTick(now);if(!guestSends)g.outbox.Clear();g.Deliver(h);
                    h.Pump(g,now);
                    worst=Math.Max(worst,Vector3.Distance(pair[0].transform.position,pair[1].transform.position));
                }
            };
            Action<Plugin,Drag,bool> hold=(p,d,on)=>{self=p;d.IsDragging=on;};
            Func<bool> same=()=>Vector3.Distance(pair[0].transform.position,pair[1].transform.position)<.0001f && SceneDigest(h)==SceneDigest(g);
            // Guest first. The host's hand is out of the guest's 4 m step limit.
            hold(g,b,true);run(.2f);hostHand=-3.5f;hold(h,a,true);run(3);
            Assert(guestHand>2.5f && worst<.07f && a.IsDragging && b.IsDragging,kind+" held first by the guest stays with the guest while the host drags it");
            pair[1].GetComponent<Rigidbody>().velocity=new Vector3(4,0,0);hold(g,b,false);run(.5f);
            Assert(pair[0].GetComponent<Rigidbody>().velocity.x==0,kind+" is not thrown out of the host's hand");
            Assert(pair[0].transform.position.x==hostHand && same() && hostTrack.guestUntil==0 && guestTrack.release==0,
                kind+" goes to the host, who still holds it, once the guest lets go");
            // Host first now. The guest grabs it too.
            hostHand=0;guestHand=0;hold(g,b,true);run(1);
            Assert(pair[0].transform.position.x==0 && pair[0].transform.position.y==2 && worst>.4f,kind+" held first by the host ignores the guest's drag");
            hold(g,b,false);run(.4f);
            Assert(same() && pair[1].transform.position.y==2 && g.activeDrags.Count==0 && g.flights.Count==0 && !guestTrack.priority,
                kind+" returns to the host's hand on the guest's screen, stuck to nothing");
            hold(g,b,true);guestHand=0;run(.3f);hold(h,a,false);run(.3f);
            Assert(pair[0].transform.position.y==1 && worst<1.2f && hostTrack.guestUntil>now,kind+" goes to the guest, who still holds it, once the host lets go");
            // The guest's messages stop. No release arrives.
            hold(h,a,true);run(.1f);
            Assert(pair[0].transform.position.y==1,kind+" still belongs to the guest");
            guestSends=false;run(1.1f);
            Assert(pair[0].transform.position.y==2,kind+" is free again one second after the guest goes silent");
            guestSends=true;run(.2f);
            Assert(pair[0].transform.position.y==2,kind+" now belongs to the host, so the returning guest is refused");
            hold(h,a,false);hold(g,b,false);run(4);
            Assert(same() && h.activeDrags.Count==0 && !hostTrack.priority && hostTrack.guestUntil==0,kind+" ends in one place with no hold left");
            // Out of reach: refused poses do not keep the hold alive.
            guestHand=0;hold(g,b,true);run(.2f);hold(h,a,true);h.remote=new Vector3(50,0,0);run(1.1f);
            Assert(pair[0].transform.position.y==2,kind+" is released when the guest walks out of reach");
            h.remote=new Vector3();hold(h,a,false);hold(g,b,false);run(.2f);
            hold(g,b,true);run(.2f);Assert(hostTrack.guestUntil>now,kind+" is held by the guest again");
            self=h;h.ShareHold(hostTrack,now);h.CloseScene();
            Assert(h.shared.Count==0,kind+" leaves no shared hold behind on disconnect");
            h.OpenScene();h.Watch(pair[0],50);
            hold(h,a,true);pair[0].transform.position=new Vector3(0,2,0);h.SceneTick(now+.01f);
            Assert(pair[0].transform.position.y==2 && h.draggable[a].guestUntil==0,kind+" is free after a disconnect");
            h.draggable[a].guestUntil=now+1;((Scene)h.world).DestroyInstance(pair[0].gameObject);h.SceneTick(now+.1f);
            Assert(h.activeDrags.Count==0,kind+" removed during a shared hold leaves nothing behind");
            h.CloseScene();g.CloseScene();
        }
        // The game's drag writes after our Update, and its throw takes effect in
        // a later physics step. Neither may show or move the object.
        foreach(int asset in new[]{1,10})foreach(bool flick in new[]{false,true}){
            string kind=(asset==1?"item":"structure")+(flick?" flicked":" thrown")+" by the host";
            var h=new Plugin(true);var g=new Plugin(false);var pair=MovingPair(h,g,50,asset);now+=10;
            var a=pair[0].GetComponent<Drag>();var b=pair[1].GetComponent<Drag>();var body=pair[0].GetComponent<Rigidbody>();
            var track=h.draggable[a];
            float shown=0,strayed=0;Vector3 impulse=new Vector3();
            self=g;b.IsDragging=true;
            for(int f=0;f<150;f++){
                now+=1/60f;Time.unscaledTime=now;
                // Physics, then Update, the game's drag, and LateUpdate.
                h.FixedUpdate();
                body.velocity=body.velocity+impulse;impulse=new Vector3();
                pair[0].transform.position=pair[0].transform.position+body.velocity*(1/60f);
                strayed=Math.Max(strayed,f<20?0:Vector3.Distance(pair[0].transform.position,track.guestPos));
                pair[1].transform.position=new Vector3(f*.01f,1,0);
                self=g;g.SceneTick(now);g.Deliver(h);h.Pump(g,now);
                self=h;
                if(!flick && f==20)a.IsDragging=true;
                if(a.IsDragging)pair[0].transform.position=new Vector3(-2,3,0);
                if(f==60){if(flick)a.IsDragging=true;a.IsDragging=false;impulse=new Vector3(9,6,0);}
                h.KeepGuestHolds();
                if(f>=20)shown=Math.Max(shown,Vector3.Distance(pair[0].transform.position,track.guestPos));
                if(a.IsDragging)pair[0].transform.position=new Vector3(-2,3,0); // Another LateUpdate after ours.
            }
            Assert(shown==0 && strayed<.2f && body.velocity.x==0 && h.shared.Count==0,kind+" stays with the guest on screen and through the next physics steps");
            self=g;b.IsDragging=false;now+=.06f;Time.unscaledTime=now;g.SceneTick(now);g.Deliver(h);
            self=h;a.IsDragging=true;a.IsDragging=false;body.velocity=new Vector3(9,6,0);
            h.KeepGuestHolds();h.FixedUpdate();h.SceneTick(now);
            Assert(body.velocity.x==9,kind+" again, once the guest let go, flies freely");
            h.CloseScene();g.CloseScene();
        }
        // Checks stay exact while both hold the same structure.
        {
            var h=new Plugin(true);var g=new Plugin(false);var pair=MovingPair(h,g,50,10);bool exact=true;now+=10;
            self=g;pair[1].GetComponent<Drag>().IsDragging=true;
            for(int f=0;f<240;f++){
                now+=1/60f;Time.unscaledTime=now;
                pair[1].transform.position=new Vector3(f*.01f,1,0);
                self=g;g.SceneTick(now);g.Deliver(h);
                if(f==30){self=h;pair[0].GetComponent<Drag>().IsDragging=true;}
                if(f==120)pair[0].GetComponent<Rigidbody>().delayed=true; // Body and Transform now differ within a frame.
                if(f>=30)pair[0].transform.position=new Vector3(-1,2,0);
                h.Probe(g,now);
                var track=h.tracked[0];Vector3 pos;Quaternion rot;ScenePose(pair[0],out pos,out rot);
                exact&=PoseHash(pos,rot)==PoseHash(track.pos,track.rot) && pos.y==1 && (f<30 || pair[0].transform.position.y==1);
            }
            Assert(exact,"every check covers the exact pose the guest was sent while both hold a structure");
            h.CloseScene();g.CloseScene();
        }
        Time.unscaledTime=clock;
    }
    static void CrowdedRepairTests(){
        var h=new Plugin(true);var g=new Plugin(false);
        const int count=257;
        for(uint i=1;i<=count;i++){
            uint id=i*64;
            var wo=Make(2,id).GetComponent(h.woType);
            wo.transform.position=new Vector3(i,0,0);
            h.registry[id]=wo;g.registry[id]=Make(2,id).GetComponent(g.woType);
        }
        h.CloseScene();h.OpenScene();g.CloseScene();g.OpenScene();
        h.RepairScene(0);h.RepairScene(0);
        h.Pump(g,1);
        bool busy=false;h.ScenePressure(ref busy);
        Assert(busy && h.journal.Count==0 && g.sceneRoots.Count(id=>g.Lookup(id).transform.position.x>0)==64,
            "concentrated repair observes 64 roots per tick and defers the digest");
        for(int i=0;i<4;i++)h.Pump(g,2+i);
        h.ScenePressure(ref busy);
        Assert(!busy && SceneDigest(h)==SceneDigest(g),"coalesced root repairs drain a crowded bucket exactly once");
        for(uint i=1;i<=count;i++)
            h.QueueSite(new Site{id=i*64,asset=2,recipe=41},new SitePlan());
        for(int i=0;i<9;i++)h.SendBuildSites();
        h.sitePackets.Clear();
        h.RepairSites(0);h.RepairSites(0);
        Assert(h.siteQueue.Count<=64 && h.siteRepairs.Pending,"site repair queue leaves capacity for new completions");
        for(int i=0;i<9;i++)h.SendBuildSites();
        Assert(!h.siteRepairs.Pending && h.sitePackets.Count==count && h.siteQueue.Count==0,
            "concentrated site repair drains at 32 sends per tick without duplicate requests");
        h.RepairScene(0);h.RepairSites(0);h.CloseScene();g.CloseScene();
        Assert(!h.rootRepairs.Pending && !h.siteRepairs.Pending,"teardown releases interrupted repair cursors");
    }
    static void SceneFlowTests(){
        var h=new Plugin(true);h.Playing=false;
        for(uint i=1;i<=25000;i++){
            h.journal.Enqueue(new SceneChange{op=Change.Spawn,id=Dynamic+i,asset=1});
            h.journal.Enqueue(new SceneChange{op=Change.Remove,id=Dynamic+i,asset=1});
        }
        h.journal.Enqueue(new SceneChange{op=Change.Health,id=1,asset=1,health=4});
        h.journal.Enqueue(new SceneChange{op=Change.Health,id=1,asset=1,health=3});
        h.CheckSceneLimit();
        Assert(h.journal.Count==1 && h.journal.Peek().health==3,"compact 50000 transient events without losing final health");
        h.Playing=true;h.refuseScene=true;h.SceneTick(1);
        Assert(h.journal.Count==1 && h.outbox.Count==0,"refused scene remains queued");
        h.refuseScene=false;h.SceneTick(2);h.SceneTick(3);
        Assert(h.journal.Count==0 && h.outbox.Count==1,"retry publishes exactly once");
    }
    static void CrowdedDragTests(){
        var h=new Plugin(true);var g=new Plugin(false);
        const uint last=1537;
        foreach(var p in new[]{h,g}){
            for(uint id=1;id<=last;id++){
                var obj=Make(1,id).GetComponent(p.woType);
                p.registry[id]=obj;p.Watch(obj,id);
            }
        }
        var host=h.Lookup(last);var guest=g.Lookup(last);
        var drag=guest.GetComponent<Drag>();
        self=g;drag.IsDragging=true;guest.transform.position=new Vector3(1,0,0);
        drag.IsDragging=true;
        Assert(g.activeDrags.Count==1,"native hold notifications coalesce without scanning the entire scene");
        g.Pump(h,1);
        Assert(g.cursor==192 && host.transform.position.x==1,"guest drag beyond background budget reaches host on first sample");
        guest.transform.position=new Vector3(2,0,0);
        g.Pump(h,1.01f);
        Assert(host.transform.position.x==1,"active drag respects sampling interval");
        g.Pump(h,1.06f);
        Assert(host.transform.position.x==2,"active drag continues at the next 50 ms sample");
        drag.IsDragging=false;guest.transform.position=new Vector3(2.005f,0,0);
        var body=host.GetComponent<Rigidbody>();body.delayed=true;
        g.Pump(h,1.12f);
        Assert(g.activeDrags.Count==0 && body.position.x==2.005f && host.transform.position.x==2,"release sends the final sub-threshold pose before physics updates Transform");
        var track=g.draggable[drag];
        foreach(float lag in new[]{.05f,.15f,.3f}){
            Time.unscaledTime=track.releaseUntil-1f+lag;
            g.ApplyScene(new SceneChange{op=Change.Motion,id=track.id,asset=track.asset,pos=new Vector3(1,0,0)});
            Assert(guest.transform.position.x==2.005f,"pending release ignores stale motion at "+lag);
        }
        h.Pump(g,1.13f);
        host.transform.position=body.position;body.delayed=false;
        Assert(track.release==0,"final ordered release acknowledged");
        Assert(guest.transform.position.x==2.005f && h.cursor==192,"accepted guest drag echoed before background rescan");
        var local=host.GetComponent<Drag>();self=h;local.IsDragging=true;
        host.transform.position=new Vector3(3,0,0);
        h.Pump(g,1.2f);
        Assert(guest.transform.position.x==3,"host drag beyond background budget reaches guest on first sample");
        local.IsDragging=false;host.transform.position=new Vector3(3.001f,0,0);
        h.Pump(g,1.26f);
        Assert(guest.transform.position.x==3.001f && h.activeDrags.Count==0,"host release flushes and retires priority entry");
        self=g;drag.IsDragging=true;
        ((Scene)g.world).DestroyInstance(guest.gameObject);g.SceneTick(1.35f);
        Assert(g.activeDrags.Count==0 && g.outbox.Count==0,"destroyed active drag cannot send a stale pose");
        h.CloseScene();g.CloseScene();
        Assert(h.draggable.Count==0 && g.draggable.Count==0,"teardown clears all drag references");
    }
    // Unheld objects in a crowded world over 10 s at 60 FPS. Returns the longest
    // gaps between two sent poses of one mover and between two visits to any
    // object, then the most visits and the most queued poses in one pass.
    static float[] Crowd(int movers,int count){
        var h=new Plugin(true);
        float gap=0,sweep=0,busy=0,queued=0,sent=0;int looked=0;
        var seen=new float[count+1];
        for(uint id=1;id<=count;id++){
            var obj=Make(1,id).GetComponent(h.woType);h.registry[id]=obj;h.Watch(obj,id);
            var track=h.draggable[obj.GetComponent<Drag>()];seen[id]=10;
            // Every visit asks whether the object is held.
            track.held=()=>{looked++;sweep=Math.Max(sweep,Time.unscaledTime-seen[track.id]);seen[track.id]=Time.unscaledTime;return false;};
        }
        var moving=Enumerable.Range(0,movers).Select(i=>h.tracked[count-1-i*(count/movers)]).ToArray();
        for(int f=0;f<600;f++){
            float now=10+f/60f;Time.unscaledTime=now;looked=0;
            foreach(var v in moving)v.obj.transform.position=new Vector3(f*.05f,v.id,0);
            float before=moving[0].pos.x;int waiting=h.journal.Count;
            self=h;h.SceneTick(now);
            if(moving[0].pos.x!=before){if(sent!=0)gap=Math.Max(gap,now-sent);sent=now;}
            busy=Math.Max(busy,looked);queued=Math.Max(queued,h.journal.Count);h.outbox.Clear();
        }
        h.CloseScene();
        return new[]{gap,sweep,busy,queued};
    }
    // Everything moves and the journal fills. Returns the longest wait of any
    // object for its next pose, over the last 20 of 40 seconds.
    static float Starved(int count,float fps){
        var h=new Plugin(true);
        for(uint id=1;id<=count;id++){var obj=Make(1,id).GetComponent(h.woType);h.registry[id]=obj;h.Watch(obj,id);}
        var sent=new float[count+1];float worst=0;
        for(int f=0;f<fps*40;f++){
            float now=10+f/fps;Time.unscaledTime=now;
            foreach(var v in h.tracked)v.obj.transform.position=new Vector3(f*.05f,v.id,0);
            self=h;h.SceneTick(now);
            while(h.outbox.Count!=0)using(var r=new BinaryReader(new MemoryStream(h.outbox.Dequeue())))
                for(int n=r.ReadInt32();n>0;n--)sent[SceneChange.Read(r).id]=now;
            if(f<fps*20)continue;
            for(int id=1;id<=count;id++)worst=Math.Max(worst,now-Math.Max(sent[id],30));
        }
        h.CloseScene();return worst;
    }
    static void CrowdedMotionTests(){
        float clock=Time.unscaledTime;
        foreach(int count in new[]{192,320,352,384,1024})foreach(float fps in new[]{30f,60f}){
            float wait=Starved(count,fps);
            Console.WriteLine("CROWD all of {0} moving at {1} FPS: longest wait {2:0.00} s",count,fps,wait);
            Assert(wait<(count>384?.75f:.27f),"no object among "+count+" moving ones is left out at "+fps+" FPS");
        }
        foreach(int movers in new[]{1,10,64,300}){
            var r=Crowd(movers,1537);
            Console.WriteLine("CROWD {0} of 1537 moving: pose every {1:0} ms, every object within {2:0} ms, {3} visits, {4} queued",
                movers,r[0]*1000,r[1]*1000,r[2],r[3]);
            Assert(r[2]<=192 && r[1]<.75f && (movers>32 || r[0]<.075f),movers+" moving objects in a crowd are followed closely within the same budget");
        }
        // A small world is still walked completely on every pass.
        var small=Crowd(10,190);
        Assert(small[0]<.075f && small[1]<.075f && small[2]==190,"small world is still visited completely on every pass");
        var h=new Plugin(true);var g=new Plugin(false);
        for(uint id=1;id<=1537;id++)foreach(var p in new[]{h,g}){var obj=Make(1,id).GetComponent(p.woType);p.registry[id]=obj;p.Watch(obj,id);}
        // Thrown by the host from beyond the background scan.
        var item=h.Lookup(1537);var drag=item.GetComponent<Drag>();float now=500;
        self=h;drag.IsDragging=true;h.Pump(g,now);self=h;drag.IsDragging=false;
        float behind=0;
        for(int f=1;f<=60;f++){
            now+=1/60f;Time.unscaledTime=now;item.transform.position=new Vector3(f*.1f,0,0);h.Pump(g,now);
            behind=Math.Max(behind,item.transform.position.x-g.Lookup(1537).transform.position.x);
        }
        Assert(behind<.45f,"thrown item in a crowd is followed from the moment it is let go");
        h.Pump(g,now+.4f);Assert(h.recent.Count==1,"item stays followed briefly after it stops");
        h.Pump(g,now+1);Assert(h.recent.Count==0,"resting item returns to the background scan");
        now+=2;
        for(int i=0;i<10;i++){now+=.06f;item.transform.position=new Vector3(9+i,0,0);h.Pump(g,now);}
        Assert(h.recent.Count==1,"moving item is followed again");
        self=h;((Scene)h.world).DestroyInstance(item.gameObject);h.Pump(g,now+.06f);
        Assert(h.recent.Count==0 && !g.Lookup(1537),"removed item is no longer followed");
        // Machinery that never stops must not keep a thrown item out.
        item=h.Lookup(1536);drag=item.GetComponent<Drag>();now+=1;
        for(int i=0;i<20;i++){now+=.06f;for(uint id=1;id<=40;id++)h.Lookup(id).transform.position=new Vector3(i,id,0);h.Pump(g,now);}
        Assert(h.recent.Count==RecentLimit,"number of followed objects is bounded");
        self=h;drag.IsDragging=true;h.Pump(g,now+=.06f);self=h;drag.IsDragging=false;h.Pump(g,now+=.06f);
        Assert(h.recent.Count==RecentLimit && h.draggable[drag].recent && h.recent.Contains(h.draggable[drag]) && h.recent.All(v=>v.recent) &&
            h.tracked.Count(v=>v.recent)==RecentLimit,"thrown item replaces another moving object when the list is full");
        h.CloseScene();g.CloseScene();
        Time.unscaledTime=clock;
    }
    static void Main(){
        CrowdedRepairTests();
        MovingCheckTests();
        GlideTests();
        ThrowTests();
        SharedHoldTests();
        SceneFlowTests();
        CrowdedDragTests();
        CrowdedMotionTests();
        RepairTests();
        JoinDuringBuild();
        QuestTests();HeldItemTests();
        LifecycleTests();
        var h=new Plugin(true);var g=new Plugin(false);
        var drop=(WorldObject)Make(1,9).GetComponent(typeof(WorldObject));
        drop.GetComponent<StackItem>().Amount=17;
        drop.transform.position=new Vector3(2,1,0);
        self=h;Spawned(drop);h.Pump(g,1);
        uint key=h.NetworkId(drop);var replica=g.Lookup(key);
        Assert(key>=Dynamic && replica && Id(replica)==81 && g.NetworkId(replica)==key && replica.GetComponent<StackItem>().Amount==17,"new drop uses host alias, guest native ID and exact stack");
        drop.transform.SetPositionAndRotation(new Vector3(3,1,0),Quaternion.Euler(new Vector3(0,73,0)));
        h.Pump(g,2);
        Assert(replica.transform.position.x==3 && replica.transform.eulerAngles.y==73,"motion and orientation");
        h.journal.Enqueue(new SceneChange{op=Change.Health,id=key,asset=1,health=4,kind=1});
        h.Pump(g,3);
        Assert(replica.GetComponent<Health>().CurrentHealth==4,"absolute health replay");
        replica.GetComponent<Drag>().IsDragging=true;replica.transform.position=new Vector3(4,1,0);
        var wall=new GameObject().Add<BoxCollider>();
        Physics.overlap=wall;
        g.Pump(h,3.2f);Assert(drop.transform.position.x==3 && Physics.overlaps>0,"drag into occupied destination rejected");
        Physics.overlap=drop.GetComponent<BoxCollider>();Physics.sweep=wall;
        int casts=Physics.casts;
        g.Pump(h,3.5f);Assert(drop.transform.position.x==3 && Physics.casts>casts,"drag through wall rejected despite clear destination");
        Physics.sweep=Physics.overlap;
        g.Pump(h,4);Assert(drop.transform.position.x==4,"nearby guest drag ignores own collider");
        Physics.sweep=Physics.overlap=null;
        replica.transform.position=new Vector3(42,1,0);g.Pump(h,5);
        Assert(drop.transform.position.x==4,"distant guest drag refused");
        replica.GetComponent<Drag>().IsDragging=false;
        g.Pump(h,5.4f);
        h.Pump(g,5.5f);
        Assert(replica.transform.position.x==4,"rejected drag corrected on next tick");
        self=h;((Scene)h.world).DestroyInstance(drop.gameObject);h.Pump(g,6);
        Assert(!g.Lookup(key) && !replica,"host removal clears alias");
        var replacement=(WorldObject)Make(2,9).GetComponent(typeof(WorldObject));
        self=h;Spawned(replacement);h.Pump(g,7);
        uint second=h.NetworkId(replacement);
        var built=g.Lookup(second);
        built.transform.position=new Vector3(0,4,0);
        g.Pump(h,7.2f);
        Assert(built.transform.position.y==0,"delayed guest terrain snap corrected after Start");
        replacement.transform.position=new Vector3(1,0,1);
        h.Pump(g,7.3f);
        Assert(built.transform.position.x==1,"post-construction pose change follows host for static machine");
        Assert(second!=key && g.Lookup(second) && g.indexDirty && h.indexDirty,"reused native ID gets fresh alias, machine invalidates cache");
        h.journal.Enqueue(new SceneChange{op=Change.Remove,id=key,asset=2});
        h.journal.Enqueue(new SceneChange{op=Change.Remove,id=81,asset=2});
        h.Pump(g,8);
        Assert(g.Lookup(second),"stale alias and stale checkpoint ID cannot delete new building");
        g.ApplyScene(new SceneChange{op=Change.Spawn,id=Dynamic+20,asset=3,health=1});
        Assert(!g.Lookup(Dynamic+20),"player prefab refused");
        Reject(new SceneChange{op=Change.Motion,id=5,pos=new Vector3(float.NaN,0,0)});
        Reject(new SceneChange{op=Change.Spawn,id=3});
        Reject(new SceneChange{op=Change.Health,id=5,health=-2});
        Reject(new SceneChange{op=Change.Remove,id=0});
        Assert(true,"invalid motion, spawn, health and ID refused");
        foreach(bool flies in new[]{true,false}){
            var reply=Encode(new SceneChange{op=Change.DragReply,id=5,asset=1,release=7,flies=flies}.Write);
            using(var r=new BinaryReader(new MemoryStream(reply))){
                var back=SceneChange.Read(r);
                Assert(back.flies==flies && back.release==7 && r.BaseStream.Position==reply.Length,"drag reply says whether the item flies: "+flies);
            }
            foreach(byte bad in new byte[]{2,255}){
                reply[reply.Length-1]=bad;bool refused=false;
                using(var r=new BinaryReader(new MemoryStream(reply)))try{SceneChange.Read(r);}catch(InvalidDataException){refused=true;}
                Assert(refused,"drag reply with verdict "+bad+" is refused");
            }
        }
        Reject(new SceneChange{op=Change.DragReply,id=5,asset=1,flies=true});
        self=h;var pc=Make(9,65).GetComponent(typeof(WorldObject));
        Spawned(pc);CraftedProduct(null,new Product(),true);h.Pump(g,10);
        Assert(g.Lookup(h.NetworkId(pc)) && Model(g.Lookup(h.NetworkId(pc)))==9,"plain craft output replicated without health or pickup");
        self=g;
        var local=Make(2,63).GetComponent(typeof(WorldObject));
        local.transform.position=new Vector3(2,0,1);
        Spawned(local);
        var build=new SceneChange{op=Change.Spawn,id=Dynamic+40,asset=2,health=10,pos=local.transform.position,scale=Vector3.one};
        g.ApplyScene(build);g.ApplyScene(build);
        Assert(g.Lookup(build.id)==local,"exact recent partner build and repeated packet use one table");
        build.id++;
        g.ApplyScene(build);
        Assert(g.Lookup(build.id)!=local && g.Lookup(build.id).transform.position.y==0,"distinct host IDs survive and host pose overrides guest snap");
        g.ApplyScene(new SceneChange{op=Change.Motion,id=build.id,asset=2,pos=new Vector3(2,9,1)});
        g.Pump(h,11.5f);
        Assert(g.Lookup(build.id).transform.position.y==9,"delayed correction cannot overwrite newer host motion");
        var nearby=Make(2,64).GetComponent(typeof(WorldObject));
        nearby.transform.position=new Vector3(2.1f,0,1);Spawned(nearby);build.id++;
        g.ApplyScene(build);
        Assert(g.Lookup(build.id)!=nearby && nearby,"adjacent structure stays separate");
        build.id++;build.pos=nearby.transform.position;Time.unscaledTime+=2;g.ApplyScene(build);
        Assert(g.Lookup(build.id)!=nearby && nearby,"expired local build is never rebound");
        // The synthetic aliases above used a separate journal sequence.
        h.CloseScene();g.CloseScene();h=new Plugin(true);g=new Plugin(false);
        ActionTests(h,g);
        BuildSiteTests(h,g);
        h.CloseScene();g.CloseScene();
        Assert(h.tracked.Count==0 && g.replicas.Count==0,"scene cleanup");
    }
}
