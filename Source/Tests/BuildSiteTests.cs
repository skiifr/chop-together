using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
namespace UnityEngine {
    public partial class Object {
        public static GameObject Instantiate(GameObject prefab,Vector3 at,Quaternion rot){
            var go=new GameObject();go.transform.SetPositionAndRotation(at,rot);return go;
        }
    }
    public partial class GameObject {
        public bool activeSelf {get{return activeInHierarchy;}}
        public void SetActive(bool active){activeInHierarchy=active;}
        public T[] GetComponentsInChildren<T>(bool inactive){return parts.OfType<T>().ToArray();}
    }
    public class MeshRenderer:Component{}
    public class MeshFilter:Component{}
    public class LODGroup:Component{}
    public class SkinnedMeshRenderer:Component{}
    public class MonoBehaviour:Component{}
    public class Collider:Component{public bool enabled=true,isTrigger;public Bounds bounds;}
    public class SphereCollider:Collider{public Vector3 center;public float radius;}
    public class CapsuleCollider:Collider{public Vector3 center;public float radius,height;public int direction;}
    public class BoxCollider:Collider{public Vector3 center,size=Vector3.one;}
    public class MeshCollider:Collider{public Mesh sharedMesh;}
    public class Mesh:Object{public Bounds bounds;}
    public struct Bounds{
        public Vector3 center,size;
        public float SqrDistance(Vector3 p){
            Func<float,float,float> gap=(d,s)=>Math.Max(0,Math.Abs(d)-s/2);
            var d3=p-center;
            return new Vector3(gap(d3.x,size.x),gap(d3.y,size.y),gap(d3.z,size.z)).sqrMagnitude;
        }
    }
}
public partial class Plugin{
    partial void ReadBuildSite(BinaryReader r);
    readonly Queue<byte[]> sitePackets=new Queue<byte[]>();
    class SiteAction{
        public PlainRecipe recipe=new PlainRecipe();
        public GameObject spawnOnCraft,destroyAfterCraft;
        public Transform spawnPosition;
    }
    class AutoCrafter:Component{public List<SiteAction> recipeActions=new List<SiteAction>();}
    class Mission:MonoBehaviour{}
    class AnimatedMover:MonoBehaviour{}
    class PhysicsMover:MonoBehaviour{}
    class ObjectMaterial:MonoBehaviour{}
    class PieceSpawn{public GameObject prefab;}
    class SpawnOnDestroy:Component{public PieceSpawn[] spawns;}
    class SpawnOnChangeHealth:Component{public PieceSpawn[] onHealthAdded,onHealthRemoved;}
    // A headquarters floor slab: a saved mesh on a mesh collider. It has no
    // health and no root box collider.
    static GameObject Slab(uint id=0){
        var slab=Make(9,id);slab.Add<MeshRenderer>();slab.Add<MeshCollider>();slab.Add<ObjectMaterial>();return slab;
    }
    static void FinishedPieceTests(){
        var h=new Plugin(true);var g=new Plugin(false);
        // The blueprint breaks, the game spawns the prefab, then the hook runs.
        Func<Component,GameObject,Component> finish=(blueprint,made)=>{
            self=h;var wo=made.GetComponent(h.woType);Spawned(wo);FinishedPiece(blueprint);return wo;
        };
        Func<GameObject,Component> broken=prefab=>{
            var b=new GameObject().Add<SpawnOnDestroy>();b.spawns=new[]{new PieceSpawn(),new PieceSpawn{prefab=prefab}};return b;
        };
        var floor=finish(broken(Slab()),Slab(801));
        floor.transform.SetPositionAndRotation(new Vector3(241,99,216),Quaternion.Euler(new Vector3(0,90,0)));
        h.Pump(g,1);
        var seen=g.Lookup(h.NetworkId(floor));
        Assert(seen && Model(seen)==9 && seen.transform.position.x==241 && seen.transform.eulerAngles.y==90,
            "finished mesh floor reaches the guest at the host pose");
        Assert(!h.watching.Contains(floor),"finished scenery adds nothing to the motion scan");
        self=h;((Scene)h.world).DestroyInstance(floor.gameObject);h.Pump(g,2);
        Assert(!seen,"removed finished floor disappears on the guest");
        var changed=new GameObject().Add<SpawnOnChangeHealth>();changed.onHealthRemoved=new[]{new PieceSpawn{prefab=Slab()}};
        var stage=finish(changed,Slab(802));h.Pump(g,3);
        Assert(g.Lookup(h.NetworkId(stage)),"piece spawned by a health change reaches the guest");
        Action<string,GameObject,GameObject> skipped=(message,prefab,made)=>{
            var wo=finish(broken(prefab),made);int before=h.ids.Count;h.Pump(g,4);
            Assert(h.ids.Count==before && !h.ids.ContainsKey(wo) && h.finished.Count==0,message);
        };
        var lift=Slab();lift.Add<AnimatedMover>();lift.Add<PhysicsMover>();
        var cabin=finish(broken(lift),Slab(810));h.Pump(g,3.5f);
        Assert(g.Lookup(h.NetworkId(cabin)),"a finished elevator reaches the guest with its moving cabin");
        var mission=Slab();mission.Add<Mission>();skipped("a piece with its own mission stays with the story sync",mission,Slab(803));
        var temporary=Slab();((WorldObject)temporary.GetComponent(typeof(WorldObject))).serializeWorldObject=false;skipped("unsaved debris stays local",temporary,Slab(804));
        skipped("an invisible helper stays on the host",Make(9,0),Make(9,805));
        self=h;var stray=Slab(806).GetComponent(h.woType);Spawned(stray);h.Pump(g,5);
        Assert(!h.ids.ContainsKey(stray),"scenery from any other source is still not published");
        self=g;FinishedPiece(broken(Slab()));Assert(g.finished.Count==0,"guest never marks finished pieces");
        h.CloseScene();g.CloseScene();
    }
    static void BuildSiteTests(Plugin h,Plugin g){
        FinishedPieceTests();
        h.BuildingSync=g.BuildingSync=false; // Exercise the legacy 12-byte key.
        h.siteCrafter=g.siteCrafter=typeof(AutoCrafter);
        GameObject ghost=Make(9,133),guestGhost=Make(9,133);
        h.registry[133u]=ghost.GetComponent(h.woType);
        g.registry[133u]=guestGhost.GetComponent(g.woType);
        var product=Make(9,134).GetComponent(h.woType);
        self=h;Spawned(product);
        SiteCompleted(new SiteAction{spawnOnCraft=Make(9,0),destroyAfterCraft=ghost},ghost);
        ((Scene)h.world).DestroyInstance(ghost);
        h.Pump(g,20);
        Assert(!guestGhost && g.Lookup(h.NetworkId(product)),"plain construction ghost removed and host bridge replicated");
        GameObject a=Make(2,137),b=Make(2,137);
        h.registry[137u]=a.GetComponent(h.woType);
        g.registry[137u]=b.GetComponent(g.woType);
        var output=new GameObject();output.Add<MeshRenderer>();
        var localGhost=new GameObject();localGhost.Add<MeshRenderer>();localGhost.transform.parent=b.transform;
        var action=new SiteAction{spawnOnCraft=output,destroyAfterCraft=localGhost,
            spawnPosition=new Transform{position=new Vector3(4,1,7)}};
        a.Add<AutoCrafter>().recipeActions.Add(action);
        var local=b.Add<AutoCrafter>();local.recipeActions.Add(action);
        var bad=new GameObject();bad.Add<MeshRenderer>();bad.Add<Machine>();
        local.recipeActions.Add(new SiteAction{spawnOnCraft=bad});
        Action<uint,int,int> receive=(id,asset,index)=>g.ReadBuildSite(StreamOf(w=>{w.Write(id);w.Write(asset);w.Write(index);}));
        receive(0,2,0);receive(137,1,0);receive(137,2,2);receive(137,2,1);
        Assert(g.appliedSites.Count==0 && localGhost,"unknown sites, mismatched assets, invalid actions and scripted prefabs ignored");
        self=h;SiteCompleted(action,a);SiteCompleted(action,a);h.Pump(g,21);
        Assert(!localGhost && g.appliedSites.Count==1 && g.appliedSites[new Site{id=137,asset=2}].visual.transform.position.z==7,"unregistered scenery uses local anchor once, retires child ghost");
        Assert(!localGhost.activeInHierarchy,"preview collision disabled before deferred destruction");
        var visual=g.appliedSites[new Site{id=137,asset=2}].visual;
        local.recipeActions[0]=new SiteAction{spawnOnCraft=output};
        receive(137,2,0);
        Assert(g.appliedSites.Count==1 && h.sentSites.Count==1,"duplicate completion and replaced local action cannot duplicate a site");
        var saved=Make(2,138);
        var savedWO=saved.GetComponent(g.woType);
        g.registry[138u]=savedWO;
        var moved=new GameObject();moved.Add<MeshRenderer>();moved.transform.parent=saved.transform;
        var savedAction=new SiteAction{spawnOnCraft=output,destroyAfterCraft=moved,
            spawnPosition=new Transform{position=new Vector3(8,2,1)}};
        saved.Add<AutoCrafter>().recipeActions.Add(savedAction);
        self=g;g.CacheBuildSite(savedWO,138);
        ((Scene)g.world).DestroyInstance(saved);
        moved.transform.parent=b.transform;
        receive(138,2,0);receive(138,2,0);
        Assert(!saved && g.appliedSites.Count==2 && g.appliedSites[new Site{id=138,asset=2}].visual.transform.position.x==8,
            "late static completion uses cached local site pose exactly once after removal");
        Assert(moved && moved.activeInHierarchy,"cached preview reparented to another site stays intact");
        uint future=Dynamic+600;
        receive(future,2,0);receive(future,2,0);
        Assert(g.pendingSites.Count==1,"duplicate completions before a dynamic site spawn share one retry");
        var later=Make(2,139);var laterWO=later.GetComponent(g.woType);
        var shape=new GameObject();shape.Add<MeshRenderer>();shape.Add<CapsuleCollider>();
        var blocker=new GameObject();blocker.Add<BoxCollider>();blocker.transform.parent=later.transform;
        later.Add<AutoCrafter>().recipeActions.Add(new SiteAction{spawnOnCraft=shape,destroyAfterCraft=blocker});
        g.replicas[future]=laterWO;g.ids[laterWO]=future;
        g.retrySitesAt=Time.unscaledTime+.15f;
        g.CacheBuildSite(laterWO,future);
        g.BuildSiteTick(Time.unscaledTime);
        Assert(!blocker && !blocker.activeInHierarchy && g.pendingSites.Count==0 && g.appliedSites.Count==3,
            "dynamic anchor retry applies static collision and removes collider-only child preview");
        var unsafePreview=new GameObject();unsafePreview.Add<MeshRenderer>();unsafePreview.transform.parent=b.transform;
        local.recipeActions.Add(new SiteAction{destroyAfterCraft=unsafePreview,spawnOnCraft=bad});
        receive(137,2,2);
        Assert(g.appliedSites.Count==3 && unsafePreview && unsafePreview.activeInHierarchy,
            "rejected scripted output neither runs nor removes its old preview");
        var foreign=new GameObject();foreign.Add<MeshRenderer>();
        local.recipeActions.Add(new SiteAction{destroyAfterCraft=foreign});
        receive(137,2,3);
        Assert(foreign && foreign.activeInHierarchy,"unrelated scenery is never removed");
        var source=Make(2,141);var target=Make(2,141);
        h.registry[141u]=source.GetComponent(h.woType);g.registry[141u]=target.GetComponent(g.woType);
        var stage=new SiteAction{spawnOnCraft=output};
        source.Add<AutoCrafter>().recipeActions.Add(stage);
        target.Add<AutoCrafter>().recipeActions.Add(stage);
        self=h;SiteCompleted(stage,source);h.SendBuildSites();
        Assert(h.sitePackets.Count==1 && h.sitePackets.Peek().Length==12,"one initial completion packet per host action");
        h.sitePackets.Clear();Time.unscaledTime+=1.2f;h.Pump(g,Time.unscaledTime);
        Assert(g.appliedSites.Count==4,"bounded correction repairs a missed static completion");
        Time.unscaledTime+=5;h.Pump(g,Time.unscaledTime);
        Assert(g.appliedSites.Count==4 && h.corrections.Count==0,"final correction stops without replaying completed work");
        receive(142,2,0);g.BuildSiteTick(Time.unscaledTime+12);
        Assert(g.pendingSites.Count==0 && g.appliedSites.Count==4,"unknown anchors expire without spawning arbitrary content");
        h=new Plugin(true);h.siteCrafter=typeof(AutoCrafter);
        self=h;var early=Make(2,143);var earlyWO=early.GetComponent(h.woType);
        early.Add<AutoCrafter>().recipeActions.Add(stage);
        for(int i=0;i<16384;i++){
            h.unpublished.Add(++h.serial);
            h.journal.Enqueue(new SceneChange{op=Change.Spawn,id=h.serial,asset=1});
        }
        Spawned(earlyWO);SiteCompleted(stage,early);
        Assert(h.NetworkId(earlyWO)>=Dynamic && h.pendingByAnchor.ContainsKey(h.NetworkId(earlyWO)),
            "same-frame multi-stage site completion uses its host alias");
        h.sitePackets.Clear();h.refuseScene=true;Time.unscaledTime+=12;
        h.SceneTick(Time.unscaledTime);
        Assert(h.sitePackets.Count==0 && h.pendingByAnchor.Count==1,"blocked spawn cannot start guest visual expiry");
        h.journal.Enqueue(new SceneChange{op=Change.Remove,id=h.NetworkId(earlyWO),asset=2});
        h.CompactLoadingScene();
        h.refuseScene=false;
        for(int frame=0;frame<256;frame++){
            Time.unscaledTime+=.05f;
            h.SceneTick(Time.unscaledTime);
        }
        Assert(h.sitePackets.Count==0 && h.unpublished.Count==1 && h.journal.Count==2,
            "visual survives 16384 earlier spawns across 12.8 seconds of accepted scene frames "+h.sitePackets.Count+"/"+h.unpublished.Count+"/"+h.journal.Count);
        h.SceneTick(Time.unscaledTime+.1f);
        Assert(h.sitePackets.Count==1 && h.pendingByAnchor.Count==0,"accepted spawn releases its visual in the same tick");
        Assert(h.journal.Count==1 && h.journal.Peek().op==Change.Remove,"final site replay precedes removal");
        h.SceneTick(Time.unscaledTime+.2f);
        Assert(h.journal.Count==0 && h.sitePackets.Count==1,"station removal resumes without duplicating output");
        for(uint i=1;i<=512;i++)h.QueueSite(new Site{id=i,asset=2},new SitePlan());
        h.journal.Enqueue(new SceneChange{op=Change.Remove,id=512,asset=2});
        h.sitePackets.Clear();h.SceneTick(Time.unscaledTime+.3f);
        Assert(h.sitePackets.Count==32 && BitConverter.ToUInt32(h.sitePackets.Peek(),0)==512 &&
            h.siteQueue.Count==480,"retiring anchor takes priority within the bounded visual budget");
        h.SceneTick(Time.unscaledTime+.4f);
        Assert(h.journal.Count==0,"unrelated visual backlog cannot stall removal");
        while(h.corrections.Count<SiteBacklog)h.corrections.Enqueue(new ReplaySite{at=Time.unscaledTime+5});
        h.journal.Enqueue(new SceneChange{op=Change.Remove,id=511,asset=2});
        h.sitePackets.Clear();h.SceneTick(Time.unscaledTime+.5f);h.SceneTick(Time.unscaledTime+.6f);
        Assert(h.journal.Count==0 && h.sitePackets.Count==1 && BitConverter.ToUInt32(h.sitePackets.Peek(),0)==511 &&
            h.corrections.Count==SiteBacklog,"full correction queue cannot hold a retiring station or exceed its cap");
        g.CloseScene();
        Assert(!visual && g.appliedSites.Count==0 && g.anchors.Count==0 &&
               g.pendingKeys.Count==0,"site visuals, caches and deduplication cleared at teardown");
        AuthoritativeSiteTests();
        SiteIdentityTests();
        PlainProductTests();
    }
    class PlainRecipe{
        public int id=41;
        public GameObject[] outputGameObject;
        public object[] output=new object[0];
    }
    class PlainStation:Component{
        public Transform spawnPosition,spawnTargetPosition;
        public object onCrafted;
        public PlainRecipe recipe;
    }
    static int RecipeId(object recipe){return ((PlainRecipe)recipe).id;}
    static object StationRecipe(Component station,int wanted){
        var recipe=((PlainStation)station).recipe;
        return recipe!=null && recipe.id==wanted?recipe:null;
    }
    static void PlainProductTests(){
        var h=new Plugin(true);var g=new Plugin(false);
        h.crafterType=g.crafterType=typeof(PlainStation);
        var a=Make(2,91);var b=Make(2,91);
        h.registry[91u]=a.GetComponent(h.woType);g.registry[91u]=b.GetComponent(g.woType);
        var host=a.Add<PlainStation>();var guest=b.Add<PlainStation>();
        var prefab=new GameObject();prefab.Add<MeshRenderer>();
        var local=new GameObject();local.Add<MeshRenderer>();
        host.recipe=new PlainRecipe{outputGameObject=new[]{prefab}};
        guest.recipe=new PlainRecipe{outputGameObject=new[]{local}};
        host.spawnPosition=new Transform{position=new Vector3(5,2,3),rotation=Quaternion.Euler(new Vector3(0,30,0))};
        guest.spawnPosition=new Transform{position=new Vector3(9,9,9)};
        self=h;
        CraftedProduct(host,host.recipe,false);
        host.spawnTargetPosition=new Transform();CraftedProduct(host,host.recipe,true);
        host.spawnTargetPosition=null;host.onCrafted=new object();CraftedProduct(host,host.recipe,true);
        host.onCrafted=null;host.recipe.output=new object[1];CraftedProduct(host,host.recipe,true);
        host.recipe.output=new object[0];h.BuildingSync=false;CraftedProduct(host,host.recipe,true);
        h.BuildingSync=true;
        Assert(h.sentSites.Count==0,"failed, spline, callback, mixed and legacy crafts produce no static replay");
        CraftedProduct(host,host.recipe,true);
        host.spawnPosition.position=new Vector3(6,2,3);CraftedProduct(host,host.recipe,true);
        host.spawnPosition=null;host.onCrafted=new object();a.transform.position=new Vector3(8,8,8);
        CraftedProduct(host,host.recipe,true);
        h.SendBuildSites();
        Assert(h.sitePackets.Count==3 && h.sitePackets.Peek().Length==44,"one plain product frame per successful craft generation");
        var bytes=h.sitePackets.Peek();
        h.Pump(g,12);
        var first=new Site{id=91,asset=2,index=256,recipe=41,generation=1};
        var second=first;second.generation=2;
        var third=first;third.generation=3;
        var visual=g.appliedSites[first].visual;
        Assert(g.appliedSites.Count==3 && g.appliedSites[first].output==local && visual.transform.position.x==5 &&
            visual.transform.eulerAngles.y==30 && g.appliedSites[second].visual.transform.position.x==6 &&
            g.appliedSites[third].visual.transform.position.sqrMagnitude==0 && SiteDigest(h)==SiteDigest(g),
            "repeated static products use local prefabs and captured native poses including origin fallback");
        visual.transform.position=new Vector3(7,0,0);
        h.RepairSites(91%64);h.Pump(g,13);
        Assert(g.appliedSites.Count==3 && visual.transform.position.x==5 && SiteDigest(h)==SiteDigest(g),
            "plain product repair corrects drift without repeating crafts or adding clones");
        g.ClearBuildSites();local.Add<Machine>();
        g.ReadBuildSite(new BinaryReader(new MemoryStream(bytes)));
        Assert(g.appliedSites.Count==0,"scripted local recipe cannot be cloned by a plain product frame");
        h.CloseScene();g.CloseScene();
    }
    static ulong SiteDigest(Plugin peer){
        var ledger=new BuildingLedger();
        peer.AddSiteHashes(ledger);return ledger.Digest();
    }
    static void SiteIdentityTests(){
        var h=new Plugin(true);var g=new Plugin(false);
        h.siteCrafter=g.siteCrafter=typeof(AutoCrafter);
        var host=Make(2,25);var guest=Make(2,25);
        h.registry[25u]=host.GetComponent(h.woType);g.registry[25u]=guest.GetComponent(g.woType);
        var first=new GameObject();first.Add<MeshRenderer>();
        var second=new GameObject();second.Add<MeshRenderer>();
        var preview=new GameObject();preview.Add<BoxCollider>();preview.transform.parent=guest.transform;
        var source=host.Add<AutoCrafter>();var target=guest.Add<AutoCrafter>();
        source.recipeActions.Add(new SiteAction{spawnOnCraft=first});
        source.recipeActions.Add(new SiteAction{spawnOnCraft=second});
        target.recipeActions.Add(new SiteAction{spawnOnCraft=first});
        target.recipeActions.Add(new SiteAction{spawnOnCraft=second,destroyAfterCraft=preview});
        self=h;SiteCompleted(source.recipeActions[1],host);h.SendBuildSites();
        var packet=h.sitePackets.Dequeue();
        Assert(packet.Length==40 && BitConverter.ToInt32(packet,8)==1 && BitConverter.ToInt32(packet,12)==41,
            "static site identifies both the action ordinal and source recipe");
        self=g;
        var wrong=(byte[])packet.Clone();wrong[12]++;
        var missing=new Site{id=25,asset=2,index=1};
        g.ReadBuildSite(StreamOf(w=>{missing.Write(w);new SitePose().Write(w);}));
        g.ApplySite(missing,new SitePose{authoritative=true});
        h.ApplySite(new Site{id=25,asset=2,index=1,recipe=41},new SitePose{authoritative=true});
        Assert(h.appliedSites.Count==0 && g.appliedSites.Count==0,"direct replay rejects local host application and missing negotiated recipe");
        g.ReadBuildSite(new BinaryReader(new MemoryStream(wrong)));
        Assert(g.appliedSites.Count==0 && preview && preview.activeInHierarchy,
            "missing or mismatched recipe cannot spawn scenery or retire a preview");
        g.ReadBuildSite(new BinaryReader(new MemoryStream(packet)));
        var key=new Site{id=25,asset=2,index=1,recipe=41};
        Assert(g.appliedSites.Count==1 && g.appliedSites[key].output==second && !preview,
            "same-recipe actions use the exact selected output");
        self=h;source.recipeActions.Add(source.recipeActions[0]);
        SiteCompleted(source.recipeActions[0],host);source.recipeActions.RemoveAt(2);
        host.Add<AutoCrafter>();SiteCompleted(source.recipeActions[0],host);
        Assert(h.sentSites.Count==1,"duplicate action references and ambiguous host components do not publish a guessed index");
        self=g;guest.Add<AutoCrafter>();
        var other=new Site{id=25,asset=2,index=0,recipe=41};
        g.ReadBuildSite(StreamOf(w=>{other.Write(w);new SitePose().Write(w);}));
        Assert(g.appliedSites.Count==1,"ambiguous guest component cannot replay the first matching action");
        h.CloseScene();g.CloseScene();
    }
    static void AuthoritativeSiteTests(){
        var h=new Plugin(true);var g=new Plugin(false);
        h.BuildingSync=g.BuildingSync=true;
        h.siteCrafter=g.siteCrafter=typeof(AutoCrafter);
        var a=Make(2,77);var b=Make(2,77);
        var owner=a.GetComponent(h.woType);
        h.registry[77u]=owner;g.registry[77u]=b.GetComponent(g.woType);
        var prefab=new GameObject();prefab.Add<MeshRenderer>();
        var hostAction=new SiteAction{spawnOnCraft=prefab};
        var preview=new GameObject();preview.Add<BoxCollider>();preview.transform.parent=b.transform;
        a.Add<AutoCrafter>().recipeActions.Add(hostAction);
        b.Add<AutoCrafter>().recipeActions.Add(new SiteAction{spawnOnCraft=prefab,destroyAfterCraft=preview});
        var key=new Site{id=77,asset=2,recipe=41};
        g.ReadBuildSite(StreamOf(new Site{id=77,asset=2}.Write));
        Assert(g.appliedSites.Count==0 && preview,"negotiated peer rejects legacy site key without pose");
        self=h;h.Watch(owner,77);
        a.transform.SetPositionAndRotation(new Vector3(3,0,0),Quaternion.Euler(new Vector3(0,90,0)));
        Time.unscaledTime=1;SiteCompleted(hostAction,a);h.Pump(g,1);
        var visual=g.appliedSites[key].visual;
        Assert(b.transform.position.x==3 && visual.transform.position.x==3 && visual.transform.eulerAngles.y==90 &&
            !preview && !preview.activeInHierarchy,"distinct anchors move and complete in one tick with correct pose and no preview blocker");
        visual.transform.position=new Vector3(9,0,0);
        Assert(SiteDigest(h)!=SiteDigest(g),"digest detects actual guest visual drift");
        Time.unscaledTime=2.1f;h.Pump(g,2.1f);
        Assert(g.appliedSites[key].visual==visual && visual.transform.position.x==3,"correction moves the existing visual in place");
        Time.unscaledTime=6.2f;h.Pump(g,6.2f);
        Assert(h.corrections.Count==0 && g.appliedSites.Count==1 && SiteDigest(h)==SiteDigest(g),
            "both corrections preserve one synchronized visual");
        self=h;((Scene)h.world).DestroyInstance(a);h.Pump(g,6.4f);
        Assert(!b,"host removal retires the guest anchor");
        UnityEngine.Object.Destroy(visual);
        Assert(SiteDigest(h)!=SiteDigest(g),"missing visual changes the site digest");
        h.RepairSites(77%64);h.RepairSites(77%64);
        Assert(h.siteQueue.Count==1,"repeated targeted repair coalesces");
        h.Pump(g,7);
        Assert(g.appliedSites[key].visual && g.appliedSites[key].visual!=visual && SiteDigest(h)==SiteDigest(g),
            "targeted repair recreates missing scenery after site removal");
        self=h;
        for(uint id=78;id<=589;id++){
            var site=Make(2,id);
            h.registry[id]=site.GetComponent(h.woType);
            site.Add<AutoCrafter>().recipeActions.Add(hostAction);
            site.transform.position=new Vector3(id,0,0);
            SiteCompleted(hostAction,site);
            if(id==589)continue;
            var replica=Make(2,id);g.registry[id]=replica.GetComponent(g.woType);
            replica.Add<AutoCrafter>().recipeActions.Add(new SiteAction{spawnOnCraft=prefab});
        }
        for(int i=0;i<16;i++)h.Pump(g,8+i*.05f);
        Assert(h.siteQueue.Count==0 && g.appliedSites.Count==512 && g.pendingKeys.Count==1,
            "completion 513 survives bounded sends and waits for its own anchor");
        var late=Make(2,589);g.registry[589u]=late.GetComponent(g.woType);
        late.Add<AutoCrafter>().recipeActions.Add(new SiteAction{spawnOnCraft=prefab});
        g.BuildSiteTick(9);
        Assert(h.sentSites.Count==513 && g.appliedSites.Count==513 && g.pendingKeys.Count==0 &&
            g.appliedSites[new Site{id=589,asset=2,recipe=41}].visual.transform.position.x==589 &&
            SiteDigest(h)==SiteDigest(g) && h.sceneMiss==0 && g.sceneMiss==0,
            "all 513 completions converge without missed sites or duplicate visuals");
        var lastKey=new Site{id=589,asset=2,recipe=41};
        UnityEngine.Object.Destroy(g.appliedSites[lastKey].visual);
        prefab.Add<Machine>();
        h.RepairSites(589%64);h.Pump(g,10);
        Assert(!g.appliedSites[lastKey].visual,"repair revalidates a cached prefab before cloning it");
        h.CloseScene();g.CloseScene();
    }
}
