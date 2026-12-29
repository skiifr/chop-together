using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace UnityEngine {
    public partial class Object{public static void Destroy(GameObject go){go.deleted=true;}}
    public partial class GameObject{
        public Component[] GetComponents(Type type){return parts.Where(type.IsInstanceOfType).ToArray();}
    }
    public partial class Component{
        public Component GetComponentInParent(Type type){return GetComponent(type);}
        public Component[] GetComponents(Type type){return gameObject.GetComponents(type);}
    }
    public struct Vector2{public float x,y;}
    public partial struct Vector3{
        public static Vector3 up=new Vector3(0,1,0),one=new Vector3(1,1,1),forward=new Vector3(0,0,1);
        public Vector3 normalized{get{return this;}}
        public static Vector3 operator+(Vector3 a,Vector3 b){return new Vector3(a.x+b.x,a.y+b.y,a.z+b.z);}
        public static Vector3 operator*(Vector3 a,float k){return new Vector3(a.x*k,a.y*k,a.z*k);}
    }
    public partial struct Quaternion{
        public static Quaternion Inverse(Quaternion q){return Euler(q.eulerAngles*-1);}
        public static Quaternion Slerp(Quaternion a,Quaternion b,float t){return Euler(a.eulerAngles+(b.eulerAngles-a.eulerAngles)*t);}
        public static Quaternion operator*(Quaternion a,Quaternion b){return Euler(a.eulerAngles+b.eulerAngles);}
        public static Quaternion identity;
        public static Quaternion LookRotation(Vector3 v){return identity;}
        public static Quaternion Euler(float x,float y,float z){return identity;}
        public static Vector3 operator*(Quaternion q,Vector3 v){return v;}
    }
    public partial class Transform{public Vector3 forward=Vector3.forward,localScale=Vector3.one;
        public Vector3 TransformPoint(Vector3 v){return position+rotation*new Vector3(v.x*lossyScale.x,v.y*lossyScale.y,v.z*lossyScale.z);}
    }
    public struct RaycastHit{public Vector3 point,normal;public Collider collider;}
    public enum QueryTriggerInteraction{Ignore}
    public static class Physics{
        public const int DefaultRaycastLayers=1;
        public static Collider overlap,sweep;
        public static int overlaps,casts;
        public static void SyncTransforms(){}
        public static int OverlapBoxNonAlloc(Vector3 center,Vector3 half,Collider[] hits,Quaternion q,int layer,QueryTriggerInteraction t){
            overlaps++;
            if(!overlap)return 0;
            hits[0]=overlap;return 1;
        }
        public static int BoxCastNonAlloc(Vector3 center,Vector3 half,Vector3 dir,RaycastHit[] hits,Quaternion q,float distance,int layer,QueryTriggerInteraction t){
            casts++;
            if(!sweep)return 0;
            hits[0]=new RaycastHit{collider=sweep};return 1;
        }
        public static bool desk,boxedIn,noFloor,occupied;
        public static bool CheckSphere(Vector3 p,float r,int l,QueryTriggerInteraction t){return occupied;}
        public static bool Raycast(Vector3 p,Vector3 d,float n,int l,QueryTriggerInteraction t){
            if(d.y<-.9f)return !noFloor;
            return boxedIn || (desk && d.z>.1f);
        }
        public static bool Raycast(Vector3 p,Vector3 d,out RaycastHit hit,float n,int l,QueryTriggerInteraction t){
            hit=new RaycastHit{point=Vector3.forward,normal=Vector3.up};return true;
        }
    }
    static class Time{public static float unscaledTime=1;}
    static class Mathf{public static float Abs(float x){return Math.Abs(x);}}
}
public partial class Plugin{
    partial class Log {public void LogWarning(Exception ex){throw ex;}}
    static bool Guest{get{return !self.wire.Host;}}
    static GameObject target;
    int sent,applied,bagEpoch=0;
    object offer;
    bool movingItems;
    string note;
    float nextState,heading=0;
    object link=new object();
    HashSet<Component> manualDrops=new HashSet<Component>();
    System.Reflection.MethodInfo change=typeof(Health).GetMethod("ChangeHealth");
    void Fail(Exception e){throw e;}
    void LocalHit(Component c,int delta,int kind){}
    class Bin{public Bag Inventory=new Bag();}
    class Bag{
        public int count=3,second=5,debits;
        public bool throwDebit;
        public int repairs;
        public int TotalAmount{get{return unchecked(count+second);}}
        public bool shortDebit,throwOnSecond;
        public Action<int> after;
        public void ChangeAmount(int id,int delta,bool sold){
            if(delta<0){
                debits++;
                if(shortDebit || (throwOnSecond && debits==2))delta=-1;
            }
            if(id==2)second+=delta;else count+=delta;
            if(after!=null)after(delta);
            if(delta<0 && throwDebit)throw new InvalidOperationException("debit listener");
            if(delta<0 && throwOnSecond && debits==2)throw new InvalidOperationException("partial debit");
        }
    }
    Dictionary<int,Bin> bins=new Dictionary<int,Bin>{{-2,new Bin()}};
    static void RepairTotal(object bag){((Bag)bag).repairs++;}
    object PartnerBag{get{return bins[-2].Inventory;}}
    int Amount(object bag,int item){return item==2?((Bag)bag).second:((Bag)bag).count;}
    partial class Health{
        public void ChangeHealth(int n,Kind k){CurrentHealth+=n;HealthResult(this,CurrentHealth,k);}
    }
    partial class WorldObject{public bool serializeWorldObject=true;}
    class Tool:Component{public int delta=-2,boostingStat=0;public Kind changeType=Kind.Other;}
    class Place:Component{public GameObject[] prefabs;public Vector2 scale=new Vector2{x=1,y=1};public bool alignRotationToSurfaceNormal=false;}
    class Cost:Component{public int deltaAmount=-2;public Item itemPrefab;}
    class Credit:Component{public int deltaAmount=1;public Item itemPrefab;}
    class Hand:Component{public Item item;}
    class Vital:Component{
        public int used;
        public void Use(GameObject player,GameObject target,ref RaycastHit hit){if(HeldEffect(this))used++;}
    }
    class Boost:Vital{}
    readonly Queue<byte[]> uses=new Queue<byte[]>();
    bool sharedBag;
    bool SharesHostBag(Component store){return sharedBag;}
    object depositInventory;
    bool depositConsumed;
    static void HeldItemTests(){
        float clock=Time.unscaledTime;
        var h=new Plugin(true);var g=new Plugin(false);
        foreach(var p in new[]{h,g}){
            p.toolType=typeof(Tool);p.costType=typeof(Cost);p.placeType=typeof(Place);p.creditType=typeof(Credit);
            p.vitalType=typeof(Vital);p.boostType=typeof(Boost);p.heldType=typeof(Hand);
        }
        g.vitalType=h.vitalType=typeof(Vital);
        var item=new GameObject().Add<Item>();
        var eat=new GameObject();eat.Add<Cost>().itemPrefab=item;((Cost)eat.parts[0]).deltaAmount=-1;var food=eat.Add<Vital>();
        var put=new GameObject();put.Add<Cost>().itemPrefab=item;((Cost)put.parts[0]).deltaAmount=-1;put.Add<Credit>().itemPrefab=item;
        var place=new GameObject();place.Add<Cost>().itemPrefab=item;place.Add<Place>();
        item.actions=new[]{eat,put,place};
        g.player.gameObject.Add<Hand>().item=item;
        ((Scene)h.world).food=item;
        var pot=Make(2,30);var copy=Make(2,30);
        h.registry[30u]=pot.GetComponent(h.woType);g.registry[30u]=copy.GetComponent(g.woType);
        var stock=h.bins[-2].Inventory;var own=g.bins[-2].Inventory;
        var inside=((Storage)pot.GetComponent(typeof(Storage))).inventory;inside.count=0;
        // The order in which the game runs one action of a held item.
        Action<GameObject,GameObject> use=(action,target)=>{
            self=g;Time.unscaledTime+=1;var hit=new RaycastHit();
            foreach(var part in action.parts){
                if(part is Cost){if(PlacementDebit(part,target))own.count--;}
                else if(part is Credit){if(HeldEffect(part))((Storage)target.GetComponent(typeof(Storage))).inventory.count++;}
                else if(part is Vital)((Vital)part).Use(g.player.gameObject,target,ref hit);
            }
        };
        Func<bool> answer=()=>{
            self=h;bool ok;
            using(var r=new BinaryReader(new MemoryStream(g.uses.Dequeue()))){ok=h.HostUse(r);if(ok && r.BaseStream.Position!=r.BaseStream.Length)throw new Exception("Trailing bytes");}
            self=g;g.UseReply(ok);return ok;
        };
        use(eat,null);
        Assert(own.count==3 && food.used==0 && g.uses.Count==1,"eating asks the host first, without food taken or health gained");
        Assert(answer() && stock.count==2 && food.used==1,"the host takes one from the guest's bag, then the guest gets its effect once");
        g.UseReply(true);
        Assert(food.used==1,"an unexpected answer has no effect");
        stock.count=0;use(eat,null);
        Assert(!answer() && stock.count==0 && food.used==1,"food the guest no longer has cannot heal");
        stock.count=3;use(put,copy);
        Assert(own.count==3 && ((Storage)copy.GetComponent(typeof(Storage))).inventory.count==3 && g.uses.Count==1,"putting an item in changes neither inventory on the guest");
        Assert(answer() && stock.count==2 && inside.count==1 && !h.movingItems && h.depositInventory==null,"the host moves exactly one item from the guest's bag into the target");
        use(put,null);
        Assert(g.uses.Count==0,"nothing is asked without a target that holds items");
        self=g;Time.unscaledTime+=1;PlacementDebit(place.parts[0],copy);
        Assert(g.uses.Count==0 && g.heldUses.Count==0,"placing keeps its own request");
        Func<int,uint,int,bool> ask=(index,id,asset)=>{self=h;Time.unscaledTime+=1;return h.HostUse(StreamOf(w=>{w.Write(h.bagEpoch);w.Write(1);w.Write(index);w.Write(id);w.Write(asset);}));};
        Assert(!ask(1,0,0) && !ask(0,30,2) && !ask(1,30,4) && !ask(1,31,2) && !ask(2,30,2) && !ask(9,30,2) && stock.count==2 && inside.count==1,
            "wrong target, wrong item kind, placing and unknown actions are refused");
        var side=pot.GetComponent(typeof(BoxCollider)) as BoxCollider;var near=side.bounds;
        side.bounds=new Bounds{center=new Vector3(50,0,0),size=new Vector3(1,1,1)};
        pot.transform.position=new Vector3(50,0,0);bool far=ask(1,30,2);pot.transform.position=new Vector3();side.bounds=near;
        h.destroying.Add(h.registry[30u] as Component);bool leaving=ask(1,30,2);h.destroying.Clear();
        Assert(!far && !leaving && stock.count==2,"a target out of reach or about to disappear takes nothing");
        Assert(ask(1,30,2) && !h.HostUse(StreamOf(w=>{w.Write(h.bagEpoch);w.Write(1);w.Write(1);w.Write(30u);w.Write(2);})) && stock.count==1,"two uses in the same moment count once");
        ((Cost)put.parts[0]).deltaAmount=1;bool minted=ask(1,30,2);((Cost)put.parts[0]).deltaAmount=-1;
        ((Credit)put.parts[1]).deltaAmount=-1;bool pulled=ask(1,30,2);((Credit)put.parts[1]).deltaAmount=1;
        Assert(!minted && !pulled && stock.count==1 && inside.count==2,"an action can neither give the guest items nor take from the target");
        h.Logger.quiet=m=>m.StartsWith("Item use ");
        inside.after=n=>{if(n>0)throw new InvalidOperationException("listener");};
        Assert(!ask(1,30,2) && stock.count==1 && inside.count==2 && !h.movingItems,"a failed transfer returns the item");
        inside.after=n=>{if(n>0){h.depositConsumed=true;inside.count-=3;throw new InvalidOperationException("after planting");}};
        Assert(ask(1,30,2) && stock.count==0 && inside.count==0 && !h.depositConsumed,"an item the recipe has used is not returned");
        // Each of these fails before or inside the transfer.
        inside.after=null;stock.count=3;inside.count=1;
        h.sharedBag=true;bool shared=ask(1,30,2);h.sharedBag=false;
        inside.second=int.MaxValue-1;bool full=ask(1,30,2);inside.second=5;
        Assert(!shared && !full && stock.count==3 && inside.count==1,"a site that also uses the host's bag and a container that is full take nothing");
        stock.after=n=>{if(n<0)h.destroying.Add(h.registry[30u] as Component);};
        bool vanished=ask(1,30,2);stock.after=null;h.destroying.Clear();
        Assert(!vanished && stock.count==3 && inside.count==1,"a target that disappears before it got the item costs nothing");
        ((Credit)put.parts[1]).deltaAmount=3;inside.shortDebit=true;inside.after=n=>{if(n>0)throw new InvalidOperationException("listener");};
        h.Logger.quiet=m=>m.StartsWith("Item use ") || m.StartsWith("Stock r");
        bool half=ask(1,30,2);inside.after=null;inside.shortDebit=false;((Credit)put.parts[1]).deltaAmount=1;
        Assert(!half && inside.count==2 && stock.count==2,"nothing is refunded while the target keeps part of it");
        h.CloseScene();g.CloseScene();Time.unscaledTime=clock;
    }
    partial class Item{
        public bool isSellable=true;
        public bool CanWield{get{return false;}}
        public int itemId=1;
        public int ItemID{get{return itemId;}}
        public GameObject[] actions;
    }
    partial class Scene{
        public bool multi,differentItems,throwAfterSpawn;
        public Collider obstructionAfterSpawn;
        public WorldObject created;
        public Item food;
        public Item GetItemPrefab(int id){
            if(food!=null)return food;
            var item=(Item)Make(1,0).GetComponent(typeof(Item));
            var action=new GameObject();item.actions=new[]{action};
            action.Add<Tool>();action.Add<Place>().prefabs=new[]{Make(2,0)};
            action.Add<Cost>().itemPrefab=item;
            if(differentItems){
                var second=new GameObject().Add<Item>();second.itemId=2;
                action.Add<Cost>().itemPrefab=second;
            }
            if(multi){
                action.Add<Cost>().itemPrefab=item;
                ((Place)action.GetComponent(typeof(Place))).prefabs=new[]{new GameObject(),Make(2,0)};
            }
            return item;
        }
        public WorldObject CreateInstance(GameObject prefab,Vector3 p,Quaternion q,Vector3 scale,object par,bool serialize,bool collect,object mods){
            created=CreateWorldObjectInstance(2,p,q,scale,par,serialize,mods);
            if(throwAfterSpawn)throw new InvalidOperationException("creation callback");
            Physics.overlap=obstructionAfterSpawn;
            return created;
        }
    }
    static BinaryReader StreamOf(Action<BinaryWriter> f){return new BinaryReader(new MemoryStream(Encode(f)));}
    static void DropCooldownTests(){
        var h=new Plugin(true);
        var bag=h.bins[-2].Inventory;
        Func<bool> hostDrop=()=>{int before=bag.count;h.DropOne(1);return bag.count==before-1;};
        // Always report current stock, so a stale count cannot mask a missing cooldown.
        Func<bool> guestDrop=()=>h.HostDrop(StreamOf(w=>{w.Write(h.bagEpoch);w.Write(1);w.Write(bag.count);}));
        foreach(bool hostFirst in new[]{true,false}){
            var first=hostFirst?hostDrop:guestDrop;
            var partner=hostFirst?guestDrop:hostDrop;
            string role=hostFirst?"host":"guest";
            Time.unscaledTime+=1;
            float start=Time.unscaledTime;
            bag.count=3;bag.debits=0;
            bool accepted=first();
            Time.unscaledTime=start+.19f;
            Assert(accepted && !first() && bag.count==2 && bag.debits==1 && h.births.Count==1,
                role+" repeat drop blocked before 0.2 s");
            Assert(partner() && bag.count==1 && bag.debits==2 && h.births.Count==2,
                role+" drop allows partner within 0.2 s");
            Time.unscaledTime=start+.2f;
            Assert(first() && bag.count==0 && bag.debits==3 && h.births.Count==3,
                role+" drop available again at 0.2 s");
            h.CloseScene();h.OpenScene();
        }
        bag.count=2;
        Assert(hostDrop() && guestDrop() && bag.count==0 && h.births.Count==2,"scene reset clears both drop cooldowns");
        h.CloseScene();
    }
    static void ActionTests(Plugin h,Plugin g){
        DropCooldownTests();
        var dropper=new Plugin(true);
        var stock=dropper.bins[-2].Inventory;
        try{
            Physics.desk=true;
            Assert(dropper.HostDrop(StreamOf(w=>{w.Write(dropper.bagEpoch);w.Write(1);w.Write(stock.count);})) &&
                stock.count==2 && stock.debits==1 && dropper.births.Count==1 &&
                dropper.births.Peek().transform.position.x>0,"guest facing a desk drops one beside it");
            Time.unscaledTime+=1;
            dropper.DropOne(1);
            Assert(stock.count==1 && stock.debits==2 && dropper.births.Count==2,"host uses the same clear side");
            Physics.boxedIn=true;Time.unscaledTime+=1;dropper.DropOne(1);
            Physics.boxedIn=false;Physics.noFloor=true;Time.unscaledTime+=1;dropper.DropOne(1);
            Physics.noFloor=false;Physics.occupied=true;Time.unscaledTime+=1;dropper.DropOne(1);
            Assert(stock.count==1 && stock.debits==2 && dropper.births.Count==2,
                "no debit for blocked paths, unsafe ledges or occupied landing points");
        }finally{
            Physics.desk=Physics.boxedIn=Physics.noFloor=Physics.occupied=false;
            dropper.CloseScene();
        }
        self=h;h.toolType=typeof(Tool);h.costType=typeof(Cost);h.placeType=typeof(Place);
        var tree=Make(4,20).GetComponent(typeof(WorldObject));var otherTree=Make(4,20).GetComponent(typeof(WorldObject));
        h.registry[(uint)20]=tree;g.registry[(uint)20]=otherTree;
        Func<BinaryReader> hit=()=>StreamOf(w=>{w.Write(20u);w.Write(4);w.Write(1);w.Write(0);});
        h.destroying.Add(tree);
        Assert(!h.HostTool(hit()) && tree.GetComponent<Health>().CurrentHealth==10 && h.Lookup(20)==tree,
            "tool cannot hit pending despawn while build replay can still resolve its anchor");
        h.destroying.Remove(tree);
        Assert(h.HostTool(hit()) && !h.HostTool(hit()),"host tool computes damage and rejects rapid repeat");
        h.Pump(g,12);
        Assert(otherTree.GetComponent<Health>().CurrentHealth==8,"guest receives host tool damage");
        // Every headquarters piece keeps its pivot at the middle of the building.
        self=h;
        var home=tree.transform.position;
        var solid=tree.GetComponent<BoxCollider>()??tree.gameObject.Add<BoxCollider>();
        Action<string,bool,Vector3> reach=(message,expected,middle)=>{
            Time.unscaledTime+=1;solid.bounds=new Bounds{center=middle,size=new Vector3(4,4,1)};
            int health=tree.GetComponent<Health>().CurrentHealth=10;
            Assert(h.HostTool(hit())==expected && (tree.GetComponent<Health>().CurrentHealth<health)==expected,message);
        };
        var far=h.remote+new Vector3(17,0,0);tree.transform.position=far;
        reach("corner wall in front of the guest accepts a hit though its pivot is 17 m away",true,h.remote+new Vector3(3,0,0));
        reach("wall that is out of reach itself still refuses a hit",false,h.remote+new Vector3(15,0,0));
        solid.isTrigger=true;reach("a trigger zone does not extend the reach",false,h.remote);solid.isTrigger=false;
        solid.enabled=false;reach("a disabled collider does not extend the reach",false,h.remote);solid.enabled=true;
        tree.transform.position=home;Time.unscaledTime+=1;h.journal.Clear();
        self=h;
        Func<BinaryReader> place=()=>StreamOf(w=>{w.Write(0);w.Write(1);w.Write(0);WritePosition(w,Vector3.forward);WritePosition(w,Vector3.up);});
        var scene=(Scene)h.world;
        var bag=h.bins[-2].Inventory;
        var wall=new GameObject().Add<BoxCollider>();
        Physics.overlap=wall;
        Assert(!h.HostPlace(place()) && bag.debits==0 && scene.created==null,"occupied placement refused before debit");
        Physics.overlap=null;
        Time.unscaledTime+=1;
        scene.differentItems=true;bag.throwOnSecond=true;
        Assert(!h.HostPlace(place()) && bag.debits==2 && bag.count==3 && bag.second==5 &&
            !h.movingItems && scene.created==null,"second stack throws after partial debit, both refunded exactly");
        Time.unscaledTime+=1;
        scene.differentItems=false;bag.throwOnSecond=false;bag.shortDebit=true;
        Assert(!h.HostPlace(place()) && bag.debits==3 && bag.count==3 && scene.created==null,
            "silent short debit refunded before creation");
        Time.unscaledTime+=1;
        bag.shortDebit=false;scene.throwAfterSpawn=true;scene.deferred=true;
        Assert(!h.HostPlace(place()) && bag.count==3 && scene.despawnCount==1 && h.births.Count==0 &&
            h.destroying.Contains(scene.created),"creation throw after native spawn schedules removal without publishing");
        h.Pump(g,12.2f);self=h;scene.Flush();scene.deferred=false;
        Assert(!scene.created && h.waiting.Count==0 && h.serial==Dynamic && g.latestSpawn==0,
            "deferred rollback leaks no guest spawn or host alias");
        Time.unscaledTime+=1;
        scene.throwAfterSpawn=false;scene.obstructionAfterSpawn=wall;
        Assert(!h.HostPlace(place()) && bag.count==3 && scene.despawnCount==2 && !scene.created &&
            h.births.Count==0 && h.Logger.rejected==4,"native snap into obstacle rolls back creation and debit");
        scene.obstructionAfterSpawn=null;Physics.overlap=null;
        Time.unscaledTime+=1;
        scene.multi=true;
        Assert(!h.HostPlace(place()) && h.bins[-2].Inventory.count==3,"combined placement cost checked before any debit");
        h.bins[-2].Inventory.count=5;
        Assert(h.HostPlace(place()) && h.bins[-2].Inventory.count==1,"one building plus cosmetic prefab costs exact combined amount");
        Time.unscaledTime+=1;scene.multi=false;bag.count=3;
        Physics.overlap=scene.created.GetComponent<BoxCollider>();
        Assert(!h.HostPlace(place()) && bag.count==3 && h.births.Count==1,"duplicate placement on occupied footprint refused");
        Physics.overlap=null;Time.unscaledTime+=1;
        Assert(h.HostPlace(place()) && h.bins[-2].Inventory.count==1,"placement debits host-defined cost");
        Time.unscaledTime+=1;
        Assert(!h.HostPlace(place()) && h.bins[-2].Inventory.count==1,"insufficient placement materials");
        h.Pump(g,13);Assert(g.Lookup(h.serial).GetComponent<Machine>(),"placed machine reached guest");
        self=h;
        Func<BinaryReader> drop=()=>StreamOf(w=>{w.Write(0);w.Write(1);w.Write(1);});
        int repairs=bag.repairs;
        for(int fault=0;fault<3;fault++){
            bag.throwDebit=fault==0;scene.badDrop=fault==1;StackItem.throwSet=fault==2;
            Assert(!h.HostDrop(drop()) && bag.count==1 && bag.repairs==++repairs && h.births.Count==0 &&
                h.waiting.Count==0 && !h.movingItems && h.placementSpawns==null,"drop failure conserves stock "+fault);
            Time.unscaledTime+=1;
        }
        StackItem.throwSet=false;
        Assert(h.HostDrop(drop()) && h.bins[-2].Inventory.count==0,"drop spent final unit");
        Time.unscaledTime+=1;
        Assert(!h.HostDrop(drop()) && !h.HostTool(hit()),"no stale drop or tool without stock");
        h.Pump(g,14);Assert(g.Lookup(h.serial).GetComponent<StackItem>().Amount==1,"exactly one dropped unit replicated");
    }
}
