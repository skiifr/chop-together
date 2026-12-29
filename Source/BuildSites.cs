using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

public partial class Plugin {
    Type siteCrafter;
    const int SiteBacklog=32768;
    // The one-shot key stays independent of the completion transform. A
    // correction updates that key's visual even after the site root is gone.
    struct SitePose {
        public Vector3 pos,angles;
        public bool authoritative;
        public void Write(BinaryWriter w){WritePosition(w,pos);WritePosition(w,angles);}
    }
    struct Site {
        public uint id,generation;
        public int asset,index,recipe;
        public void Write(BinaryWriter w){
            w.Write(id);w.Write(asset);w.Write(index);
            if(recipe!=0)w.Write(recipe);
            if(generation!=0)w.Write(generation);
        }
    }
    uint craftGeneration;
    int plainVisuals;
    readonly RepairIndex<Site> siteRepairs=new RepairIndex<Site>();
    readonly LinkedList<Site> siteQueue=new LinkedList<Site>();
    readonly Dictionary<uint,Queue<LinkedListNode<Site>>> pendingByAnchor=new Dictionary<uint,Queue<LinkedListNode<Site>>>();
    readonly HashSet<Site> queuedSites=new HashSet<Site>();
    readonly Dictionary<Site,SitePlan> sentSites=new Dictionary<Site,SitePlan>();
    readonly Dictionary<Site,SitePlan> appliedSites=new Dictionary<Site,SitePlan>();
    struct ReplaySite { public Site site;public float at;public bool final; }
    readonly Queue<ReplaySite> corrections=new Queue<ReplaySite>();
    readonly Queue<ReplaySite> pendingSites=new Queue<ReplaySite>();
    readonly Dictionary<Site,SitePose> pendingKeys=new Dictionary<Site,SitePose>();
    float retrySitesAt;
    bool siteOverflow;
    struct SitePlan {
        public GameObject output,ghost,visual;
        public Transform owner;
        public SitePose pose;
        public bool staticOutput,previewOnly;
    }
    readonly Dictionary<Site,SitePlan> anchors=new Dictionary<Site,SitePlan>();
    void InstallBuildSites(Assembly game,Harmony h){
        siteCrafter=game.GetType("WorldObjects.Useables.AutoInventoryCrafter",true);
        var action=game.GetType("WorldObjects.Useables.AutoInventoryCrafter+RecipeActions",true);
        h.Patch(AccessTools.Method(action,"Execute"),postfix:new HarmonyMethod(typeof(Plugin),"SiteCompleted"));
    }
    // The native transfer UI only deposits materials. When the last one arrives,
    // the host executes the recipe action and then removes destroyAfterCraft.
    // Never call Craft a second time or run a guest's inventory callbacks.
    partial void ObserveDepositCompletion(GameObject caller);
    static void SiteCompleted(object __instance,GameObject __0){
        if(!self || !self.recording || self.wire==null || !self.wire.Host || !__0)return;
        self.ObserveDepositCompletion(__0);
        try{self.RecordSite(__instance,__0);}
        catch(Exception ex){self.Logger.LogWarning("Build site: "+ex.GetBaseException().Message);}
    }
    // A root, list position and recipe must all agree. A recipe alone can
    // drive multiple distinct actions. No component ordinal exists on wire.
    IList SiteActions(GameObject caller){
        var components=caller.GetComponents(siteCrafter);
        if(components.Length!=1)return null;
        var actions=Field(components[0],"recipeActions") as IList;
        return actions!=null && actions.Count<=256?actions:null;
    }
    static int ActionIndex(IList actions,object action){
        int index=-1;
        for(int i=0;i<actions.Count;i++){
            if(!ReferenceEquals(action,actions[i]))continue;
            if(index!=-1)return -1;
            index=i;
        }
        return index;
    }
    int ActionRecipe(object action){
        return BuildingSync?RecipeId(Field(action,"recipe")):0;
    }
    void RecordSite(object action,GameObject caller){
        var output=Field(action,"spawnOnCraft") as GameObject;
        var ghost=Field(action,"destroyAfterCraft") as GameObject;
        var old=ghost?ghost.GetComponent(woType):null;
        if(old && !old.GetComponent(playerType))Watch(old,NetworkId(old));
        // Registered outputs use the usual Scene journal with native IDs and
        // poses, even if the finished prefab lacks health/inventory components.
        if(output && output.GetComponent(woType))MarkProduct(output);
        if((!output || output.GetComponent(woType)) && (!ghost || old))return;
        var actions=SiteActions(caller);
        if(actions==null)return;
        int index=ActionIndex(actions,action);
        if(index<0)return;
        int recipe=ActionRecipe(action);
        if(BuildingSync && recipe==0)return;
        var wo=caller.GetComponent(woType);
        if(!wo || wo.GetComponent(playerType))return;
        // A second stage can finish in the frame the first stage spawned.
        // Reserve its dynamic alias now, before unregister loses its identity.
        if(waiting.Contains(wo)){
            products.Add(wo);Birth(wo);
            if(!ids.ContainsKey(wo))return;
        }
        uint id=NetworkId(wo);
        if(id==0)return;
        var site=new Site{id=id,asset=Model(wo),index=index,recipe=recipe};
        if(sentSites.ContainsKey(site))return;
        var plan=Plan(wo,action);
        if(!Supported(plan))return;
        QueueSite(site,plan);
    }
    void QueueSite(Site key,SitePlan plan){
        if(queuedSites.Count>=SiteBacklog){siteOverflow=true;return;}
        sentSites.Add(key,plan);siteRepairs.Add(key.id,key);
        TrackQueuedSite(key);
    }
    void TrackQueuedSite(Site key){
        if(!queuedSites.Add(key))return;
        Queue<LinkedListNode<Site>> pending;
        if(!pendingByAnchor.TryGetValue(key.id,out pending))
            pendingByAnchor[key.id]=pending=new Queue<LinkedListNode<Site>>();
        var node=new LinkedListNode<Site>(key);
        pending.Enqueue(node);
        // Start the guest retry window only after the ordered transport accepts
        // this anchor. Unrelated completions can still go out immediately.
        if(!unpublished.Contains(key.id))siteQueue.AddLast(node);
    }
    Site NextSite(){
        // Prioritize a station about to disappear without scanning the backlog
        // or reordering its outputs. All sends share the same per-tick limit.
        Queue<LinkedListNode<Site>> pending;
        if(journal.Count!=0 && journal.Peek().op==Change.Remove &&
           pendingByAnchor.TryGetValue(journal.Peek().id,out pending) && pending.Peek().List!=null)
            return pending.Peek().Value;
        return siteQueue.First.Value;
    }
    void FinishSite(Site site){
        var pending=pendingByAnchor[site.id];
        siteQueue.Remove(pending.Dequeue());queuedSites.Remove(site);
        if(pending.Count==0)pendingByAnchor.Remove(site.id);
    }
    void ReleaseSites(uint id){
        Queue<LinkedListNode<Site>> pending;
        if(pendingByAnchor.TryGetValue(id,out pending))
            foreach(var node in pending)siteQueue.AddLast(node);
    }
    // Craft calls CreateInstance for each output, then invokes onCrafted.
    // The postfix can recover the original spawn transform only for static
    // recipes without intervening logic. A null anchor means origin/identity,
    // unlike RecipeActions.Execute, which falls back to the caller.
    static bool PlainOutputs(Component station,object recipe,GameObject[] outputs){
        if(outputs==null || outputs.Length==0 || outputs.Length>16 ||
            Field(station,"spawnTargetPosition") as Transform)return false;
        var items=Field(recipe,"output") as Array;
        if(items!=null && items.Length!=0)return false;
        foreach(var output in outputs)if(!output || !output.activeSelf || !StaticSiteVisual(output))return false;
        return true;
    }
    void RecordPlainProducts(Component station,object recipe,GameObject[] outputs){
        var wo=station.GetComponent(woType);
        if(!wo || wo.GetComponent(playerType) || station.GetComponents(crafterType).Length!=1 ||
            !PlainOutputs(station,recipe,outputs))return;
        var at=Field(station,"spawnPosition") as Transform;
        if(at && Field(station,"onCrafted")!=null)return;
        var pose=at?new SitePose{pos=at.position,angles=at.eulerAngles}:new SitePose();
        int recipeId=RecipeId(recipe);
        if(recipeId==0 || !ReferenceEquals(StationRecipe(station,recipeId),recipe))return;
        if(waiting.Contains(wo)){Birth(wo);if(!ids.ContainsKey(wo))return;}
        uint id=NetworkId(wo);
        if(id==0 || Lookup(id)!=wo)return;
        if(craftGeneration==uint.MaxValue || queuedSites.Count>SiteBacklog-outputs.Length ||
            plainVisuals>SiteBacklog-outputs.Length){siteOverflow=true;return;}
        craftGeneration++;
        for(int i=0;i<outputs.Length;i++){
            var key=new Site{id=id,asset=Model(wo),index=256+i,recipe=recipeId,generation=craftGeneration};
            QueueSite(key,new SitePlan{output=outputs[i],pose=pose,staticOutput=true});
            plainVisuals++;
        }
    }
    static bool Supported(SitePlan plan){
        if(plan.staticOutput)return plan.output && StaticSiteVisual(plan.output);
        return plan.previewOnly;
    }
    void SendSite(Site site){
        var pose=sentSites[site].pose;
        Send(Op.BuildSite,w=>{site.Write(w);if(BuildingSync)pose.Write(w);});
    }
    void RepairSites(int bucket){
        if(wire==null || !wire.Host || !BuildingSync)return;
        siteRepairs.Request(bucket);
        PumpSiteRepairs();
    }
    void PumpSiteRepairs(){
        // Leave room for new completions, and coalesce repeat requests.
        for(int i=0;i<32 && siteRepairs.Pending && siteQueue.Count<64;i++){
            var key=siteRepairs.Take();
            if(sentSites.ContainsKey(key))TrackQueuedSite(key);
        }
    }
    partial void SendBuildSites(){
        // A Harmony postfix must never interrupt native crafting. Surface
        // overload on the sync tick, as for the scene journal.
        if(siteOverflow)throw new IOException("Construction replay backlog exceeded. Rejoin the world.");
        PumpSiteRepairs();
        float now=Time.unscaledTime;
        for(int i=0;i<32 && siteQueue.Count>0;i++){
            var site=NextSite();
            // Production starts recording only after Install matches and
            // enables BuildingSync. Legacy fixtures can disable it explicitly.
            if(site.generation!=0 && !BuildingSync){
                FinishSite(site);sentSites.Remove(site);plainVisuals--;
                continue;
            }
            // A full retry queue must not block a first delivery ahead of
            // removal. The original frame still uses the reliable channel.
            bool retry=corrections.Count<SiteBacklog;
            if(!retry && (journal.Count==0 || journal.Peek().op!=Change.Remove || journal.Peek().id!=site.id))break;
            SendSite(site);
            FinishSite(site);
            if(retry)corrections.Enqueue(new ReplaySite{site=site,at=now+1});
        }
        for(int i=0;i<16 && corrections.Count>0 && now>=corrections.Peek().at;i++){
            var retry=corrections.Peek();
            SendSite(retry.site);
            corrections.Dequeue();
            if(!retry.final)corrections.Enqueue(new ReplaySite{site=retry.site,at=now+4,final=true});
        }
    }
    static bool StaticSiteVisual(GameObject prefab,bool preview=false){
        // Only bare scenery. Reject scripts, nested world objects, physics
        // bodies, cameras, audio, missing components and oversized prefabs.
        var parts=prefab.GetComponentsInChildren<Component>(true);
        if(parts.Length>512)return false;
        bool mesh=false,collider=false;
        foreach(var p in parts){
            if(p is MeshRenderer)mesh=true;
            else if(p is BoxCollider || p is MeshCollider || p is SphereCollider || p is CapsuleCollider)collider=true;
            else if(!(p is Transform || p is MeshFilter || p is LODGroup))return false;
        }
        return mesh || (preview && collider);
    }
    SitePlan Plan(Component wo,object action){
        var output=Field(action,"spawnOnCraft") as GameObject;
        var ghost=Field(action,"destroyAfterCraft") as GameObject;
        var at=Field(action,"spawnPosition") as Transform;
        if(!at)at=wo.transform;
        // A cached plan never authorizes deleting a nearby object by position.
        // Only the recipe's own unregistered child preview may be retired.
        if(!ghost || ghost.GetComponent(woType) || !ghost.transform.IsChildOf(wo.transform))ghost=null;
        return new SitePlan{output=output,ghost=ghost,owner=wo.transform,pose=new SitePose{pos=at.position,angles=at.eulerAngles},
            staticOutput=output && !output.GetComponent(woType),previewOnly=ghost && StaticSiteVisual(ghost,true)};
    }
    partial void CacheInitialSites(){
        if(wire==null || wire.Host || siteCrafter==null)return;
        foreach(Component c in Object.FindObjectsOfType(siteCrafter)){
            try{
                var wo=c?c.GetComponent(woType):null;
                if(wo)CacheBuildSite(wo,NetworkId(wo));
            }catch(Exception e){if(++sceneMiss<6)Logger.LogWarning("Site lookup · "+e.GetBaseException().Message);}
        }
    }
    // Keep the local recipe and the last valid pose through scene removal.
    // Only the host can supply a pose. The prefab always comes from the local recipe.
    partial void CacheBuildSite(Component wo,uint id){
        if(!recording || !wo || id==0 || wire==null || wire.Host || siteCrafter==null)return;
        try{
            if(wo.GetComponent(playerType))return;
            // Older hosts may publish the visual before its anchor. Wake the
            // bounded retry pass immediately when the replica becomes usable.
            if(pendingSites.Count!=0)retrySitesAt=0;
            var actions=SiteActions(wo.gameObject);
            if(actions==null)return;
            int asset=Model(wo);
            for(int i=0;i<actions.Count;i++){
                if(actions[i]==null || ActionIndex(actions,actions[i])!=i)continue;
                int recipe=ActionRecipe(actions[i]);
                if(BuildingSync && recipe==0)continue;
                var key=new Site{id=id,asset=asset,index=i,recipe=recipe};
                if(appliedSites.ContainsKey(key))continue;
                var plan=Plan(wo,actions[i]);
                if(plan.staticOutput || plan.ghost)anchors[key]=plan;
            }
        }catch(Exception e){if(++sceneMiss<6)Logger.LogWarning("Site cache · "+e.GetBaseException().Message);}
    }
    partial void ReadBuildSite(BinaryReader r){
        if(!recording || !Playing || wire==null || wire.Host)return;
        long length=r.BaseStream.Length-r.BaseStream.Position;
        if(BuildingSync ? length!=40 && length!=44 : length!=12)return;
        var key=new Site{id=r.ReadUInt32(),asset=r.ReadInt32(),index=r.ReadInt32()};
        if(key.id==0 || key.asset==0 || key.index<0)return;
        if(BuildingSync){
            key.recipe=r.ReadInt32();
            if(key.recipe==0)return;
        }
        if(length==44){
            key.generation=r.ReadUInt32();
            if(key.index<256 || key.index>=272 || key.generation==0)return;
        }else if(key.index>=256)return;
        var pose=new SitePose();
        if(BuildingSync){
            pose=new SitePose{authoritative=true,pos=ReadPosition(r),angles=ReadPosition(r)};
            if(Math.Abs(pose.angles.x)>360 || Math.Abs(pose.angles.y)>360 || Math.Abs(pose.angles.z)>360)return;
        }
        if(pendingKeys.ContainsKey(key)){pendingKeys[key]=pose;return;}
        if(ApplySite(key,pose))return;
        if(pendingKeys.Count>=SiteBacklog)throw new IOException("Construction anchor backlog exceeded. Rejoin the world.");
        pendingKeys.Add(key,pose);
        pendingSites.Enqueue(new ReplaySite{site=key,at=Time.unscaledTime+10});
    }
    partial void BuildSiteTick(float now){
        if(siteOverflow)throw new IOException("Static craft output limit exceeded. Rejoin the world.");
        if(pendingSites.Count==0 || now<retrySitesAt)return;
        retrySitesAt=now+.15f;
        for(int n=Math.Min(16,pendingSites.Count);n>0;n--){
            var next=pendingSites.Dequeue();
            if(ApplySite(next.site,pendingKeys[next.site]))pendingKeys.Remove(next.site);
            else if(now>=next.at){pendingKeys.Remove(next.site);sceneMiss++;}
            else pendingSites.Enqueue(next);
        }
    }
    static bool OwnedPreview(SitePlan plan){
        return plan.ghost && plan.owner && plan.ghost.transform.IsChildOf(plan.owner) && StaticSiteVisual(plan.ghost,true);
    }
    bool ApplySite(Site key,SitePose pose){
        if(!recording || !Playing || wire==null || wire.Host || key.id==0 || key.asset==0 ||
           BuildingSync!=pose.authoritative || BuildingSync!=(key.recipe!=0) ||
           (key.generation==0 ? key.index<0 || key.index>=256 :
             !BuildingSync || key.index<256 || key.index>=272))return true;
        try{
            SitePlan plan;
            if(!appliedSites.TryGetValue(key,out plan)){
                var wo=Lookup(key.id);
                if(key.generation!=0){
                    if(!wo)return false;
                    if(Model(wo)!=key.asset || wo.GetComponent(playerType))return true;
                    var stations=wo.GetComponents(crafterType);
                    if(stations.Length!=1)return true;
                    var recipe=StationRecipe(stations[0],key.recipe);
                    if(recipe==null)return false;
                    var outputs=Field(recipe,"outputGameObject") as GameObject[];
                    int slot=key.index-256;
                    if(!PlainOutputs(stations[0],recipe,outputs) || slot>=outputs.Length)return true;
                    plan=new SitePlan{output=outputs[slot],staticOutput=true};
                }else if(wo){
                    if(Model(wo)!=key.asset || wo.GetComponent(playerType))return true;
                    var actions=SiteActions(wo.gameObject);
                    if(actions==null || key.index>=actions.Count || actions[key.index]==null)return !pose.authoritative;
                    if(ActionIndex(actions,actions[key.index])!=key.index ||
                        ActionRecipe(actions[key.index])!=key.recipe)return true;
                    plan=Plan(wo,actions[key.index]);
                }else if(!anchors.TryGetValue(key,out plan))return false;
                if(!Supported(plan))return true;
            }
            if(pose.authoritative)plan.pose=pose;
            if(plan.staticOutput){
                var rotation=Quaternion.Euler(plan.pose.angles);
                if(!plan.visual){
                    // Revalidate on every clone, including resurrection after drift.
                    if(!plan.output || !StaticSiteVisual(plan.output))return true;
                    bool first=key.generation!=0 && !appliedSites.ContainsKey(key);
                    if(first && plainVisuals>=SiteBacklog){siteOverflow=true;return true;}
                    plan.visual=Object.Instantiate(plan.output,plan.pose.pos,rotation);
                    if(!plan.visual)return false;
                    if(first)plainVisuals++;
                }
                plan.visual.transform.SetPositionAndRotation(plan.pose.pos,rotation);
                plan.visual.transform.localScale=Vector3.one;
                if(!plan.visual.activeInHierarchy)plan.visual.SetActive(true);
            }
            appliedSites[key]=plan;
            anchors.Remove(key);
            if(OwnedPreview(plan)){
                plan.ghost.SetActive(false);
                Object.Destroy(plan.ghost);
            }
            return true;
        }catch(Exception e){
            if(++sceneMiss<6)Logger.LogWarning("Build site · "+e.GetBaseException().Message);
            return false;
        }
    }
    void AddSiteHashes(BuildingLedger ledger){
        // Execute returns no static instance. Freeze its spawn transform on
        // the host. On the guest read back the independent scene object.
        foreach(var pair in wire.Host?sentSites:appliedSites){
            var key=pair.Key;var plan=pair.Value;
            var p=plan.pose.pos;var a=plan.pose.angles;
            int flags=0;
            if(plan.staticOutput){
                flags=1;
                if(!wire.Host){
                    if(!plan.visual || !plan.visual.activeInHierarchy)flags|=2;
                    if(plan.visual){
                        var t=plan.visual.transform;
                        p=t.position;a=t.eulerAngles;
                        if((t.localScale-Vector3.one).sqrMagnitude>.000001f)flags|=8;
                    }
                }
            }
            if(OwnedPreview(plan) && plan.ghost.activeInHierarchy)flags|=4;
            ulong hash=BuildingLedger.Mix(BuildingLedger.Pose(p.x,p.y,p.z,a.x,a.y,a.z),flags);
            if(key.recipe!=0)hash=BuildingLedger.Mix(hash,key.recipe);
            if(key.generation!=0)hash=BuildingLedger.Mix(hash,unchecked((int)key.generation));
            ledger.Add(key.id,key.asset,key.index,hash);
        }
    }
    partial void ClearBuildSites(){
        foreach(var plan in appliedSites.Values)if(plan.visual)Object.Destroy(plan.visual);
        siteRepairs.Clear();appliedSites.Clear();siteQueue.Clear();pendingByAnchor.Clear();queuedSites.Clear();sentSites.Clear();siteOverflow=false;
        craftGeneration=0;plainVisuals=0;
        corrections.Clear();pendingSites.Clear();pendingKeys.Clear();anchors.Clear();retrySitesAt=0;
    }
}
