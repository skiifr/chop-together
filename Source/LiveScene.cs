using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

public partial class Plugin {
    Type woType,itemType,dragType,furnitureType,placeType,costType,toolType,heldType;
    MethodInfo createWorld,findPrefab;
    object world,assets;
    IDictionary registry;
    bool recording,replaying;
    // DestroyInstance raises the game's despawn callback immediately but
    // Unity only unregisters the object at frame end. Key pending calls by
    // the actual component, never by the reusable native numeric ID.
    readonly HashSet<Component> destroying=new HashSet<Component>();
    readonly HashSet<uint> retiredNative=new HashSet<uint>();
    readonly Dictionary<uint,Component> checkpointObjects=new Dictionary<uint,Component>();
    uint latestSpawn;
    uint serial=Dynamic;
    const uint Dynamic=0x80000000;
    readonly Dictionary<Component,uint> ids=new Dictionary<Component,uint>();
    readonly Dictionary<uint,Component> replicas=new Dictionary<uint,Component>();
    readonly HashSet<Component> waiting=new HashSet<Component>();
    readonly HashSet<Component> products=new HashSet<Component>();
    readonly HashSet<Component> finished=new HashSet<Component>();
    readonly Queue<Component> births=new Queue<Component>();
    // Keep synchronous native spawns unpublished until every cost and the
    // returned world object have been verified. A failed CreateInstance can
    // already have called the inner CreateWorldObjectInstance postfix.
    List<Component> placementSpawns;
    readonly HashSet<uint> unpublished=new HashSet<uint>();
    readonly Queue<SceneChange> journal=new Queue<SceneChange>();
    readonly List<Tracked> tracked=new List<Tracked>();
    // Guest terrain and placement scripts may run in Start, after Awake and
    // the network spawn. Keep only a short-lived correction for static builds.
    readonly Dictionary<uint,SceneChange> settling=new Dictionary<uint,SceneChange>();
    readonly Queue<Settle> settleQueue=new Queue<Settle>();
    struct Settle { public uint id; public float at; }
    void SettleBuilds(float now){
        for(int i=0;i<32 && settleQueue.Count!=0 && now>=settleQueue.Peek().at;i++){
            uint id=settleQueue.Dequeue().id;
            SceneChange e;
            if(!settling.TryGetValue(id,out e))continue;
            settling.Remove(id);
            var wo=Lookup(id);
            if(!wo || destroying.Contains(wo) || wo.GetComponent(dragType) || Model(wo)!=e.asset)continue;
            var rot=Quaternion.Euler(e.angles);
            if((wo.transform.position-e.pos).sqrMagnitude>.000001f ||
               Quaternion.Angle(wo.transform.rotation,rot)>.05f)
                MoveReplica(wo,e.pos,rot);
        }
    }
    // Guest display only. Replays received poses of loose items over a short
    // delay instead of jumping 20 times a second. Never predicts. Packets carry
    // no host time, so spacing comes from arrivals. Several poses in one frame
    // are a burst after a stall and are spread out in their original order.
    sealed class Glide {
        const float Lead=.1f,Longest=.45f,Pause=.6f,Shortest=.005f;
        const int Most=32;
        struct Step { public Vector3 pos;public Quaternion rot;public float at; }
        readonly List<Step> fresh=new List<Step>();
        readonly Queue<Step> path=new Queue<Step>();
        Step from;
        float end,arrived=float.MinValue,gap=.05f;
        public Component obj;
        public Tracked track;
        public Transform parent;
        Vector3 tail;
        bool stalled;
        public Vector3 goal;
        public bool Idle {get{return fresh.Count==0 && path.Count==0;}}
        public int Queued {get{return fresh.Count+path.Count;}}
        public void Add(Vector3 pos,Quaternion rot){
            if(fresh.Count==Most)fresh.RemoveAt(0);
            fresh.Add(new Step{pos=pos,rot=rot});goal=pos;
        }
        public bool Expired(float now){return Idle && now-arrived>1;}
        void Schedule(float now,Vector3 pos,Quaternion rot){
            int n=fresh.Count;
            bool single=n==1;
            float wait=now-arrived;arrived=now;
            if(wait/n<=Pause)gap=(gap+Clamp(wait/n,.02f,Longest))*.5f;
            // A guest frame stall can outlast the queue. Show the waypoints that
            // were never displayed before the new ones, starting from here.
            // If the last plan was never played either, frames are slower than
            // the poses. Show the newest old waypoint so playback moves on.
            bool overdue=end<=now && path.Count!=0;
            if(overdue && stalled){
                while(path.Count!=0){var old=path.Dequeue();pos=old.pos;rot=old.rot;}
            }else if(overdue){
                fresh.InsertRange(0,path);path.Clear();
                if(fresh.Count>Most)fresh.RemoveRange(0,fresh.Count-Most);
                n=fresh.Count;
            }
            stalled=overdue;
            // Never fall further behind. Under a flood keep only the newest.
            if(Math.Max(now,end)+Shortest*n>now+Longest){
                path.Clear();fresh.RemoveRange(0,n-1);n=1;end=0;
            }
            float lead=Math.Max(Lead,gap),finish;
            if(end>now)finish=(end+gap*n)*.7f+(now+lead)*.3f;
            else{
                // The object may have moved locally since the last pose.
                from=new Step{pos=pos,rot=rot,at=now};
                finish=now+(single && wait<Pause?Clamp(wait,Lead,Longest):Math.Max(Lead,.03f*n));
            }
            float begin=Math.Max(now,end);
            finish=Math.Max(Math.Min(finish,now+Longest),begin+Shortest*n);
            // Replay a burst at one steady speed along its waypoints.
            var at=end>now?tail:pos;
            float length=0,walked=0;
            for(int i=0;i<n;i++)length+=.001f+Vector3.Distance(i==0?at:fresh[i-1].pos,fresh[i].pos);
            for(int i=0;i<n;i++){
                var step=fresh[i];
                walked+=.001f+Vector3.Distance(at,step.pos);at=step.pos;
                step.at=i==n-1?finish:begin+(finish-begin)*(walked/length);
                path.Enqueue(step);
            }
            tail=at;
            end=finish;fresh.Clear();
        }
        static float Clamp(float x,float low,float high){return Math.Max(low,Math.Min(high,x));}
        // False while waiting for another pose. Native physics runs then.
        public bool Next(float now,ref Vector3 pos,ref Quaternion rot){
            if(fresh.Count!=0)Schedule(now,pos,rot);else stalled=false;
            if(path.Count==0)return false;
            while(path.Count!=0 && now>=path.Peek().at)from=path.Dequeue();
            if(path.Count==0){pos=from.pos;rot=from.rot;return true;}
            var to=path.Peek();
            float f=(now-from.at)/(to.at-from.at);
            pos=from.pos+(to.pos-from.pos)*f;rot=Quaternion.Slerp(from.rot,to.rot,f);
            return true;
        }
    }
    const int GlideLimit=256;
    const float GlideJump=5;
    readonly Dictionary<uint,Glide> glides=new Dictionary<uint,Glide>();
    readonly List<uint> glidesDone=new List<uint>();
    partial void SmoothItems(ref bool on);
    // Only objects outside the building check may lag behind the host. Checked
    // structures must show the received pose at once.
    bool StartGlide(Component wo,SceneChange e){
        bool on=false;
        SmoothItems(ref on);
        if(!on || wire.Host || CarriedItem(wo))return false;
        var rot=Quaternion.Euler(e.angles);
        Glide glide;
        if(glides.TryGetValue(e.id,out glide)){
            // Native physics may have moved an idle item far from its last goal.
            if(glide.obj!=wo || glide.parent!=wo.transform.parent ||
               Vector3.Distance(glide.Idle?wo.transform.position:glide.goal,e.pos)>GlideJump)return false;
            glide.Add(e.pos,rot);return true;
        }
        if(glides.Count>=GlideLimit || sceneRoots.Contains(e.id) || BuildingRoot(wo))return false;
        float distance=Vector3.Distance(wo.transform.position,e.pos);
        // Periodic refreshes of a resting item need no motion.
        if(distance>GlideJump || (distance<.001f && Quaternion.Angle(wo.transform.rotation,rot)<.1f))return false;
        glide=new Glide{obj=wo,parent=wo.transform.parent};
        var drag=wo.GetComponent(dragType);
        if(drag)draggable.TryGetValue(drag,out glide.track);
        glide.Add(e.pos,rot);glides[e.id]=glide;
        return true;
    }
    // Guest display only. A released item keeps its own native flight, so it is
    // ahead of the host's by one round trip. Pulling it onto each older host
    // pose would snap it back. While the host's poses follow the path already
    // shown here, wait, then settle on the host's last pose. Any other pose
    // ends this at once. Structures never take part.
    sealed class Flight {
        public const float Longest=3,Quiet=.5f,Near=.5f;
        public readonly List<Vector3> path=new List<Vector3>();
        public Transform parent;
        public SceneChange last; // Newest host pose. ID 0 until the reply.
        public float heard,until;
        public void Mark(Vector3 at){
            if(path.Count==0 || (path[path.Count-1]-at).sqrMagnitude>.01f)path.Add(at);
        }
        public bool Follows(Vector3 pos){
            foreach(var at in path)if((at-pos).sqrMagnitude<Near*Near)return true;
            return false;
        }
    }
    readonly List<Tracked> flights=new List<Tracked>();
    void EndFlight(Tracked v){
        if(v.flight==null)return;
        v.flight=null;flights.Remove(v);
    }
    void FlightTick(float now){
        for(int i=flights.Count-1;i>=0;i--){
            var v=flights[i];var f=v.flight;
            if(!v.obj || !v.drag || destroying.Contains(v.obj) || v.held() || v.obj.transform.parent!=f.parent ||
               CarriedItem(v.obj) || (v.release!=0 && now>=v.releaseUntil)){EndFlight(v);continue;}
            var pos=v.obj.transform.position;
            f.Mark(pos);
            if(v.release!=0)continue;
            var body=v.obj.GetComponent<Rigidbody>();
            bool still=!body || body.isKinematic || body.velocity.sqrMagnitude<.04f;
            if(now<f.until && !(still && now-f.heard>=Flight.Quiet))continue;
            var end=f.last;
            EndFlight(v);ShowMotion(v.obj,end);
        }
    }
    void ShowMotion(Component wo,SceneChange e){
        if(!StartGlide(wo,e))PlaceReplica(e.id,wo,e.pos,Quaternion.Euler(e.angles));
    }
    bool CarriedItem(Component wo){return player && wo.transform.IsChildOf(player.transform);}
    void GlideTick(float now){
        if(glides.Count==0)return;
        bool on=false;
        SmoothItems(ref on);
        foreach(var pair in glides){
            var g=pair.Value;
            // Native code can attach an item without marking it as dragged.
            if(!g.obj || destroying.Contains(g.obj) || g.obj.transform.parent!=g.parent || CarriedItem(g.obj) || (g.track!=null && g.track.drag && g.track.held())){glidesDone.Add(pair.Key);continue;}
            var t=g.obj.transform;
            Vector3 pos=t.position;Quaternion rot=t.rotation;
            // Switched off part way: go straight to the newest pose.
            if(!g.Next(on?now:float.MaxValue,ref pos,ref rot)){
                if(!on || g.Expired(now))glidesDone.Add(pair.Key);
                continue;
            }
            t.SetPositionAndRotation(pos,rot);
            if(!on)glidesDone.Add(pair.Key);
            // The body stays under native control, so nothing can be left
            // frozen. Only stop it building up speed between two poses.
            SetSpeed(g.obj,new Vector3());
        }
        foreach(uint id in glidesDone)glides.Remove(id);
        glidesDone.Clear();
    }
    // Jump to an exact pose. While smoothing, a loose item needs both poses set.
    // An older Transform could replace the body pose at the next physics step,
    // or become the start of the next glide.
    void PlaceReplica(uint id,Component wo,Vector3 pos,Quaternion rot){
        bool on=false;
        SmoothItems(ref on);
        if(glides.Remove(id) || (on && !wire.Host && !sceneRoots.Contains(id)))wo.transform.SetPositionAndRotation(pos,rot);
        MoveReplica(wo,pos,rot);
    }
    readonly HashSet<Component> watching=new HashSet<Component>();
    // A drag can start far beyond the rolling background scan. The native
    // setter marks the active object directly, including very short holds.
    readonly Dictionary<Component,Tracked> draggable=new Dictionary<Component,Tracked>();
    readonly List<Tracked> activeDrags=new List<Tracked>();
    // Host only. Objects that moved within the last half second are looked at on
    // every pass, inside the same budget. The rest of the pass still walks on
    // through the world, so at most a sixth of it is given up.
    const int RecentLimit=32;
    readonly List<Tracked> recent=new List<Tracked>();
    void Follow(Tracked v,float now,bool released=false){
        v.moved=now;
        if(v.recent)return;
        if(recent.Count>=RecentLimit){
            if(!released)return;
            recent[0].recent=false;recent.RemoveAt(0);
        }
        v.recent=true;recent.Add(v);
    }
    int cursor,sceneMiss;
    float scanTime;
    enum Change:byte {Spawn,Remove,Health,Motion,Restore,Slot,DragReply}
    struct SceneChange {
        public Change op;
        public uint id,parent,release;
        public bool flies; // The host applied the speed of this release.
        public int slot,parentAsset;
        public int asset,amount,health,kind;
        public Vector3 pos,angles,scale;
        public void Write(BinaryWriter w){
            w.Write((byte)op);w.Write(id);w.Write(asset);
            if(op==Change.Remove)return;
            if(op==Change.Health){w.Write(health);w.Write(kind);return;}
            WritePosition(w,pos);WritePosition(w,angles);
            if(op==Change.DragReply){w.Write(release);w.Write((byte)(flies?1:0));return;}
            if(op==Change.Slot){w.Write(parent);w.Write(parentAsset);w.Write(slot);}
            if(op!=Change.Motion){WritePosition(w,scale);w.Write(amount);w.Write(health);}
        }
        public static SceneChange Read(BinaryReader r){
            var e=new SceneChange{op=(Change)r.ReadByte(),id=r.ReadUInt32(),asset=r.ReadInt32()};
            if(e.id==0 || e.op>Change.DragReply)throw new InvalidDataException("Bad scene event");
            if(e.op==Change.Remove)return e;
            if(e.op==Change.Health){
                e.health=r.ReadInt32();e.kind=r.ReadInt32();
                if(e.kind<0||e.kind>15||e.health<0)throw new InvalidDataException("Bad health");
                return e;
            }
            e.pos=ReadPosition(r);e.angles=ReadPosition(r);
            if(e.op==Change.DragReply){
                e.release=r.ReadUInt32();
                if(e.release==0)throw new InvalidDataException("Missing drag release");
                byte flies=r.ReadByte();
                if(flies>1)throw new InvalidDataException("Bad drag reply");
                e.flies=flies==1;
                return e;
            }
            if(e.op==Change.Slot){
                e.parent=r.ReadUInt32();e.parentAsset=r.ReadInt32();e.slot=r.ReadInt32();
                if(e.parent==0 || e.parent==e.id || e.parentAsset==0 || e.slot<0 || e.slot>=SlotLimit)
                    throw new InvalidDataException("Bad slot");
            }
            if(e.op!=Change.Motion){
                e.scale=ReadPosition(r);e.amount=r.ReadInt32();e.health=r.ReadInt32();
                if((e.op==Change.Spawn && e.id<Dynamic) || !(e.scale.sqrMagnitude<=30000) ||
                   e.amount<0 || e.amount>1000000 || (e.op!=Change.Spawn && (e.amount!=0 || e.asset==0 || e.health< -1)))
                    throw new InvalidDataException("Bad spawn");
            }
            return e;
        }
    }
    class Tracked {
        public Component obj,drag;
        public Vector3 pos;
        public Quaternion rot;
        public int asset;
        public uint id;
        public Func<bool> held;
        public bool priority;
        public uint release;
        public float releaseUntil;
        public Flight flight;
        // Host only. The guest held this first, until this time at the latest.
        public float guestUntil,sharedUntil;
        public Vector3 guestPos;
        public Quaternion guestRot;
        public float refresh;
        public bool recent;
        public float moved;
    }
    void InstallScene(Assembly game,Harmony h){
        woType=game.GetType("WorldObjects.WorldObject",true);
        itemType=game.GetType("WorldObjects.Items.Item",true);
        dragType=game.GetType("WorldObjects.Draggable",true);
        h.Patch(AccessTools.PropertySetter(dragType,"IsDragging"),postfix:new HarmonyMethod(typeof(Plugin),"DragChanged"));
        furnitureType=game.GetType("WorldObjects.PlaceableFurniture",true);
        placeType=game.GetType("WorldObjects.Items.ItemActions.SpawnObjectAtHitPosition",true);
        costType=game.GetType("WorldObjects.Items.ItemActions.ChangePlayerInventory",true);
        creditType=game.GetType("WorldObjects.Items.ItemActions.ChangeTargetInventory",true);
        vitalType=game.GetType("WorldObjects.Items.ItemActions.ChangePlayerHealth",true);
        boostType=game.GetType("WorldObjects.Items.ItemActions.ChangePlayerStatValue",true);
        questType=game.GetType("Service.Mission.Mission",true);
        toolType=game.GetType("WorldObjects.Items.ItemActions.ChangeTargetHealth",true);
        heldType=game.GetType("WorldObjects.Player.CurrentItem",true);
        var service=game.GetType("Service.WorldObject.WorldObjectServiceImpl",true);
        var methods=service.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance)
            .Where(m=>m.Name=="CreateWorldObjectInstance").ToArray();
        createWorld=methods.Single(m=>m.GetParameters()[0].ParameterType==typeof(int));
        h.Patch(methods.Single(m=>m.GetParameters()[0].ParameterType==typeof(GameObject)),
            postfix:new HarmonyMethod(typeof(Plugin),"Spawned"));
        var destroy=service.GetMethod("DestroyInstance",new[]{typeof(GameObject)});
        if(destroy==null)throw new MissingMethodException(service.FullName,"DestroyInstance(GameObject)");
        h.Patch(destroy,prefix:new HarmonyMethod(typeof(Plugin),"BeginDespawn"),
            finalizer:new HarmonyMethod(typeof(Plugin),"EndDespawn"));
    }
    static bool BeginDespawn(object __instance,GameObject __0,ref Component __state){
        __state=null;
        var p=self;
        if(!p || !p.recording || p.wire==null || !ReferenceEquals(__instance,p.world) || !__0)return true;
        try{
            var wo=__0.GetComponent(p.woType);
            if(!wo || wo.GetComponent(p.playerType))return true;
            if(!p.ids.ContainsKey(wo) && !p.watching.Contains(wo) && !p.waiting.Contains(wo)){
                Component original;
                if(!p.checkpointObjects.TryGetValue((uint)Call(wo,"GetWorldObjectID"),out original) ||
                   !ReferenceEquals(original,wo))return true;
            }
            if(!p.destroying.Add(wo))return false;
            __state=wo;
        }catch(Exception e){p.Logger.LogWarning("Despawn guard: "+e.GetBaseException().Message);}
        return true;
    }
    static Exception EndDespawn(Exception __exception,Component __state){
        if(__exception!=null && self && !ReferenceEquals(__state,null))self.destroying.Remove(__state);
        return __exception;
    }
    void OpenScene(){
        world=Field(Prop(player,"WorldObject"),"worldObjectService");
        registry=(IDictionary)Field(world,"worldObjectsDict");
        assets=Field(world,"assetService");
        findPrefab=AccessTools.Method(assets.GetType(),"GetWorldObjectPrefab",new[]{typeof(int)});
        recording=true;indexDirty=true;
        // A trigger can remove plain saved scenery with no Health or Collectable.
        // Do not grant a new local object ownership of a recycled checkpoint ID.
        foreach(DictionaryEntry pair in registry){
            var initial=pair.Value as Component;uint id=(uint)pair.Key;
            if(id>0 && id<Dynamic && initial && woType.IsInstanceOfType(initial)){
                checkpointObjects[id]=initial;
                if(BuildingRoot(initial)){
                    RememberRoot(id);
                    // Match live births, which watch any physical structure.
                    if(initial.GetComponent<Rigidbody>())Watch(initial,id);
                }
            }
        }
        foreach(Type t in new[]{dragType,collectType,furnitureType})
            foreach(Component c in Object.FindObjectsOfType(t)){
                var wo=c.GetComponent(woType);
                if(wo)Watch(wo,NetworkId(c));
            }
        CacheInitialSites();
    }
    partial void CacheInitialSites();
    partial void CacheBuildSite(Component wo,uint id);
    partial void BuildSiteTick(float now);
    partial void ClearBuildSites();
    partial void SendBuildSites();
    void CloseScene(){
        ClearBuildSites();
        sceneRoots.Clear();sceneTombs.Clear();pendingFurniture.Clear();
        rootRepairs.Clear();
        destroying.Clear();retiredNative.Clear();checkpointObjects.Clear();latestSpawn=0;
        recording=false;world=null;assets=null;registry=null;indexDirty=true;
        glides.Clear();settling.Clear();settleQueue.Clear();localBuilds.Clear();journal.Clear();unpublished.Clear();products.Clear();finished.Clear();waiting.Clear();births.Clear();ids.Clear();replicas.Clear();tracked.Clear();watching.Clear();
        cursor=sceneMiss=0;serial=Dynamic;scanTime=nextTool=nextPlacement=nextHostDrop=nextGuestDrop=nextUse=0;
        heldUses.Clear();questSent.Clear();unheard.Clear();
        draggable.Clear();activeDrags.Clear();shared.Clear();recent.Clear();flights.Clear();lastRelease=0;
        dragCredits=4;lastDragCheck=0;compactAt=4096;
    }
    uint NetworkId(Component c){
        var wo=c.GetComponent(woType);uint key;
        if(!wo)return Id(c);
        if(ids.TryGetValue(wo,out key))return key;
        // While a host spawn awaits its alias, its local ID may belong to
        // a different pickup or storage on the guest.
        if(waiting.Contains(wo))return 0;
        key=(uint)Call(wo,"GetWorldObjectID");
        return retiredNative.Contains(key)?0:key;
    }
    // Unity keeps the components alive until OnDestroy. Story and build
    // replay still need the anchors, but no new action may spend stock here.
    bool Despawning(Component part){
        return destroying.Count!=0 && part && destroying.Contains(part.GetComponent(woType));
    }
    Component Lookup(uint id){
        if(id==0 || registry==null)return null;
        Component wo;
        // Restored checkpoint roots keep their save key even if the native
        // service allocated a different ID on this machine.
        if(replicas.TryGetValue(id,out wo))return wo?wo:null;
        if(id>=Dynamic)return null;
        if(retiredNative.Contains(id))return null;
        wo=registry[id] as Component;
        return wo && !ids.ContainsKey(wo) && !waiting.Contains(wo)?wo:null;
    }
    void Watch(Component wo,uint id){
        if(id==0 || !watching.Add(wo))return;
        var v=new Tracked{obj=wo,id=id,asset=Model(wo),pos=wo.transform.position,
            rot=wo.transform.rotation,drag=wo.GetComponent(dragType)};
        if(v.drag){
            // Bind the accessor once for the rolling fallback scan, avoiding
            // per-sample reflection, argument arrays and boxed booleans.
            v.held=(Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>),v.drag,AccessTools.PropertyGetter(dragType,"IsDragging"));
            draggable[v.drag]=v;
        }
        tracked.Add(v);
    }
    // A guest can already have a native construction from a local build event
    // when the corresponding host spawn arrives. Only reuse a new, exact match.
    // Never search the save, delete a neighbour, or coalesce two host IDs.
    struct LocalBuild { public Component obj;public float expires; }
    readonly List<LocalBuild> localBuilds=new List<LocalBuild>();
    bool Structure(Component obj){
        if(obj.GetComponent(furnitureType) || obj.GetComponent(crafterType) || obj.GetComponent(inventoryType))return true;
        var box=obj.GetComponent<BoxCollider>();
        return box && box.enabled && !box.isTrigger && !obj.GetComponent(itemType) &&
            !obj.GetComponent(collectType) && (bool)Field(obj,"serializeWorldObject");
    }
    // Only durable, registered construction participates in reconciliation.
    // The normal scene journal still carries short-lived pickups and effects.
    readonly HashSet<uint> sceneRoots=new HashSet<uint>();
    readonly Dictionary<uint,int> sceneTombs=new Dictionary<uint,int>();
    readonly Queue<uint> pendingFurniture=new Queue<uint>();
    const int SlotLimit=128;
    // A mismatch must not walk every site and root once for each of 64
    // buckets. Capture only an end cursor. New births already have a journal
    // record, and an older root may have become a tombstone before its turn.
    sealed class RepairIndex<T> {
        sealed class Bucket {
            public readonly List<T> keys=new List<T>();
            public int next,end;
        }
        readonly Bucket[] buckets=new Bucket[64];
        readonly Queue<Bucket> queue=new Queue<Bucket>();
        public bool Pending {get{return queue.Count!=0;}}
        public void Add(uint id,T key){
            int index=(int)(id%64);
            if(buckets[index]==null)buckets[index]=new Bucket();
            buckets[index].keys.Add(key);
        }
        public void Request(int index){
            if(index<0 || index>=64)return;
            var bucket=buckets[index];
            if(bucket==null || bucket.next<bucket.end)return;
            bucket.next=0;bucket.end=bucket.keys.Count;
            queue.Enqueue(bucket);
        }
        public T Take(){
            var bucket=queue.Peek();
            T key=bucket.keys[bucket.next++];
            if(bucket.next==bucket.end)queue.Dequeue();
            return key;
        }
        public void Clear(){
            Array.Clear(buckets,0,buckets.Length);queue.Clear();
        }
    }
    readonly RepairIndex<uint> rootRepairs=new RepairIndex<uint>();
    void RememberRoot(uint id){
        if(sceneRoots.Add(id) && wire.Host)rootRepairs.Add(id,id);
    }
    int compactAt=4096;
    void CompactLoadingScene(){
        // Before the first send, transient object lifetimes can cancel. Never
        // remove building tombstones or objects referenced by a slot binding.
        var all=journal.ToArray();
        var spawned=new HashSet<uint>();var gone=new HashSet<uint>();
        var keep=new HashSet<uint>();var latest=new Dictionary<ulong,int>();
        for(int i=0;i<all.Length;i++){
            var e=all[i];
            if(e.op==Change.Spawn)spawned.Add(e.id);
            if(e.op==Change.Remove && spawned.Contains(e.id) && !sceneTombs.ContainsKey(e.id))gone.Add(e.id);
            if(e.op==Change.Slot || e.op==Change.Restore){keep.Add(e.id);keep.Add(e.parent);}
            if(e.op==Change.Motion || e.op==Change.Health)latest[((ulong)e.id<<8)|(byte)e.op]=i;
        }
        foreach(var site in queuedSites)keep.Add(site.id);
        journal.Clear();
        for(int i=0;i<all.Length;i++){
            var e=all[i];
            if(gone.Contains(e.id) && !keep.Contains(e.id)){unpublished.Remove(e.id);continue;}
            if((e.op==Change.Motion || e.op==Change.Health) && latest[((ulong)e.id<<8)|(byte)e.op]!=i)continue;
            journal.Enqueue(e);
        }
        compactAt=Math.Min(32769,journal.Count+4096);
    }
    void CheckSceneLimit(){
        if(!Playing && journal.Count>=compactAt)CompactLoadingScene();
        if(journal.Count>32768 || births.Count>32768)
            throw new IOException("Scene event limit exceeded. Rejoin the world.");
    }
    partial void ScenePressure(ref bool busy){
        CheckSceneLimit();
        busy=rootRepairs.Pending || siteRepairs.Pending || pendingFurniture.Count!=0 ||
             births.Count!=0 || journal.Count!=0 || siteQueue.Count!=0;
    }
    bool BuildingRoot(Component wo){
        return wo && !wo.GetComponent(playerType) && !wo.GetComponent(collectType) &&
            !wo.GetComponent(itemType) && Structure(wo) && Model(wo)!=0;
    }
    IList FurnitureSlots(Component wo){
        var furniture=wo.GetComponent(furnitureType);
        return furniture?Field(furniture,"subFurnitureSlots") as IList:null;
    }
    Component SlotObject(IList slots,int index){
        var c=slots!=null && index<slots.Count?slots[index] as Component:null;
        return c && crafterType.IsInstanceOfType(c)?c.GetComponent(woType):null;
    }
    // Awake detaches registered child crafters. Give these the same alias
    // semantics as direct spawns, without manufacturing a second child.
    uint SlotId(uint parent,Component child,bool bind){
        uint id;
        if(ids.TryGetValue(child,out id))return id;
        if(parent<Dynamic)return NetworkId(child);
        if(!bind || !wire.Host || waiting.Contains(child))return 0;
        id=++serial;ids[child]=id;replicas[id]=child;indexDirty=true;
        return id;
    }
    // MoveReplica writes the body when there is one. Transform keeps the old
    // pose until the next physics step, so read back what was written.
    static void ScenePose(Component wo,out Vector3 pos,out Quaternion rot){
        var body=wo.GetComponent<Rigidbody>();
        if(body){pos=body.position;rot=body.rotation;}
        else{pos=wo.transform.position;rot=wo.transform.rotation;}
    }
    static ulong PoseHash(Vector3 pos,Quaternion rot){
        var a=rot.eulerAngles;
        return BuildingLedger.Pose(pos.x,pos.y,pos.z,a.x,a.y,a.z);
    }
    // The rolling scan samples every 50 ms and ignores small moves. A digest
    // needs the exact pose the guest was sent, so send whole frames now. Take no
    // more than the scene window holds. Any structures beyond that mismatch
    // and use the normal repair, rather than postponing every check.
    partial void PrepareProbe(float now){
        if(!recording || rootRepairs.Pending || siteRepairs.Pending || pendingFurniture.Count!=0 ||
           births.Count!=0 || siteQueue.Count!=0)return;
        while(journal.Count!=0)if(!SendSceneFrame())return;
        int room=0;
        SceneRoom(ref room);
        for(int i=0;i<tracked.Count && room>0;i++){
            var v=tracked[i];
            if(!sceneRoots.Contains(v.id) || !v.obj || destroying.Contains(v.obj) || !v.obj.gameObject.activeInHierarchy)continue;
            Vector3 pos;Quaternion rot;
            ScenePose(v.obj,out pos,out rot);
            if(PoseHash(pos,rot)==PoseHash(v.pos,v.rot))continue;
            MotionSample(v,now);
            if(journal.Count<64)continue;
            if(!SendSceneFrame())return;
            room--;
        }
        if(journal.Count!=0)SendSceneFrame();
    }
    partial void HoldingRoot(ref bool holding){
        foreach(var v in draggable.Values)
            if(sceneRoots.Contains(v.id) && v.obj && v.drag && (v.held() || (v.release!=0 && Time.unscaledTime<v.releaseUntil))){
                holding=true;return;
            }
    }
    SceneChange ObserveRoot(uint id,Component wo){
        var t=wo.transform;var hp=wo.GetComponent(healthType);
        Vector3 pos;Quaternion rot;
        ScenePose(wo,out pos,out rot);
        return new SceneChange{op=Change.Restore,id=id,asset=Model(wo),pos=pos,
            angles=rot.eulerAngles,scale=t.lossyScale,health=hp?Math.Max(0,(int)getHealth.Invoke(hp,null)):-1};
    }
    static ulong RootHash(SceneChange e){
        ulong hash=BuildingLedger.Pose(e.pos.x,e.pos.y,e.pos.z,e.angles.x,e.angles.y,e.angles.z);
        hash=BuildingLedger.Mix(hash,e.health);
        hash=BuildingLedger.Mix(hash,BuildingLedger.Quantize(e.scale.x*1000d));
        hash=BuildingLedger.Mix(hash,BuildingLedger.Quantize(e.scale.y*1000d));
        return BuildingLedger.Mix(hash,BuildingLedger.Quantize(e.scale.z*1000d));
    }
    static bool ValidRoot(SceneChange e){
        return e.id!=0 && e.asset!=0 && e.pos.sqrMagnitude<1e11f &&
            e.angles.sqrMagnitude<1e11f && e.scale.sqrMagnitude<=30000;
    }
    void QueueSlots(uint id,Component root,BuildingLedger ledger=null){
        var slots=FurnitureSlots(root);
        if(slots==null)return;
        for(int i=0;i<slots.Count && i<SlotLimit;i++){
            var child=SlotObject(slots,i);
            if(!child || child==root || destroying.Contains(child) || !BuildingRoot(child))continue;
            var e=ObserveRoot(SlotId(id,child,ledger==null),child);
            if(ledger!=null){
                ledger.Add(id,Model(root),256+i,BuildingLedger.Mix(
                    BuildingLedger.Mix(RootHash(e),e.asset),unchecked((int)e.id)));
            }else if(ValidRoot(e)){
                e.op=Change.Slot;e.parent=id;e.parentAsset=Model(root);e.slot=i;
                journal.Enqueue(e);
            }
        }
    }
    void AddSceneHashes(BuildingLedger ledger){
        foreach(uint id in sceneRoots){
            var wo=Lookup(id);
            if(!wo || destroying.Contains(wo) || !wo.gameObject.activeInHierarchy)continue;
            var e=ObserveRoot(id,wo);
            if(!ValidRoot(e))continue;
            ledger.Add(id,e.asset,-1,RootHash(e));
            QueueSlots(id,wo,ledger);
        }
    }
    void RepairScene(int bucket){
        if(BuildingSync && wire.Host)rootRepairs.Request(bucket);
    }
    void PumpSceneRepairs(){
        // A single hot bucket can contain thousands of roots or slots. Keep
        // one cursor and re-observe each object only when we can send it.
        int budget=64,stop=Math.Min(512,journal.Count+96);
        while(rootRepairs.Pending && budget-- > 0 && journal.Count<stop){
            uint id=rootRepairs.Take();
            int asset;
            if(sceneTombs.TryGetValue(id,out asset)){
                journal.Enqueue(new SceneChange{op=Change.Remove,id=id,asset=asset});
                continue;
            }
            var wo=Lookup(id);
            if(!wo || destroying.Contains(wo) || !wo.gameObject.activeInHierarchy)continue;
            var e=ObserveRoot(id,wo);
            if(!ValidRoot(e))continue;
            journal.Enqueue(e);QueueSlots(id,wo);
        }
    }
    void RestoreBuilding(SceneChange e){
        if(sceneTombs.ContainsKey(e.id))return;
        var wo=Lookup(e.id);
        if(e.op==Change.Slot){
            var parent=Lookup(e.parent);
            if(!parent || sceneTombs.ContainsKey(e.parent) || destroying.Contains(parent) || Model(parent)!=e.parentAsset ||
                !sceneRoots.Contains(e.parent))return;
            var child=SlotObject(FurnitureSlots(parent),e.slot);
            if(!child || child==parent || destroying.Contains(child) || Model(child)!=e.asset ||
                !BuildingRoot(child) || (wo && wo!=child))return;
            if(!wo){
                if(e.id<Dynamic || e.parent<Dynamic || ids.ContainsKey(child))return;
                ids[child]=e.id;replicas[e.id]=child;indexDirty=true;
                wo=child;
            }
        }else if(!wo){
            SpawnReplica(e);return;
        }else if(!sceneRoots.Contains(e.id) || !BuildingRoot(wo) || Model(wo)!=e.asset || destroying.Contains(wo))return;
        var drag=wo.GetComponent(dragType);
        if(drag && (bool)Prop(drag,"IsDragging"))return;
        settling.Remove(e.id);
        if(!wo.gameObject.activeInHierarchy)wo.gameObject.SetActive(true);
        var t=wo.transform;
        if(!t.parent && (t.lossyScale-e.scale).sqrMagnitude>1e-8f)t.localScale=e.scale;
        MoveReplica(wo,e.pos,Quaternion.Euler(e.angles));
        CacheBuildSite(wo,e.id);
        var hp=wo.GetComponent(healthType);
        if(hp && e.health>=0 && (int)getHealth.Invoke(hp,null)!=e.health)
            Call(hp,"SetHealth",e.health,Enum.ToObject(kindType,0));
    }
    void RememberBuild(Component wo){
        if(replaying || !Playing || !wo.gameObject.activeInHierarchy || wo.GetComponent(playerType) ||
           wo.GetComponent(itemType) || wo.GetComponent(collectType) || !Structure(wo))return;
        if(localBuilds.Count>=32)localBuilds.RemoveAt(0);
        localBuilds.Add(new LocalBuild{obj=wo,expires=Time.unscaledTime+1.5f});
    }
    Component FindLocalBuild(SceneChange e,Quaternion rot){
        Component candidate=null;
        for(int i=localBuilds.Count-1;i>=0;i--){
            var entry=localBuilds[i];var c=entry.obj;
            if(!c || Time.unscaledTime>entry.expires || ids.ContainsKey(c) || destroying.Contains(c)){
                localBuilds.RemoveAt(i);continue;
            }
            if(!c.gameObject.activeInHierarchy || Model(c)!=e.asset || c.transform.IsChildOf(player.transform))continue;
            if((c.transform.position-e.pos).sqrMagnitude>.000025f ||
               (c.transform.lossyScale-e.scale).sqrMagnitude>.000001f ||
               Quaternion.Angle(c.transform.rotation,rot)>.1f)continue;
            if(candidate && candidate!=c)return null;
            candidate=c;
        }
        return candidate;
    }
    static void Spawned(Component __result){
        if(self && self.recording && __result && self.wire!=null && !self.wire.Host){
            try{self.RememberBuild(__result);}catch(Exception e){self.Logger.LogWarning(e.Message);}
            return;
        }
        if(self && self.recording && self.wire!=null && self.wire.Host && __result && self.questType!=null && __result.GetComponent(self.questType)){
            try{self.NameQuest(__result);}catch(Exception e){self.Logger.LogWarning("Quest objects: "+e.GetBaseException().Message);}
        }
        if(self && self.recording && self.wire.Host && __result && self.waiting.Add(__result)){
            if(self.placementSpawns!=null)self.placementSpawns.Add(__result);
            else self.births.Enqueue(__result);
        }
    }
    // A quest prefab brings its own objects. Awake detaches them, and each PC
    // gives them its own native IDs. The order in the prefab is the same on
    // both, so the host names them in that order and the guest binds its copies.
    Type questType;
    // Quests that started in this session, and whether the guest has been told
    // the present state of their objects.
    readonly Dictionary<Component,bool> questSent=new Dictionary<Component,bool>();
    // Names the guest has not heard yet. Nothing about them is sent until then,
    // apart from a removal, which the guest remembers.
    readonly HashSet<uint> unheard=new HashSet<uint>();
    List<Component> QuestObjects(Component quest){
        var all=new List<Component>();
        foreach(object part in (IEnumerable)Field(quest.GetComponent(woType),"childWorldObjects"))all.Add((Component)part);
        return all;
    }
    void NameQuest(Component wo){
        questSent[wo.GetComponent(questType)]=false;
        foreach(var part in QuestObjects(wo)){
            if(!part || ids.ContainsKey(part) || waiting.Contains(part) || destroying.Contains(part))continue;
            uint id=++serial;
            ids[part]=id;replicas[id]=part;indexDirty=true;unheard.Add(id);
            if(part.GetComponent(dragType) || part.GetComponent(collectType) || part.GetComponent<Rigidbody>())Watch(part,id);
        }
    }
    // Zero stands for an object that is gone. Both lists are null for a quest
    // that came with the save, where the native IDs already match.
    void QuestIds(Component quest,out uint[] names,out int[] models){
        names=null;models=null;
        if(!questSent.ContainsKey(quest))return;
        var parts=QuestObjects(quest);
        names=new uint[parts.Count];models=new int[parts.Count];
        for(int i=0;i<parts.Count;i++){
            uint id=0;
            if(parts[i] && !destroying.Contains(parts[i]))ids.TryGetValue(parts[i],out id);
            names[i]=id;
            if(id!=0)models[i]=Model(parts[i]);
        }
    }
    // After the message that starts the quest. Anything that happened to its
    // objects before that reached a guest who did not have them yet.
    void QuestStarted(Component quest){
        bool sent;
        if(!questSent.TryGetValue(quest,out sent) || sent)return;
        questSent[quest]=true;
        foreach(var part in QuestObjects(quest)){
            uint id;
            if(!part || !ids.TryGetValue(part,out id))continue;
            unheard.Remove(id);
            if(destroying.Contains(part))continue;
            var hp=part.GetComponent(healthType);
            if(hp)journal.Enqueue(new SceneChange{op=Change.Health,id=id,asset=Model(part),health=Math.Max(0,(int)getHealth.Invoke(hp,null))});
            foreach(var row in tracked)if(ReferenceEquals(row.obj,part))MotionSample(row,Time.unscaledTime);
        }
    }
    void BindQuest(Component quest,uint[] names,int[] models){
        var parts=QuestObjects(quest);
        bool same=parts.Count==names.Length;
        for(int i=0;same && i<names.Length;i++)same=names[i]==0 || (parts[i] && Model(parts[i])==models[i]);
        if(!same){Logger.LogWarning("Quest objects differ. Rejoin if they do not respond.");return;}
        bool prior=replaying;replaying=true;
        try{
            for(int i=0;i<names.Length;i++){
                var part=parts[i];uint id=names[i];
                if(!part)continue;
                if(id==0 || sceneTombs.ContainsKey(id)){
                    AccessTools.Method(world.GetType(),"DestroyInstance",new[]{typeof(GameObject)}).Invoke(world,new object[]{part.gameObject});
                    continue;
                }
                if(ids.ContainsKey(part) || replicas.ContainsKey(id))continue;
                ids[part]=id;replicas[id]=part;indexDirty=true;
                CacheBuildSite(part,id);
                if(part.GetComponent(dragType))Watch(part,id);
            }
        }finally{replaying=prior;}
    }
    // Some recipe outputs are plain world objects. Track their real spawns
    // even when they lack health, a storage bin or a pickup component.
    static void CraftedProduct(Component __instance,object __0,bool __result){
        if(!__result || !self || !self.recording || self.wire==null || !self.wire.Host)return;
        var outputs=Field(__0,"outputGameObject") as GameObject[];
        if(outputs==null || outputs.Length==0)return;
        if(self.waiting.Count!=0)foreach(var prefab in outputs)self.MarkProduct(prefab);
        if(!__instance || (self.Playing && !self.BuildingSync))return;
        try{self.RecordPlainProducts(__instance,__0,outputs);}
        catch(Exception ex){self.Logger.LogWarning("Plain craft output: "+ex.GetBaseException().Message);}
    }
    void MarkProduct(GameObject prefab){
        var proto=prefab?prefab.GetComponent(woType):null;
        if(!proto)return;
        int asset=Model(proto);
        foreach(var obj in waiting)if(obj && Model(obj)==asset)products.Add(obj);
    }
    // Scripts that only dress a finished piece. Anything else on it, such as a
    // mission, respawner, trigger or nested storage, belongs to other code.
    static readonly HashSet<string> dressing=new HashSet<string>{"ObjectMaterial","FMODObjectSize","StudioEventEmitter",
        "AudioFeedback","FMODRandomDelayedOneshots","ShowHandGesture","Description","Useable","OpenShopUI",
        "UniversalAdditionalLightData","AnimatedMover","PhysicsMover","CanvasScaler","GraphicRaycaster","Image","TextMeshProUGUI","UIFetchLoca"};
    bool FinishedScenery(GameObject prefab){
        var root=prefab?prefab.GetComponent(woType):null;
        if(!root || prefab.GetComponent(healthType) || prefab.GetComponent(itemType) || prefab.GetComponent(collectType) ||
           !(bool)Field(root,"serializeWorldObject"))return false;
        bool visible=false;
        foreach(var part in prefab.GetComponentsInChildren<Component>(true)){
            if(!part)return false;
            if(part is MeshRenderer || part is SkinnedMeshRenderer)visible=true;
            else if(part is MonoBehaviour && part!=root && !dressing.Contains(part.GetType().Name))return false;
        }
        return visible;
    }
    // A blueprint that is hit until it breaks spawns its finished piece. Floors,
    // beams and machine parts often have no health and no root box collider, so
    // Birth cannot recognize them by itself. The guest never runs these spawns.
    static void FinishedPiece(Component __instance){
        var p=self;
        if(!p || !p.recording || p.wire==null || !p.wire.Host || p.waiting.Count==0)return;
        try{
            if(__instance.GetType().Name=="SpawnOnDestroy")p.MarkFinished(Field(__instance,"spawns") as Array);
            else{
                p.MarkFinished(Field(__instance,"onHealthAdded") as Array);
                p.MarkFinished(Field(__instance,"onHealthRemoved") as Array);
            }
        }catch(Exception e){p.Logger.LogWarning("Finished piece: "+e.GetBaseException().Message);}
    }
    void MarkFinished(Array spawns){
        if(spawns!=null)foreach(var spawn in spawns){
            var prefab=spawn==null?null:Field(spawn,"prefab") as GameObject;
            if(!FinishedScenery(prefab))continue;
            int asset=Model(prefab.GetComponent(woType));
            foreach(var obj in waiting)if(obj && Model(obj)==asset)finished.Add(obj);
        }
    }
    static void Gone(object __0){
        if(!self || !self.recording)return;
        var wo=__0 as Component;
        if(!wo || !self.woType.IsInstanceOfType(wo))return;
        try{
            self.destroying.Remove(wo);
            uint native=(uint)Call(wo,"GetWorldObjectID");
            Component original;
            bool saved=self.checkpointObjects.TryGetValue(native,out original) && ReferenceEquals(original,wo);
            if(!self.wire.Host)self.CacheBuildSite(wo,self.NetworkId(wo));
            if(saved){self.checkpointObjects.Remove(native);self.retiredNative.Add(native);}
            if(self.waiting.Remove(wo)){self.products.Remove(wo);self.finished.Remove(wo);return;}
            uint id;
            bool dynamicId=self.ids.TryGetValue(wo,out id);
            if(dynamicId){self.ids.Remove(wo);self.replicas.Remove(id);self.settling.Remove(id);}
            else id=self.retiredNative.Contains(native) && !saved?0:native;
            if(self.sceneRoots.Remove(id) && self.wire.Host)self.sceneTombs[id]=Model(wo);
            bool structure=wo.GetComponent(self.crafterType)||wo.GetComponent(self.inventoryType);
            if(structure)self.indexDirty=true;
            if(!self.wire.Host || id==0 || wo.GetComponent(self.playerType))return;
            if(saved || dynamicId || structure || self.watching.Contains(wo) || wo.GetComponent(self.healthType))
                self.journal.Enqueue(new SceneChange{op=Change.Remove,id=id,asset=Model(wo)});
        }catch(Exception ex){self.Logger.LogWarning(ex.GetBaseException().Message);}
    }
    void Birth(Component wo){
        bool product=products.Remove(wo),piece=finished.Remove(wo);
        if(!waiting.Remove(wo) || !wo || ids.ContainsKey(wo) || wo.GetComponent(playerType) || wo.transform.IsChildOf(player.transform))return;
        var collect=wo.GetComponent(collectType);
        var health=wo.GetComponent(healthType);
        bool structure=Structure(wo);
        if(!product && !piece && !structure && !collect && !health && !wo.GetComponent(dragType))return;
        if(!product && wo.GetComponent(itemType) && !collect && !structure)return;
        if(!wo.gameObject.activeInHierarchy || Model(wo)==0)return;
        uint id=++serial;
        ids[wo]=id;replicas[id]=wo;
        var t=wo.transform;
        unpublished.Add(id);
        journal.Enqueue(new SceneChange{op=Change.Spawn,id=id,asset=Model(wo),pos=t.position,
            angles=t.eulerAngles,scale=t.lossyScale,amount=collect?Math.Max(1,(int)Prop(collect,"Amount")):0,
            health=health?(int)getHealth.Invoke(health,null):-1});
        if(structure)indexDirty=true;
        if(BuildingRoot(wo)){
            RememberRoot(id);
            if(wo.GetComponent(furnitureType)){
                if(BuildingSync)QueueSlots(id,wo);
                else if(!Playing)pendingFurniture.Enqueue(id);
            }
        }
        if(product || structure || collect || wo.GetComponent(dragType) || wo.GetComponent<Rigidbody>())Watch(wo,id);
    }
    void SpawnReplica(SceneChange e){
        // Spawn aliases increase monotonically on the reliable ordered journal.
        // A delayed duplicate cannot resurrect a consumed drop after Gone.
        bool restore=e.op==Change.Restore;
        if((!restore && e.id<=latestSpawn) || Lookup(e.id) || sceneTombs.ContainsKey(e.id))return;
        var prefab=findPrefab.Invoke(assets,new object[]{e.asset}) as GameObject;
        if(!prefab || prefab.GetComponent(playerType) || !prefab.GetComponent(woType)){sceneMiss++;return;}
        if(restore && (!BuildingRoot(prefab.GetComponent(woType)) || Model(prefab.GetComponent(woType))!=e.asset))return;
        var rot=Quaternion.Euler(e.angles);
        Component wo=e.amount==0 && localBuilds.Count!=0?FindLocalBuild(e,rot):null;
        if(wo){
            MoveReplica(wo,e.pos,rot);
        }else if(e.amount>0 && prefab.GetComponent(itemType)){
            var item=(Component)Call(world,"CreateItemInstance",e.asset,e.pos,rot,e.scale,null,true,true,null);
            wo=item.GetComponent(woType);
        }else wo=(Component)createWorld.Invoke(world,new object[]{e.asset,e.pos,rot,e.scale,null,true,null});
        if(!wo){sceneMiss++;return;}
        ids[wo]=e.id;replicas[e.id]=wo;
        if(e.id>latestSpawn)latestSpawn=e.id;
        if(BuildingRoot(wo))RememberRoot(e.id);
        var collect=wo.GetComponent(collectType);
        if(collect && e.amount>0)Set(collect,"Amount",e.amount);
        var hp=wo.GetComponent(healthType);
        if(hp && e.health>=0)Call(hp,"SetHealth",e.health,Enum.ToObject(kindType,0));
        if(wo.GetComponent(inventoryType)||wo.GetComponent(crafterType))indexDirty=true;
        // Some furniture prefabs snap to the guest terrain during instantiation.
        // Apply the final world pose after native Awake has run.
        if(e.amount==0 && Structure(wo) && !wo.GetComponent(dragType)){
            MoveReplica(wo,e.pos,rot);
            if(settleQueue.Count<256){
                settling[e.id]=e;
                settleQueue.Enqueue(new Settle{id=e.id,at=Time.unscaledTime+.18f});
            }
        }
        CacheBuildSite(wo,e.id);
        if(wo.GetComponent(dragType))Watch(wo,e.id);
    }
    static void SetSpeed(Component wo,Vector3 speed){
        var body=wo.GetComponent<Rigidbody>();
        if(body && !body.isKinematic){body.velocity=speed;body.angularVelocity=new Vector3();}
    }
    static void MoveReplica(Component wo,Vector3 pos,Quaternion rot){
        var body=wo.GetComponent<Rigidbody>();
        if(body){body.position=pos;body.rotation=rot;}
        else wo.transform.SetPositionAndRotation(pos,rot);
    }
    partial void RemoveSceneMission(Component wo,ref bool handled);
    void ApplyScene(SceneChange e){
        if(e.op==Change.Spawn){SpawnReplica(e);return;}
        if(e.op==Change.Restore || e.op==Change.Slot){
            if(BuildingSync && !wire.Host)RestoreBuilding(e);
            return;
        }
        var wo=Lookup(e.id);
        // A valid removal wins even before Unity runs OnDestroy. A stale
        // asset mismatch must not retire a different object occupying this ID.
        if(e.op==Change.Remove && BuildingSync && !wire.Host &&
            (!wo || (Model(wo)==e.asset && (sceneRoots.Contains(e.id) || BuildingRoot(wo)))))
            sceneTombs[e.id]=e.asset;
        if(!wo || Model(wo)!=e.asset || wo.GetComponent(playerType)){
            if(e.op!=Change.Remove)sceneMiss++;
            return;
        }
        if(destroying.Contains(wo))return;
        switch(e.op){
            case Change.Remove:
                // A direct DestroyInstance bypasses the mission-board stop event.
                bool handled=false;
                RemoveSceneMission(wo,ref handled);
                if(handled)break;
                AccessTools.Method(world.GetType(),"DestroyInstance",new[]{typeof(GameObject)}).Invoke(world,new object[]{wo.gameObject});
                break;
            case Change.Health:
                var hp=wo.GetComponent(healthType);
                if(hp)Call(hp,"SetHealth",e.health,Enum.ToObject(kindType,e.kind));
                break;
            case Change.DragReply:
            case Change.Motion:
                settling.Remove(e.id); // Never reset a newer host pose to the spawn point.
                var d=wo.GetComponent(dragType);
                Tracked track;
                if(d && draggable.TryGetValue(d,out track)){
                    if(track.held())break;
                    // Hold prediction from local release through its ordered echo.
                    if(e.op==Change.DragReply){
                        if(track.release!=e.release)break;
                        track.release=0;
                        if(e.flies && track.flight!=null){
                            track.flight.last=e;track.flight.heard=Time.unscaledTime;break;
                        }
                        // Refused, or put down at rest. Drop the predicted speed.
                        if(!e.flies && Loose(e.id,wo))SetSpeed(wo,new Vector3());
                    }else if(track.priority || (track.release!=0 && Time.unscaledTime<track.releaseUntil))break;
                    else track.release=0;
                    if(e.op==Change.Motion && track.flight!=null && track.flight.last.id!=0 && track.flight.Follows(e.pos)){
                        track.flight.last=e;track.flight.heard=Time.unscaledTime;break;
                    }
                    EndFlight(track);
                }else if(d && (bool)Prop(d,"IsDragging"))break;
                if(e.op==Change.Motion)ShowMotion(wo,e);
                else PlaceReplica(e.id,wo,e.pos,Quaternion.Euler(e.angles));
                break;
        }
    }
    void ScenePacket(BinaryReader r){
        int n=Rules.Count(r,192);
        replaying=true;
        try{
            for(int i=0;i<n;i++){
                var e=SceneChange.Read(r);
                try{ApplyScene(e);}catch(Exception ex){if(++sceneMiss<6)Logger.LogWarning(ex.GetBaseException().Message);}
            }
        }finally{replaying=false;}
    }
    static void DragChanged(Component __instance,bool __0){
        // Only the transition into a hold queues work. Leave the release in
        // the list until its final pose has been sampled on the network tick.
        var p=self;
        if(!p || !p.recording || !p.Playing)return;
        Tracked v;
        if(!p.draggable.TryGetValue(__instance,out v))return;
        // Also when the host grabs and throws within one frame.
        p.ShareHold(v,Time.unscaledTime);
        if(__0){p.glides.Remove(v.id);p.EndFlight(v);v.release=0;p.Prioritize(v);}
    }
    void Prioritize(Tracked v){
        if(v.priority || activeDrags.Count>=8)return;
        v.priority=true;
        activeDrags.Add(v);
    }
    void MotionSample(Tracked v,float now){
        // A release may have written the body earlier in this same Update.
        v.refresh=now+2f+.01f*(v.id%150);
        ScenePose(v.obj,out v.pos,out v.rot);
        if(!unheard.Contains(v.id))journal.Enqueue(new SceneChange{op=Change.Motion,id=v.id,asset=v.asset,pos=v.pos,angles=v.rot.eulerAngles});
    }
    // The first holder wins. If the host grabs an item the guest already holds,
    // put it back where the guest has it, after the game's own drag moved it.
    // The game's drag flag stays untouched. Whoever still holds the item when
    // the first holder lets go gets it.
    const float GuestHold=1; // Seconds without an accepted guest pose.
    // The game's throw can take effect in a later physics step. Keep the
    // correction this long after the host lets go.
    const float HostTail=.25f;
    readonly List<Tracked> shared=new List<Tracked>();
    void ShareHold(Tracked v,float now){
        if(!wire.Host || now>=v.guestUntil)return;
        v.sharedUntil=now+HostTail;
        if(!shared.Contains(v))shared.Add(v);
    }
    // Runs in Update, LateUpdate and FixedUpdate, because the order against the
    // game's own drag is not known. The pose sent is always the guest's. A game
    // write after one of these lasts until the next one, at most one frame.
    void KeepGuestHolds(){
        if(shared.Count==0)return;
        float now=Time.unscaledTime;
        for(int i=shared.Count-1;i>=0;i--){
            var v=shared[i];
            bool live=v.obj && v.drag && !destroying.Contains(v.obj) && now<v.guestUntil;
            if(live && v.held())v.sharedUntil=now+HostTail;
            if(!live || now>=v.sharedUntil){shared.RemoveAt(i);continue;}
            // Write both poses, or the next physics step could restore the host's.
            v.obj.transform.SetPositionAndRotation(v.guestPos,v.guestRot);
            MoveReplica(v.obj,v.guestPos,v.guestRot);
            SetSpeed(v.obj,new Vector3());
        }
    }
    void FixedUpdate(){KeepGuestHolds();}
    uint releaseSerial,lastRelease;
    // Fastest throw a guest may ask for, in metres per second. About a hard
    // overarm throw of a small object, 23 m far. The body still moves only 30 cm
    // per 20 ms physics step, so it does not skip through ordinary walls.
    const float ThrowLimit=15;
    // Pose and speed of checked structures stay outside every throw.
    bool Loose(uint id,Component wo){return !sceneRoots.Contains(id) && !BuildingRoot(wo);}
    void SendDrag(Tracked v,bool released=false){
        if(!CanRequest)return;
        var tr=v.obj.transform;
        // Old hosts consume the original fixed prefix. Only an extended
        // release requests a reply, so old guests never see the new record.
        if(released){
            if(++releaseSerial==0)releaseSerial++;
            v.release=releaseSerial;v.releaseUntil=Time.unscaledTime+1f;
        }
        // The hold ended up to 50 ms ago. Read the speed the item has now, so it
        // belongs to the pose beside it, gravity and collisions included.
        var body=released && Loose(v.id,v.obj)?v.obj.GetComponent<Rigidbody>():null;
        var speed=body && !body.isKinematic?body.velocity:new Vector3(float.NaN,0,0);
        bool flying=speed.sqrMagnitude<1e11f;
        Vector3 pos=tr.position,angles=tr.eulerAngles;
        if(flying){
            // An interpolated Transform trails the body. Take the pose the speed
            // belongs to, after passing on a last move by the game's drag.
            Physics.SyncTransforms();
            pos=body.position;angles=body.rotation.eulerAngles;
        }
        EndFlight(v);
        bool smoothing=false;
        SmoothItems(ref smoothing);
        if(flying && smoothing){
            v.flight=new Flight{parent=tr.parent,until=Time.unscaledTime+Flight.Longest};
            v.flight.Mark(pos);flights.Add(v);
        }
        Request(Op.Drag,w=>{
            w.Write(v.id);w.Write(v.asset);WritePosition(w,pos);WritePosition(w,angles);
            if(released)w.Write(v.release);
            if(flying)WritePosition(w,speed);
        });
    }
    void SampleDrags(float now){
        for(int i=activeDrags.Count-1;i>=0;i--){
            var v=activeDrags[i];
            if(v.obj && v.drag && !destroying.Contains(v.obj)){
                bool held=v.held();
                // Send once more on release, even for sub-threshold motion.
                if(wire.Host)MotionSample(v,now);
                else{
                    SendDrag(v,!held);
                    if(!recording)return; // Request may disconnect on send failure.
                }
                if(held)continue;
            }
            v.priority=false;
            activeDrags.RemoveAt(i);
            if(wire.Host && v.obj)Follow(v,now,true); // It may have been thrown.
        }
    }
    // False when a failed send has ended the session.
    bool ScanObject(Tracked v,float now,int motionLimit,ref int refreshBudget){
        if(v.priority || destroying.Contains(v.obj))return true;
        // Fallback when watching began during an existing hold.
        if(v.drag && v.held()){
            Prioritize(v);
            if(v.priority){
                if(wire.Host)MotionSample(v,now);else SendDrag(v);
                if(!recording)return false;
            }
            return true;
        }
        if(!wire.Host || journal.Count>=motionLimit)return true;
        var tr=v.obj.transform;
        if((v.pos-tr.position).sqrMagnitude<.0004f && Quaternion.Angle(v.rot,tr.rotation)<1){
            if(v.refresh==0)v.refresh=now+1.5f+.01f*(v.id%160);
            if(now<v.refresh || refreshBudget<=0)return true;
            refreshBudget--;
        }else Follow(v,now);
        MotionSample(v,now);
        return true;
    }
    void SceneTick(float now){
        if(!recording)return;
        if(!wire.Host){FlightTick(now);GlideTick(now);SettleBuilds(now);BuildSiteTick(now);}
        else{
            foreach(var v in activeDrags)if(v.obj && v.drag && v.held())ShareHold(v,now);
            KeepGuestHolds();
        }
        for(int i=0;i<96 && births.Count>0 && (!Playing || journal.Count<1024);i++)Birth(births.Dequeue());
        CheckSceneLimit();
        if(!Playing)return;
        // A host may finish furniture while the guest loads the checkpoint,
        // before either end knows whether slot records are supported.
        for(int i=0;i<16 && pendingFurniture.Count>0 && journal.Count<1024;i++){
            uint id=pendingFurniture.Dequeue();var wo=Lookup(id);
            if(BuildingSync && wo && !destroying.Contains(wo))QueueSlots(id,wo);
        }
        if(now>=scanTime){
            scanTime=now+.05f;
            SampleDrags(now);
            if(!recording)return;
            // Keep ordinary motion out of the backlog and reserve space for
            // repair work. Skipped poses are sampled fresh on the next sweep.
            int refreshBudget=12,motionLimit=rootRepairs.Pending?96:192;
            int left=192;
            for(int i=recent.Count-1;i>=0;i--){
                var v=recent[i];
                if(v.moved==now)continue; // Sampled above as a drag.
                if(!v.obj || v.priority || now-v.moved>=.5f){v.recent=false;recent.RemoveAt(i);continue;}
                left--;
                if(!ScanObject(v,now,motionLimit,ref refreshBudget))return;
            }
            for(int n=tracked.Count;n>0 && left>0 && tracked.Count>0;n--){
                // Stop here when the queue is full and go on from this object next
                // time. Walking past it could skip the same objects on every pass.
                if(wire.Host && journal.Count>=motionLimit)break;
                if(cursor>=tracked.Count)cursor=0;
                var v=tracked[cursor];
                if(!v.obj){
                    if(!ReferenceEquals(v.drag,null))draggable.Remove(v.drag);
                    watching.Remove(v.obj);tracked[cursor]=tracked[tracked.Count-1];tracked.RemoveAt(tracked.Count-1);left--;continue;
                }
                cursor++;
                if(v.recent)continue;
                left--;
                if(!ScanObject(v,now,motionLimit,ref refreshBudget))return;
            }
        }
        if(rootRepairs.Pending)PumpSceneRepairs();
        SendSceneFrame();
        if(wire.Host)SendBuildSites();
    }
    bool SendSceneFrame(){
        if(journal.Count==0)return false;
        // Split even a same-tick spawn/remove pair around its final output.
        // The guest needs the live station to validate a plain craft recipe.
        int count=0;
        foreach(var change in journal){
            if(change.op==Change.Remove && pendingByAnchor.ContainsKey(change.id))break;
            if(++count==64)break;
        }
        if(count==0 || !TrySceneFrame(w=>{
            w.Write(count);int left=count;
            foreach(var change in journal){change.Write(w);if(--left==0)break;}
        }))return false;
        for(int i=0;i<count;i++){
            var change=journal.Dequeue();
            if(change.op==Change.Spawn){
                unpublished.Remove(change.id);
                ReleaseSites(change.id);
            }
        }
        return true;
    }
    readonly Collider[] overlaps=new Collider[64];
    readonly RaycastHit[] sweepHits=new RaycastHit[64];
    static Vector3 Absolute(Vector3 v){return new Vector3(Math.Abs(v.x),Math.Abs(v.y),Math.Abs(v.z));}
    static bool SolidBox(Collider c,out Vector3 center,out Vector3 half){
        var box=c as BoxCollider;
        var mesh=c as MeshCollider;
        var ball=c as SphereCollider;
        var capsule=c as CapsuleCollider;
        Vector3 scale=Absolute(c.transform.lossyScale);
        center=half=new Vector3();
        if(ball){
            center=ball.center;
            half=Vector3.one*(ball.radius*Math.Max(scale.x,Math.Max(scale.y,scale.z)));
        }else if(capsule){
            center=capsule.center;
            int axis=capsule.direction;
            float r=capsule.radius*(axis==0?Math.Max(scale.y,scale.z):
                axis==1?Math.Max(scale.x,scale.z):Math.Max(scale.x,scale.y));
            float h=capsule.height*.5f;
            half=new Vector3(axis==0?Math.Max(r,h*scale.x):r,axis==1?Math.Max(r,h*scale.y):r,
                axis==2?Math.Max(r,h*scale.z):r);
        }else{
            Vector3 size;
            if(box){center=box.center;size=box.size;}
            else if(mesh && mesh.sharedMesh!=null){
                var bounds=mesh.sharedMesh.bounds;
                center=bounds.center;size=bounds.size;
            }else return false;
            half=new Vector3(size.x*scale.x,size.y*scale.y,size.z*scale.z)*.5f;
        }
        return half.x>0 && half.y>0 && half.z>0;
    }
    static bool ExternalSolid(Collider hit,Transform root){
        return hit && hit.enabled && !hit.isTrigger && hit.transform!=root && !hit.transform.IsChildOf(root);
    }
    bool EmptyBox(Transform root,Vector3 at,Vector3 half,Quaternion rotation,Vector3 travel){
        int count=Physics.OverlapBoxNonAlloc(at,half,overlaps,rotation,~0,QueryTriggerInteraction.Ignore);
        if(count>=overlaps.Length)return false;
        for(int i=0;i<count;i++)if(ExternalSolid(overlaps[i],root))return false;
        if(travel.sqrMagnitude<=0)return true;
        float length=(float)Math.Sqrt(travel.sqrMagnitude);
        count=Physics.BoxCastNonAlloc(at,half,travel*(1/length),sweepHits,rotation,length,~0,QueryTriggerInteraction.Ignore);
        if(count>=sweepHits.Length)return false;
        for(int i=0;i<count;i++)if(ExternalSolid(sweepHits[i].collider,root))return false;
        return true;
    }
    // Unity does not populate Collider.bounds on inactive prefab assets.
    // Transform each primitive or mesh bound separately, retaining gaps between
    // children. A positive scale replaces the prefab's uniform root scale.
    bool ClearFootprint(GameObject obj,Vector3 pos,Quaternion rot,float scale,bool drag){
        var root=obj.transform;
        float factor=1;
        if(scale>0){
            var s=root.lossyScale;
            if(!(s.x>0) || Math.Abs(s.x-s.y)>.0001f || Math.Abs(s.x-s.z)>.0001f)return false;
            factor=scale/s.x;
        }
        if(scale==0)Physics.SyncTransforms();
        var solids=obj.GetComponentsInChildren<Collider>(true);
        if(solids.Length>64)return false;
        var inverse=Quaternion.Inverse(root.rotation);
        float turn=drag?Quaternion.Angle(root.rotation,rot):0;
        int steps=Math.Max(1,(int)Math.Ceiling(turn/6));
        bool found=false;
        int budget=128;
        foreach(var c in solids){
            if(!c || !c.enabled || c.isTrigger || (scale==0 && !c.gameObject.activeInHierarchy))continue;
            budget-=drag?steps+1:1;
            if(budget<0)return false;
            Vector3 center,half;
            if(!SolidBox(c,out center,out half))return false;
            found=true;
            var offset=(inverse*(c.transform.TransformPoint(center)-root.position))*factor;
            var local=inverse*c.transform.rotation;
            half=half*factor;
            if(!(half.sqrMagnitude+offset.sqrMagnitude<1e8f))return false;
            // Allow resting contact, preserving at least 95% of thin solids.
            half=new Vector3(Math.Max(half.x-.005f,half.x*.95f),Math.Max(half.y-.005f,half.y*.95f),
                Math.Max(half.z-.005f,half.z*.95f));
            if(!EmptyBox(root,pos+rot*offset,half,rot*local,new Vector3()))return false;
            if(!drag)continue;
            var step=(pos-root.position)*(1f/steps);
            var start=root.rotation;
            for(int i=0;i<steps;i++){
                var end=Quaternion.Slerp(root.rotation,rot,(i+1f)/steps);
                var axes=start*local;
                var extent=half;
                if(turn>0){
                    // Project both endpoint boxes into the initial axes. Pad
                    // the chord by the maximum arc deviation of any corner.
                    var delta=Quaternion.Inverse(axes)*(end*local);
                    var other=Absolute(delta*new Vector3(half.x,0,0))+
                        Absolute(delta*new Vector3(0,half.y,0))+Absolute(delta*new Vector3(0,0,half.z));
                    float pad=(float)((Math.Sqrt(offset.sqrMagnitude)+Math.Sqrt(half.sqrMagnitude))*
                        (1-Math.Cos(turn*Math.PI/(360*steps))));
                    extent=new Vector3(Math.Max(half.x,other.x),Math.Max(half.y,other.y),Math.Max(half.z,other.z))+Vector3.one*pad;
                }
                var from=start*offset;
                if(!EmptyBox(root,root.position+step*i+from,extent,axes,step+end*offset-from))return false;
                start=end;
            }
        }
        return found;
    }
    // Guest sampling is 20 Hz. Permit a short burst when reliable packets
    // arrive together, then correct unsampled requests like any refused drop.
    float dragCredits=4,lastDragCheck;
    bool AllowDragCheck(){
        float now=Time.unscaledTime;
        dragCredits=Math.Min(4,dragCredits+Math.Max(0,now-lastDragCheck)*25);
        lastDragCheck=now;
        if(dragCredits<1)return false;
        dragCredits--;
        return true;
    }
    partial void DragReleased(uint id,Vector3 pos); // Lab only.
    void HostDrag(BinaryReader r){
        var wo=Lookup(r.ReadUInt32());int asset=r.ReadInt32();var pos=ReadPosition(r);var angles=ReadPosition(r);
        long remaining=r.BaseStream.Length-r.BaseStream.Position;
        // A hold, a release, or the release of a loose item with its speed.
        if(remaining!=0 && remaining!=4 && remaining!=16)return;
        uint release=remaining!=0?r.ReadUInt32():0;
        var speed=remaining==16?ReadPosition(r):new Vector3(); // Refuses NaN and infinity.
        if(release!=0){
            // A repeated or older release must not move or throw the item again.
            if(lastRelease!=0 && unchecked((int)(release-lastRelease))<=0)return;
            lastRelease=release;
        }
        if(!Live || !wo || destroying.Contains(wo) || Model(wo)!=asset || wo.GetComponent(playerType))return;
        var d=wo.GetComponent(dragType);
        if(!d)return;
        if(sceneRoots.Contains(NetworkId(wo)))GuestDragged(NetworkId(wo),release!=0);
        float now=Time.unscaledTime;
        Tracked moved;
        draggable.TryGetValue(d,out moved);
        bool lifted=false;Vector3 fallen=new Vector3(),fall=new Vector3();Quaternion tilt=new Quaternion();
        bool hostHolds=moved!=null?moved.held():(bool)Prop(d,"IsDragging"),guestFirst=moved!=null && now<moved.guestUntil;
        if(moved!=null){
            if(hostHolds)ShareHold(moved,now);
            KeepGuestHolds();
            // The host's copy keeps falling between two poses. Once it touched
            // uneven ground, no path from there was free any more and the item
            // stuck. Go on from the last accepted pose, which was free.
            if(guestFirst && !hostHolds && Loose(NetworkId(wo),wo)){
                ScenePose(wo,out fallen,out tilt);lifted=true;
                var falling=wo.GetComponent<Rigidbody>();
                if(falling)fall=falling.velocity;
                wo.transform.SetPositionAndRotation(moved.guestPos,moved.guestRot);
                MoveReplica(wo,moved.guestPos,moved.guestRot);
                SetSpeed(wo,new Vector3());
            }
            if(release!=0)moved.guestUntil=0; // Even a refused release ends the hold.
        }
        var t=wo.transform;
        if(Vector3.Distance(t.position,remote)>10 || Vector3.Distance(pos,remote)>10 ||
           Vector3.Distance(pos,t.position)>4 || (hostHolds && !guestFirst) ||
           !AllowDragCheck() || !ClearFootprint(wo.gameObject,pos,Quaternion.Euler(angles),0,true)){
#if CT_HARNESS
            Logger.LogInfo("Drag refused · release "+release+" object "+t.position+" to "+pos+" friend "+remote+" credits "+dragCredits+
                " held "+hostHolds+" clear "+ClearFootprint(wo.gameObject,pos,Quaternion.Euler(angles),0,true)+" end "+ClearFootprint(wo.gameObject,pos,Quaternion.Euler(angles),0,false));
#endif
            if(lifted){
                // Something may stand there by now.
                wo.transform.SetPositionAndRotation(fallen,tilt);
                MoveReplica(wo,fallen,tilt);SetSpeed(wo,fall);
            }
            // Reassert a rejected drop immediately. Drag-in-progress guests
            // ignore the correction until they release their own local hold.
            Vector3 current;Quaternion turn;
            ScenePose(wo,out current,out turn);
            journal.Enqueue(new SceneChange{op=release==0?Change.Motion:Change.DragReply,release=release,id=NetworkId(wo),asset=asset,pos=current,angles=turn.eulerAngles});
            return;
        }
        MoveReplica(wo,pos,Quaternion.Euler(angles));
        bool flies=false;
        if(Loose(NetworkId(wo),wo)){
            var body=wo.GetComponent<Rigidbody>();
            flies=remaining==16 && release!=0 && !hostHolds && body && !body.isKinematic;
            float fast=speed.sqrMagnitude;
            // A held item must not build up fall speed between two poses either.
            if(!flies)speed=new Vector3();
            else if(fast>ThrowLimit*ThrowLimit)speed=speed*(ThrowLimit/(float)Math.Sqrt(fast));
            SetSpeed(wo,speed);
        }
        if(release!=0)DragReleased(NetworkId(wo),pos);
        if(release!=0)journal.Enqueue(new SceneChange{op=Change.DragReply,release=release,flies=flies,id=NetworkId(wo),asset=asset,pos=pos,angles=angles});
        if(moved==null)return;
        if(release==0){moved.guestUntil=now+GuestHold;moved.guestPos=pos;moved.guestRot=Quaternion.Euler(angles);}
        Prioritize(moved);
    }
}
