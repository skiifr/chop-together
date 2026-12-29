// Offline fixture. Compiled instead of Plugin.cs. Never packaged in the plugin DLL.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Steamworks;
namespace UnityEngine {
    public class Object {
        public static Object[] scene;
        public static Object[] FindObjectsOfType(Type t){return scene.Where(t.IsInstanceOfType).ToArray();}
        public static Object FindObjectOfType(Type t){return FindObjectsOfType(t).FirstOrDefault();}
        public static implicit operator bool(Object o){return o!=null;}
    }
    public partial class Component:Object {
        public GameObject gameObject=new GameObject();
        public GameObject transform=new GameObject();
        public Component extra;
        public void GetComponents(Type type,List<Component> result){result.Clear();result.AddRange(GetComponents(type));}
        public Component[] GetComponents(Type type){return type.IsInstanceOfType(this)?new Component[]{this}:new Component[0];}
        public Component GetComponent(Type type){
            if(type.IsInstanceOfType(extra))return extra;
            // A build site root carries both its crafter and its site marker.
            var part=extra==null?null:extra.GetType().GetField("machine");
            var other=part==null?null:part.GetValue(extra) as Component;
            return type.IsInstanceOfType(other)?other:null;
        }
        public Component WorldObject {get{return this;}}
        public uint localKey=42;
        public int modelKey=8;
        public Component missionParent;
        public Component GetComponentInParent(Type t){return t!=null && t.IsInstanceOfType(missionParent)?missionParent:null;}
        public uint GetWorldObjectID(){return localKey;}
        public int GetAssetID(){return modelKey;}
    }
    public partial class GameObject {public Vector3 position;public bool shown=true;public void SetActive(bool on){shown=on;}}
    public struct Vector3 {
        public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
        public float sqrMagnitude{get{return 0;}}
        public static float Distance(Vector3 a,Vector3 b){
            float x=a.x-b.x,y=a.y-b.y,z=a.z-b.z;
            return (float)Math.Sqrt(x*x+y*y+z*z);
        }
        public float x,y,z;
    }
    public struct Quaternion{
        public Vector3 eulerAngles;
        public static Quaternion Euler(Vector3 v){return new Quaternion();}
    }
    public static class Time {public static float unscaledTime;}
}
namespace Service.Mission { public sealed class Mission:Component{} }
namespace WorldObjects.Useables {
    public sealed class Crafter:Component {
        public string CurrentRecipe{get;private set;}
        public void SetCurrentRecipe(string recipe){CurrentRecipe=recipe;}
        public bool HasAllIngredients(string recipe){return recipe=="available";}
    }
}
public partial class Plugin:Component {
    static Plugin self;
    Component player;
    bool compatible=true;
    ulong partnerId=76561197960265730UL;
#if !CT_FLOW
    static readonly string bagFile=Path.Combine(Path.GetTempPath(),"ChopBags-"+Guid.NewGuid().ToString("N")+".txt");
    string BagFile {get{return bagFile;}}
    partial void EarlierGuests(List<ulong> ids){ids.Add(absentGuest);}
#endif
    string status;
    Steam steam;
    Link link;
    Vector3 remote;
    bool FreshPose=true;
    bool Live {get{return Playing;}}
    class Log{public void LogWarning(object s){Console.WriteLine(s);}public void LogInfo(object s){Console.WriteLine(s);}}
    Log Logger=new Log();
    void Disconnect(){
#if CT_FLOW
        ResetLobby();
#endif
        StopWorld();link=null;
#if CT_FLOW
        if(steam!=null)steam.Close();
        steam=null;
#endif
    }
#if CT_FLOW
    void Fail(Exception e){Disconnect();openLobby=true;hidden=false;}
#else
    void Fail(Exception e){throw e;}
#endif
    void StartPlay(Link l){link=l;}
    void OpenSteam(){
#if CT_SOCKET
        steam=new Steam(testPipe);
#elif CT_FLOW
        partnerId=Configured();steam=new Steam(partnerId);
#else
        steam=new Steam(SteamUser.current==1?2UL:1UL);
#endif
    }
    int sceneMiss=0;
    void OpenScene(){}
    void CloseScene(){}
    void SceneTick(float now){}
    Component deferredObject,pickupObject,otherPickup;
    bool Despawning(Component part){return deferredObject && part==deferredObject;}
    bool missingStation;
    Component Lookup(uint id){return id==728?pickupObject:id==729?otherPickup:id==machine.localKey && !missingStation?machine:null;}
    int repairedBucket=-1;
    int movedSamples;bool holdingRoot;
    partial void PrepareProbe(float now){
        if(statePending || now<nextDigest)throw new Exception("Moved structures sampled without a due check");
        movedSamples++;
    }
    partial void HoldingRoot(ref bool holding){holding=holdingRoot;}
    int medals;
    partial void AchievementPacket(BinaryReader r){if(r.ReadInt32()==7)medals++;}
    void AddSceneHashes(BuildingLedger ledger){}
    void AddSiteHashes(BuildingLedger ledger){}
    void RepairSites(int bucket){}
    void RepairScene(int bucket){repairedBucket=bucket;}
    void ReadPing(BinaryReader r){}
    void ScenePacket(BinaryReader r){}
    void HostDrag(BinaryReader r){}
    bool HostDrop(BinaryReader r){return false;}
    bool HostTool(BinaryReader r){return false;}
    bool HostPlace(BinaryReader r){return false;}
    bool HostUse(BinaryReader r){return false;}
    void UseReply(bool ok){}
    // The solid part of a large site can be near while its pivot is far away.
    bool wallNearby;
    bool InReach(Component c){return wallNearby || Vector3.Distance(remote,c.transform.position)<=12;}
    uint NetworkId(Component c){return Id(c);}
    class BuildMarker:Component{public Machine crafter;public Storage inventory;}
    class SitePair:BuildMarker{public Machine machine;}
    Type siteCrafter=typeof(BuildMarker);
    partial void ObserveDepositCompletion(GameObject caller);
    const ulong absentGuest=76561197960265728UL+77;
    static int OldBagKey(ulong id){return -1-(int)(id-76561197960265728UL);}
    class Bag {
        public int throwAfter,rejectTransfer;
        public Action<int,int> changed;
        public int inventoryID;
        public Bag(int id=1){inventoryID=id;}
        public class Content { public int amount; }
        Dictionary<int,Content> content=new Dictionary<int,Content>(); Dictionary<int,Content> items {get{return content;}}
        public Dictionary<int,Content> GetContent(){return items;}
        public int GetAmount(int id){return items.ContainsKey(id)?items[id].amount:0;}
        int totalAmount; public int TotalAmount{get{return totalAmount;}private set{totalAmount=value;}}
        public void ChangeAmount(int id,int delta,bool sold){
            int n=GetAmount(id)+delta;
            if(n<0)throw new Exception("negative stock");
            if(n==0)items.Remove(id);else items[id]=new Content{amount=n};
            if(changed!=null)changed(id,delta);
            if(throwAfter==id){throwAfter=0;throw new InvalidOperationException("Injected listener failure");}
            totalAmount+=delta;
        }
        public bool TryToTransferAmount(int id,int n,Bag to){
            to.ChangeAmount(id,n,false);
            if(rejectTransfer==id){rejectTransfer=0;return false;}
            ChangeAmount(id,-n,false);return true;
        }
    }
    class Storage:Component {
        public bool isSpecialInventory;
        public Bag inventory=new Bag();
        public Storage inventoryService,serviceData;
        public Dictionary<int,Bag> inventories=new Dictionary<int,Bag>();
        public Dictionary<int,Bag> specialInventories=new Dictionary<int,Bag>();
        public Storage(){inventoryService=serviceData=this;}
    }
    class Player:Component {
        public Player worldObjectService,sessionDataService;
        public Player(){worldObjectService=sessionDataService=this;}
        public Task Save(string slot){
            string path=null;
            if(RouteSlot(slot,ref path))throw new Exception("host slot not redirected");
            File.WriteAllBytes(path,new byte[550123]);return Task.FromResult(true);
        }
    }
    class Menu:Component{}
    class Job {
        public class Ingredient:BuildCost{}
        public Ingredient[] input;
        public Ingredient[] output=new Ingredient[0];
        public int id=83;
        public int GetAssetID(){return id;}
    }
    class Recipes{
        public Job[] AllRecipes{get;set;}
        public bool unlocked=true;
        public Job GetRecipe(int id){
            if(!unlocked || id!=83)throw new Exception("Recipe not found");
            return new Job();
        }
        public bool IsRecipeUnlocked(Job recipe){return unlocked;}
    }
    class Machine:Component{
        public Recipes assetService=new Recipes();
        public void SetCurrentRecipe(Job job){CurrentRecipe=job;}
        public Recipes recipes=new Recipes{AllRecipes=new[]{new Job()}},recipeService=new Recipes();
        public Bag[] _inputInventories;
        public Bag[] InputInventories{get{return _inputInventories;}}
        public bool HasAllIngredients(Job recipe){return InputInventories.Sum(b=>b.GetAmount(444))>=2;}
        public int crafted;
        public bool Craft(Job recipe){
            if(!HasAllIngredients(recipe))return false;
            int left=2;
            foreach(var b in InputInventories){
                int n=Math.Min(left,b.GetAmount(444));left-=n;b.ChangeAmount(444,-n,false);
            }
            crafted++;return true;
        }
        public object CurrentRecipe{get;set;}
        public bool AutoCraft{get;set;}
        public float CurrentCraftTimer{get;set;}
    }
    class QueueItem {
        public int recipeAssetID=77;
        public int Amount{get;set;}
        public int MoveToNextQueueAfterCraftAmount{get;set;}
        public int MoveToNextQueueAfterCraftAmountCurrent{get;set;}
        public bool UnlimitedAmount{get;set;}
        public bool MoveToNextQueueAfterTrying{get;set;}
    }
    class Auto:Component{
        public void RemoveQueueEntry(QueueItem item){RecipeQueue.Remove(item);}
        public void CreateQueueEntry(Job job,int amount,bool unlimited,int skip,bool onFail){
            RecipeQueue.Add(new QueueItem{recipeAssetID=job.GetAssetID(),Amount=amount});
        }
        public List<QueueItem> RecipeQueue{get;set;}
        public object CurrentRecipeQueueEntry{get{return RecipeQueue[0];}}
    }
    Storage bag=new Storage{isSpecialInventory=true},box=new Storage();
    Bag wallet=new Bag();
    Auto auto=new Auto{RecipeQueue=new List<QueueItem>{new QueueItem()}};
    Machine machine=new Machine();
    bool isHost,boardAssembly;
    Plugin(bool host){
        isHost=host;
        inventoryType=typeof(Storage);menuType=typeof(Menu);crafterType=typeof(Machine);autoType=typeof(Auto);
        bag.specialInventories[0]=wallet;bag.specialInventories[1]=bag.inventory;
        machine.extra=auto;
        if(host){player=new Player{extra=bag};inWorld=true;}
        Select();
#if !CT_FLOW
        BeginWorld(host);
#endif
    }
    void Select(){
        self=this;SteamUser.current=isHost?1UL:2UL;
        UnityEngine.Object.scene=new Component[]{bag,box,machine,new Menu()};
    }
    void Tick(){Select();WorldTick(Time.unscaledTime);}
    static void Assert(bool ok,string what){if(!ok)throw new Exception(what);Console.WriteLine("PASS "+what);}
    // Exercise a fresh instance against a copy of the inventory service data.
    // This validates save ownership and IDs without executing the game's serializer.
    byte[] SaveInventoryFixture(){
        using(var stream=new MemoryStream())
        using(var w=new BinaryWriter(stream)){
            WriteBin(w,bag.inventory);
            w.Write(bag.inventories.Count);
            foreach(var pair in bag.inventories){
                w.Write(pair.Key);w.Write(pair.Value.inventoryID);WriteBin(w,pair.Value);
            }
            return stream.ToArray();
        }
    }
    void LoadInventoryFixture(byte[] source){
        using(var r=new BinaryReader(new MemoryStream(source))){
            UpdateBin(bag.inventory,Rules.Items(r));
            for(int i=r.ReadInt32();i>0;i--){
                int key=r.ReadInt32();var stock=new Bag(r.ReadInt32());
                UpdateBin(stock,Rules.Items(r));bag.inventories.Add(key,stock);
            }
        }
    }
    class Parts{
        public int ItemID{get{return 444;}}
    }
    class Check{
        public Parts item=new Parts();
        public int currentCount=0,count=2,checkFor=0,inventoryType=1,amount=-2;
        public Bag inventory;
        public List<Bag> inventories=new List<Bag>();
        public Check saveData;public Check(){saveData=this;}
    }
    class TestCollectable:Component { public int ItemID{get{return modelKey==8?444:modelKey;}} }
    void BoardPickTests(){
        var prior=UnityEngine.Object.scene;var previousRemote=remote;
        var pos=new Vector3(337,102,316);
        var part=new TestCollectable{localKey=728};
        part.transform.position=pos;remote=pos;
        pickupObject=new Component{extra=part};
        UnityEngine.Object.scene=new Component[]{part};
        const uint key=uint.MaxValue-1;
        Func<uint,Vector3,bool,Component> resolve=(id,spot,host)=>{
            using(var s=new MemoryStream())using(var w=new BinaryWriter(s)){
                w.Write(part.ItemID);w.Write(id);WritePosition(w,spot);s.Position=0;
                return FindPick(new BinaryReader(s),host);
            }
        };
        boardAssembly=true;
        foreach(int asset in new[]{106836953,-775971571,600270922,-41646836,421825172}){
            part.modelKey=pickupObject.modelKey=asset;
            Assert(resolve(key,new Vector3(337.1f,102,316),true)==part && resolve(key,pos,false)==part,
                "board pickup and removal resolve across different native IDs for "+asset);
        }
        Assert(PickupKey(part,part.ItemID,pos)==key,"quest part uses a shared pickup key");
        manualDrops.Add(part);
        Assert(PickupKey(part,part.ItemID,pos)==728 && !resolve(key,pos,true),"manual drops retain their own identity at the rock");
        manualDrops.Remove(part);
        var other=new TestCollectable{localKey=729,modelKey=part.modelKey};
        other.transform.position=pos;otherPickup=new Component{extra=other,modelKey=part.modelKey};
        UnityEngine.Object.scene=new Component[]{part,other};
        Assert(!resolve(key,pos,true),"two matching quest parts at one spot are ambiguous");
        UnityEngine.Object.scene=new Component[]{part};otherPickup=null;
        consumed.Add(part);
        Assert(!resolve(key,pos,true),"board pickup cannot replay an already collected part");
        consumed.Clear();deferredObject=pickupObject;
        Assert(!resolve(key,pos,true),"pending destruction blocks board pickup");
        deferredObject=null;
        Assert(!resolve(key,new Vector3(338,102,316),true),"board pickup must match the reported spot");
        remote=new Vector3(337,102,325);
        Assert(!resolve(key,pos,true),"board pickup still requires player proximity");
        remote=pos;
        part.modelKey=pickupObject.modelKey=333;
        Assert(!resolve(key,pos,true),"ordinary items cannot use the shared board pickup key");
        part.modelKey=pickupObject.modelKey=421825172;
        part.transform.position=remote=new Vector3();
        Assert(!resolve(key,remote,true),"unrelated straw away from the rock is excluded");
        part.transform.position=remote=pos;
        boardAssembly=false;
        Assert(!resolve(key,pos,true) && resolve(728,pos,true)==part,"normal pickup identity outside the board objective");
        UnityEngine.Object.scene=prior;pickupObject=null;remote=previousRemote;
    }
    void BenchTests(){
        var priorType=collectType;collectType=typeof(TestCollectable);
        BoardPickTests();
        pickupObject=new Component{extra=new TestCollectable()};
        using(var mem=new MemoryStream())using(var w=new BinaryWriter(mem)){
            w.Write(444);w.Write(728u);WritePosition(w,new Vector3());mem.Position=0;
            var r=new BinaryReader(mem);
            Assert(FindPick(r,true)==pickupObject.extra,"live pickup resolves before destruction");
            consumed.Add(pickupObject.extra);mem.Position=0;
            Assert(!FindPick(r,true),"second claim on consumed pickup rejected");
            consumed.Remove(pickupObject.extra);
            deferredObject=pickupObject;mem.Position=0;
            Assert(!FindPick(r,true),"pending pickup despawn rejects guest claim");
            deferredObject=null;pickupObject=null;
        }
        collectType=priorType;
        var guest=(Bag)pouch;
        var host=bag.inventory;
        var station=box.inventory;
        guest.ChangeAmount(444,1,false);
        var check=new Check{inventory=host};check.inventories.Add(host);
        pick=new Pick{Returned=true,Item=444};
        int inc=1;
        Assert(MissionPickup(check,444,ref inc,false) && inc==1,"manual Electronic Parts pickup counts once");
        check.currentCount=1;
        Assert(!MissionPickup(check,444,ref inc,false),"same part cannot be re-dropped for extra credit");
        pick=null;
        int n=0;TeamCount(check,ref n);
        Assert(n==1,"guest stock contributes to player item goals");
        check.inventories.Clear();check.inventories.Add(station);
        n=0;TeamCount(check,ref n);Assert(n==0,"storage-only mission ignores player bags");
        host.ChangeAmount(444,1,false);
        host.throwAfter=444;
        Assert(!MissionCost(check) && host.GetAmount(444)==1 && guest.GetAmount(444)==1,
               "mission listener failure after both debits restores each player");
        check.amount=-3;
        Assert(!MissionCost(check) && host.GetAmount(444)==1 && guest.GetAmount(444)==1,
               "insufficient joint hand-in cannot spend partial private stock");
        check.amount=-2;
        Assert(!MissionCost(check) && host.GetAmount(444)+guest.GetAmount(444)==0,"joint mission hand-in spends the exact cost");
        var original=new[]{station,host};
        machine._inputInventories=original;
        host.ChangeAmount(444,4,false);
        Func<int,int,bool> craft=(id,epoch)=>{
            using(var mem=new MemoryStream())using(var w=new BinaryWriter(mem)){
                w.Write(42u);w.Write(8);w.Write(id);if(epoch>=0)w.Write(epoch);
                mem.Position=0;return HostCraft(new BinaryReader(mem));
            }
        };
        Assert(!craft(83,bagEpoch) && host.GetAmount(444)==4,"guest cannot spend private host ingredients");
        guest.ChangeAmount(444,1,false);station.ChangeAmount(444,1,false);
        Assert(!craft(83,bagEpoch+1) && !craft(82,bagEpoch),"stale bag epoch and foreign recipe rejected");
        machine.recipeService.unlocked=false;Assert(!craft(83,bagEpoch),"locked bench recipe refused");
        machine.recipeService.unlocked=true;
        deferredObject=machine;
        Assert(!craft(83,bagEpoch) && machine.crafted==0 && guest.GetAmount(444)==1 && station.GetAmount(444)==1,
               "pending station despawn rejects craft before debiting inputs");
        deferredObject=null;
        Assert(BuildingSync && !craft(83,-1),"negotiated workbench rejects omitted bag epoch");
        missingStation=true;
        Assert(!craft(83,bagEpoch),"cached station cannot spend after its registry owner disappears");
        missingStation=false;
        box.inventory=new Bag();
        Assert(!craft(83,bagEpoch) && guest.GetAmount(444)==1 && station.GetAmount(444)==1,"detached craft input rejected without deductions");
        box.inventory=station;
        using(var bad=new MemoryStream())using(var w=new BinaryWriter(bad)){
            w.Write(42u);w.Write(8);w.Write(83);w.Write(bagEpoch);w.Write(0);
            bad.Position=0;Assert(!HostCraft(new BinaryReader(bad)),"workbench request rejects trailing bytes");
        }
        BuildingSync=false;
        Assert(craft(83,-1) && machine.CurrentRecipe==null && machine.crafted==1,"0.4.1 guest crafts preview recipe without a host selection");
        BuildingSync=true;
        Assert(host.GetAmount(444)==4 && guest.GetAmount(444)==0 && station.GetAmount(444)==0 && machine.InputInventories==original,"native craft debits guest and station then restores inputs");
        Assert(!craft(83,bagEpoch) && machine.crafted==1,"no duplicate PC without another set of parts");
        guest.ChangeAmount(444,2,false);
        Assert(craft(83,bagEpoch) && machine.crafted==2,"0.4.2 private bag craft");
        int prior=guest.TotalAmount;
        guest.ChangeAmount(444,2,false);guest.throwAfter=444;
        bool threw=false;
        try{craft(83,bagEpoch);}catch(Exception e){threw=e.GetBaseException().Message=="Injected listener failure";}
        Assert(threw && guest.GetAmount(444)==0 && guest.TotalAmount==prior && machine.InputInventories==original,
            "craft listener failure repairs aggregate and restores native inputs");
        host.ChangeAmount(444,-4,false);
    }
    class StorageItem { public int id=44;public int ItemID{get{return id;}} }
    class BuildCost { public StorageItem item; public int amount; }
    class BuildRow:Component {
        public Machine crafter;
        public BuildCost Ingredient{get;set;}
        public Bag source;
        public void Setup(BuildCost item,object click,Machine machine,Bag bag){source=bag;}
    }
    class StorageRow {
        public StorageItem ItemPrefab{get;set;}
        public Bag Inventory{get;set;}
    }
    class Title:Component {public string text{get;set;}}
    class StorageWindow:Component {
        public StorageWindow data;
        public Storage sourceInventory,targetInventory;
        public Title targetName=new Title{text="Chester"};
        public bool allow=true;
        public BuildCost[] buildCosts;
        public List<BuildRow> ingredients=new List<BuildRow>();
        public Component buildButton=new Component(),missingResources=new Component();
        public bool CanMoveToTargetInventory(StorageItem item){return allow;}
    }
    class Picker {
        public Bag sourceInventory,targetInventory;
        public StorageItem itemPrefab;
        public Title inputField=new Title{text="2"};
        public bool closed,stuck;
        public void Hide(){if(stuck)throw new InvalidOperationException("window");closed=true;}
    }
    static void StorageTests(Plugin h,Plugin g,Action step){
        var bag=g.bag.inventory;var chest=g.box.inventory;
        var ui=new StorageWindow{sourceInventory=g.bag,targetInventory=g.box};ui.data=ui;
        var item=new StorageItem();
        var row=new StorageRow{Inventory=bag,ItemPrefab=item};
        var picker=new Picker{sourceInventory=chest,targetInventory=bag,itemPrefab=item};
        Action pump=()=>{for(int i=0;i<10;i++)step();};
        g.Select();StorageOpened(ui);
        h.box.inventory.throwAfter=44;
        g.AskMove(bag,chest,44,3);pump();
        Assert(g.note=="Move rejected" && h.box.inventory.GetAmount(44)==0 && h.box.inventory.TotalAmount==0 &&
            ((Bag)h.pouch).TotalAmount==6 && bag.GetAmount(44)==6 && chest.TotalAmount==0 && !h.movingItems,
            "storage callback failure revokes destination credit and synchronizes both inventories");
        Assert(!MoveHalf(ui,row) && bag.GetAmount(44)==6 && chest.TotalAmount==0,"half deposit waits for host without speculative writes");EndMove();
        pump();
        Assert(chest.TotalAmount==3 && bag.TotalAmount==3 && h.box.inventory.TotalAmount==3,"guest half deposit visible on both PCs");
        Assert(OpenStack(ui,chest,bag,item),"multi-item stack retains native quantity picker");EndMove();
        Assert(!ConfirmStack(picker) && picker.closed,"native quantity accepted exactly once");EndMove();
        pump();
        Assert(bag.TotalAmount==5 && chest.TotalAmount==1 && h.box.inventory.TotalAmount==1,"picked quantity withdraws from same chest");
        Assert(!OpenStack(ui,chest,bag,item),"single item bypasses slider");EndMove();pump();
        Assert(bag.TotalAmount==6 && chest.TotalAmount==0 && h.box.inventory.TotalAmount==0,"single-item withdrawal");
        // The guest takes the last ones while the host still chooses an amount.
        h.Select();
        var hostPicker=new Picker{sourceInventory=h.box.inventory,targetInventory=h.bag.inventory,itemPrefab=item};
        Assert(!ConfirmStack(hostPicker) && hostPicker.closed && h.move==null,"host cannot take an item that is already gone");
        hostPicker.stuck=true;
        Assert(!ConfirmStack(hostPicker) && h.move==null,"nor when the window fails to close");hostPicker.stuck=false;
        h.box.inventory.ChangeAmount(44,1,false);hostPicker.closed=false;
        Assert(ConfirmStack(hostPicker) && !hostPicker.closed,"host keeps the native transfer while stock remains");EndMove();
        h.box.inventory.ChangeAmount(44,-1,false);g.Select();
        g.bins[42].Token=0;
        Assert(!MoveWhole(ui,row) && g.pendingMove!=null && ui.targetName.text.Contains("Waiting"),"wait for fresh host token on both-stack UI");EndMove();
        StorageClosed(ui);
        Assert(g.pendingMove==null && ui.targetName.text=="Chester","closing chest cancels unsent move and restores title");
        StorageOpened(ui);
        g.keys.Remove(chest);
        Assert(!MoveWhole(ui,row) && g.pendingMove!=null,"reindex a newly opened chest");EndMove();
        h.bins[42].Dirty=true;h.nextState=0;pump();
        Assert(g.pendingMove==null && bag.TotalAmount==0 && chest.TotalAmount==6 && h.box.inventory.TotalAmount==6 && ui.targetName.text=="Chester","queued stack sent after sync with no double debit");
        row.Inventory=chest;
        h.box.transform.position=new Vector3(220,0,0);
        MoveWhole(ui,row);EndMove();pump();
        Assert(bag.TotalAmount==0 && h.box.inventory.TotalAmount==6 && g.note=="Move rejected","a container out of reach gives nothing");
        h.wallNearby=true;
        Assert(!MoveWhole(ui,row),"withdraw all");EndMove();pump();
        Assert(bag.TotalAmount==6,"a wide container works at its nearest solid part");
        h.wallNearby=false;h.box.transform.position=new Vector3();
        Assert(bag.TotalAmount==6 && chest.TotalAmount==0 && h.box.inventory.TotalAmount==0,"backpack and host chest reconciled");
        row.Inventory=bag;ui.allow=false;
        Assert(!MoveWhole(ui,row) && g.note=="Item restricted","native sell restrictions retained");EndMove();ui.allow=true;
        g.bins[42].Token=0;
        MoveWhole(ui,row);EndMove();g.StorageTick(Time.unscaledTime+5);
        Assert(g.pendingMove==null && g.note.Contains("timed out"),"timeout never retries a stale move");
        MoveWhole(ui,row);EndMove();g.bins[42].Owner=new Storage();
        g.ResumeMove();
        Assert(g.pendingMove==null && g.note.Contains("replaced"),"replacement cannot inherit a queued move");
        g.bins[42].Owner=g.box;
        h.bins[42].Dirty=true;h.nextState=0;pump();
        Assert(g.bins[42].Token!=0 && h.box.inventory.TotalAmount==0 && bag.TotalAmount==6 && h.bag.inventory.TotalAmount==6,"no duplicates, host personal bag untouched");
        int token=g.bins[42].Token,pack=g.bins[-2].Token;
        g.bins[-2].Token=0;
        MoveWhole(ui,row);EndMove();
        Assert(g.pendingMove!=null,"wait on unknown backpack token");
        g.bins[-2].Token=pack;g.bins[42].Token=token+1;g.ResumeMove();
        Assert(g.pendingMove==null && g.note.Contains("replaced"),"pending deposit cannot follow a changed host chest token");
        g.bins[42].Token=token;
        StorageClosed(ui);
        g.indexDirty=false;g.reindexAt=Time.unscaledTime+60;
        g.box.inventory=new Bag();h.box.inventory.ChangeAmount(50,1,false);
        h.bins[42].Dirty=true;h.nextState=0;pump();
        Assert(chest.TotalAmount==0 && g.box.inventory.GetAmount(50)==1 && g.bins[42].Token==token,"snapshot targets replacement bag before periodic scan");
        h.indexDirty=false;h.reindexAt=Time.unscaledTime+60;
        h.box.inventory=new Bag();h.bins[42].Dirty=true;h.nextState=0;pump();
        Assert(g.box.inventory.TotalAmount==0 && g.bins[42].Token!=token && h.bins[42].Token==g.bins[42].Token,"outgoing replacement snapshot refreshes host token and contents");
        h.indexDirty=true;h.Select();h.Index();g.Select();
        Assert(!h.bins[42].Dirty,"periodic scans retain unchanged storage delta state");
    }
    // The host stands at a site that is short of one 101 and two 102.
    // The guest holds four and two of them.
    static void GiveTests(Plugin h,Plugin g,Action pump){
        var pack=h.bag.inventory;var pouch=(Bag)h.pouch;
        Func<string> stock=()=>pack.GetAmount(101)+"/"+pouch.GetAmount(101)+","+pack.GetAmount(102)+"/"+pouch.GetAmount(102);
        string before=stock();
        h.Select();
        Assert(!h.ApplyTrade(false,TradeCmd.Give,0,0,new TradeLine(101,2,4)) && stock()==before,"nobody can hand over more than was asked for");
        pouch.ChangeAmount(103,5,false);
        Assert(!h.ApplyTrade(false,TradeCmd.Give,0,0,new TradeLine(103,1,5)) && stock()==before,"items nobody asked for need a normal trade");
        pouch.ChangeAmount(103,-5,false);
        Assert(!h.ApplyTrade(true,TradeCmd.Give,0,0,new TradeLine(101,1,3)) && stock()==before,"a hand-over needs a request from the other side");
        Assert(!h.ApplyTrade(false,TradeCmd.Give,0,0,new TradeLine(101,1,3)) &&
            !h.ApplyTrade(false,TradeCmd.Give,0,0,new TradeLine(101,1,4),new TradeLine(101,1,4)) &&
            !h.ApplyTrade(false,TradeCmd.Give,0,0) && stock()==before,"stale, repeated and empty hand-overs are refused");
        g.Select();
        var lines=g.HelpGift().ToArray();
        var savedPose=h.remote;
        h.remote=new Vector3(h.player.transform.position.x+GiveReach+1,0,0);
        g.TradeCommand(TradeCmd.Give,lines);pump();
        Assert(stock()==before && g.note.Contains("rejected"),"the host refuses a hand-over from far away");
        h.remote=savedPose;
        h.Select();pack.throwAfter=102;
        Assert(!h.ApplyTrade(false,TradeCmd.Give,0,0,lines) && stock()==before && !h.movingItems,"a failed hand-over returns the first material too");
        // A deal over the same stock shrinks with the gift.
        h.ApplyTrade(false,TradeCmd.Offer,0,0,new TradeLine(101,4,4));
        h.ApplyTrade(false,TradeCmd.Accept,h.offer.id,h.offer.rev);
        g.Select();g.TradeCommand(TradeCmd.Give,lines);pump();
        Assert(stock()=="4/3,2/0","a hand-over needs no confirmation and moves both materials");
        Assert(h.offer!=null && h.offer.guest[101]==3 && !h.offer.guestReady,"an open deal shrinks when its stock is given away");
        Assert(h.commerceNotice=="Your partner gave you materials" && g.helpSite==0,"the receiver is told and the request closes");
        g.Select();g.TradeCommand(TradeCmd.Give,lines);pump();
        Assert(stock()=="4/3,2/0","repeating the same hand-over does nothing");
        // Put everything back and let the request open again.
        h.Select();h.offer=null;
        pack.ChangeAmount(101,-1,false);pouch.ChangeAmount(101,1,false);pack.ChangeAmount(102,-2,false);pouch.ChangeAmount(102,2,false);
        h.askSite=h.box;h.askUntil=Time.unscaledTime+HelpLife;h.askAt=0;h.nextState=0;
        pump();
        Assert(stock()==before && g.helpSite==42 && g.HelpGift().Count==2,"the request returns when materials are missing again");
    }
    // Neither bag covers the site alone. Pouch 101:4 and 102:2, cost 4 and 2.
    static void PartBuildTests(Plugin h,Plugin g,StorageWindow ui,Action pump){
        var pouch=(Bag)h.pouch;var pack=h.bag.inventory;var site=h.box.inventory;
        bool result=true;
        var mine=new StorageWindow{sourceInventory=h.bag,targetInventory=h.box,buildCosts=ui.buildCosts};mine.data=mine;
        h.box.extra=new SitePair{crafter=h.machine,inventory=h.box,machine=h.machine};
        g.box.extra=new SitePair{crafter=g.machine,inventory=g.box,machine=g.machine};
        g.machine.recipes.AllRecipes[0].input=h.machine.recipes.AllRecipes[0].input;
        g.machine.CurrentRecipe=g.machine.recipes.AllRecipes[0];g.box.gameObject=g.machine.gameObject;
        pack.ChangeAmount(101,4,false);pack.ChangeAmount(102,2,false);
        h.Select();Assert(BuildDeposit(mine,ref result),"a host bag that covers the site keeps the native build button");
        pack.ChangeAmount(102,-2,false);pack.ChangeAmount(101,-1,false);
        mine.buildButton.gameObject.shown=false;mine.missingResources.gameObject.shown=true;
        RefreshBuildRows(mine);
        Assert(mine.buildButton.gameObject.shown && !mine.missingResources.gameObject.shown,"a bag with some of the materials can still press Build");
        pump();
        Assert(g.helpSite==42 && g.helpShort.Count==2 && g.helpShort[101]==1 && g.helpShort[102]==2,"the partner learns what the host's own bag cannot cover");
        GiveTests(h,g,pump);
        g.Select();
        var gift=g.HelpGift();
        Assert(gift.Count==2 && gift[0].item==101 && gift[0].count==1 && gift[0].seen==4 && gift[1].count==2,"the gift holds only what is short, not the whole stack");
        h.Select();
        int before=pack.GetAmount(101)+pouch.GetAmount(101)+site.GetAmount(101);
        Assert(!BuildDeposit(mine,ref result) && result && site.GetAmount(101)==3 && pack.GetAmount(101)==0 && site.GetAmount(102)==0,"host adds a partial payment");
        Assert(before==pack.GetAmount(101)+pouch.GetAmount(101)+site.GetAmount(101) && pack.TotalAmount==h.bag.inventory.GetContent().Values.Sum(x=>x.amount),"a partial payment moves stock without creating any");
        Assert(!BuildDeposit(mine,ref result) && !result && site.TotalAmount==3,"an empty bag adds nothing on a second press");
        mine.buildButton.gameObject.shown=false;mine.missingResources.gameObject.shown=true;
        RefreshBuildRows(mine);
        Assert(!mine.buildButton.gameObject.shown && mine.missingResources.gameObject.shown,"nothing to add keeps the native missing label");
        pump();
        Assert(g.box.inventory.GetAmount(101)==3 && g.helpSite==42,"the guest sees the half paid site and the request stays open");
        // Dragging one stack into the site is a deposit capped at the cost.
        g.Select();g.AskMove(g.bag.inventory,g.box.inventory,101,4);pump();
        Assert(site.GetAmount(101)==4 && pouch.GetAmount(101)==3 && g.note.Contains("accepted"),"a stack dragged into a site pays only what is missing");
        g.Select();g.AskMove(g.bag.inventory,g.box.inventory,101,1);
        Assert(g.note.Contains("already supplied") && !g.depositPending,"a full material line refuses more");
        g.AskMove(g.bag.inventory,g.box.inventory,44,1);
        Assert(g.note=="Not needed here" && !g.depositPending,"unrelated items stay out of the site");
        pack.ChangeAmount(102,2,false);h.nextState=0;
        for(int i=0;i<3;i++)pump();
        Assert(g.helpSite==0 && g.HelpGift().Count==0,"the request closes once the host can finish alone");
        // A listener failure in the middle of a partial host payment.
        site.ChangeAmount(101,-4,false);pouch.ChangeAmount(101,1,false);pack.ChangeAmount(101,3,false);
        site.throwAfter=102;
        h.Select();
        Assert(!BuildDeposit(mine,ref result) && !result && site.TotalAmount==0 && pack.GetAmount(101)==3 && pack.GetAmount(102)==2 && !h.movingItems,
            "a failed partial payment restores both materials");
        // The guest asks the host in the same way, and a vanished site ends it.
        g.Select();
        var theirs=new StorageWindow{sourceInventory=g.bag,targetInventory=g.box,buildCosts=ui.buildCosts};theirs.data=theirs;
        pouch.ChangeAmount(102,-1,false);h.nextState=0;pump();
        g.Select();RefreshBuildRows(theirs);pump();
        Assert(h.helpSite==42 && h.helpShort.Count==1 && h.helpShort[102]==1 && h.HelpGift().Count==1,"a guest request reaches the host");
        h.Select();var help=h.HelpGift().ToArray();int seq=h.giftSeq,own=pack.GetAmount(102);
        g.commerceNotice=null;
        Assert(h.ApplyTrade(true,TradeCmd.Give,0,0,help) && h.giftSeq==seq+1 && pouch.GetAmount(102)==2 && pack.GetAmount(102)==own-1,"the host can hand over to the guest as well");
        pump();
        Assert(g.commerceNotice=="Your partner gave you materials" && g.bag.inventory.GetAmount(102)==2 && h.helpSite==0,"the guest hears about it with the new stock");
        g.commerceNotice=null;pump();
        Assert(g.commerceNotice==null,"one hand-over is announced once");
        h.Select();pouch.ChangeAmount(102,-1,false);pack.ChangeAmount(102,1,false);
        g.askSite=g.box;g.askUntil=Time.unscaledTime+HelpLife;g.askAt=0;h.nextState=0;pump();
        Assert(h.helpSite==42,"the guest request opens again");
        g.deferredObject=g.box;for(int i=0;i<3;i++)pump();
        Assert(h.helpSite==0,"a site that is going away withdraws the request");
        g.deferredObject=null;g.ResetHelp();h.ResetHelp();
        pouch.ChangeAmount(102,1,false);pack.ChangeAmount(101,-3,false);pack.ChangeAmount(102,-2,false);
        g.machine.CurrentRecipe=null;g.box.extra=null;
        h.box.extra=new BuildMarker{crafter=h.machine,inventory=h.box};
        h.nextState=0;pump();
        Assert(pouch.GetAmount(101)==4 && pouch.GetAmount(102)==2 && site.TotalAmount==0,"shared building checks conserve every item");
    }
    static void SwapTests(Plugin h){
        var pack=h.bag.inventory;var pouch=(Bag)h.pouch;
        h.Select();h.offer=null;
        pack.ChangeAmount(201,5,false);pack.ChangeAmount(202,2,false);pouch.ChangeAmount(203,7,false);
        Func<string> stock=()=>string.Join(",",new[]{201,202,203}.Select(i=>pack.GetAmount(i)+"/"+pouch.GetAmount(i)));
        Assert(!h.ApplyTrade(true,TradeCmd.Offer,0,0,new TradeLine(201,3,4)) && h.offer==null,"stale stock cannot open a trade");
        Assert(!h.ApplyTrade(true,TradeCmd.Offer,0,0,new TradeLine(201,1,5),new TradeLine(201,2,5)) && h.offer==null,"a repeated line is refused whole");
        Assert(h.ApplyTrade(true,TradeCmd.Offer,0,0,new TradeLine(201,3,5),new TradeLine(202,1,2)),"one offer holds several items");
        int id=h.offer.id,rev=h.offer.rev;
        Assert(h.ApplyTrade(true,TradeCmd.Accept,id,rev) && h.offer.hostReady && stock()=="5/0,2/0,0/7","accepting alone moves nothing");
        Assert(h.ApplyTrade(false,TradeCmd.Offer,id,rev,new TradeLine(203,4,7)) && !h.offer.hostReady,"a counter offer withdraws the first acceptance");
        Assert(!h.ApplyTrade(false,TradeCmd.Accept,id,rev) && !h.offer.guestReady,"old terms cannot be accepted");
        rev=h.offer.rev;
        h.ApplyTrade(false,TradeCmd.Accept,id,rev);
        pack.ChangeAmount(201,-3,false);
        Assert(!h.ApplyTrade(true,TradeCmd.Accept,id,rev) && h.offer.host[201]==2 && !h.offer.guestReady && stock()=="2/0,2/0,0/7",
            "spent stock shrinks the deal and needs both players again");
        rev=h.offer.rev;
        pack.ChangeAmount(201,3,false);
        Assert(h.ApplyTrade(true,TradeCmd.Accept,id,rev),"picking up more does not disturb the deal");
        pack.throwAfter=203;
        Assert(!h.ApplyTrade(false,TradeCmd.Accept,id,rev) && h.offer==null && stock()=="5/0,2/0,0/7" && !h.movingItems &&
            pack.TotalAmount==pack.GetContent().Values.Sum(x=>x.amount) && pouch.TotalAmount==pouch.GetContent().Values.Sum(x=>x.amount),
            "a failure on the last line returns every earlier line");
        h.ApplyTrade(true,TradeCmd.Offer,0,0,new TradeLine(201,3,5),new TradeLine(202,2,2));
        id=h.offer.id;h.ApplyTrade(false,TradeCmd.Offer,id,0,new TradeLine(203,4,7));
        rev=h.offer.rev;h.ApplyTrade(false,TradeCmd.Accept,id,rev);
        // At 40.001 seconds a float deadline can yield 90.000008 seconds left.
        float originalTime=Time.unscaledTime,originalExpiry=h.offer.until;
        Time.unscaledTime=40.001f;
        h.offer.until=Time.unscaledTime+OfferLife;
        using(var fresh=new MemoryStream()){
            h.WriteTrade(new BinaryWriter(fresh));fresh.Position=6;
            var first=ReadOffer(new BinaryReader(fresh));
            Assert(first.id==id && first.until==h.offer.until,"a fresh trade survives float rounding at the lifetime boundary");
        }
        Time.unscaledTime=originalTime;h.offer.until=originalExpiry;
        // The wire carries exactly what both players accepted.
        using(var stream=new MemoryStream()){
            var w=new BinaryWriter(stream);h.WriteTrade(w);w.Flush();stream.Position=6;
            var copy=ReadOffer(new BinaryReader(stream));
            Assert(copy.id==id && copy.rev==rev && copy.guestReady && !copy.hostReady && copy.host.Count==2 && copy.guest[203]==4 && stream.Position==stream.Length,"both sides survive the wire");
        }
        Assert(h.ApplyTrade(true,TradeCmd.Accept,id,rev) && h.offer==null && stock()=="2/3,0/2,4/3","both sides swap at once");
        Assert(!h.ApplyTrade(true,TradeCmd.Accept,id,rev) && stock()=="2/3,0/2,4/3","a repeated acceptance cannot swap twice");
        h.ApplyTrade(true,TradeCmd.Offer,0,0,new TradeLine(201,2,2));id=h.offer.id;
        h.ApplyTrade(false,TradeCmd.Offer,id,0,new TradeLine(201,3,3));rev=h.offer.rev;
        h.ApplyTrade(true,TradeCmd.Accept,id,rev);
        Assert(h.ApplyTrade(false,TradeCmd.Accept,id,rev) && stock()=="3/2,0/2,4/3","the same item on both sides nets out");
        h.ApplyTrade(true,TradeCmd.Offer,0,0,new TradeLine(201,1,3));id=h.offer.id;
        Assert(h.ApplyTrade(true,TradeCmd.Offer,id,0,new TradeLine(201,0,3)) && h.offer==null,"taking out the last line closes the trade");
        for(int i=300;i<309;i++)pack.ChangeAmount(i,1,false);
        h.ApplyTrade(true,TradeCmd.Offer,0,0,Enumerable.Range(300,8).Select(i=>new TradeLine(i,1,1)).ToArray());
        Assert(h.offer.host.Count==8 && !h.ApplyTrade(true,TradeCmd.Offer,h.offer.id,0,new TradeLine(308,1,1)) && h.offer.host.Count==8,"a side holds at most eight items");
        h.ApplyTrade(true,TradeCmd.Cancel,h.offer.id,0);
        for(int i=300;i<309;i++)pack.ChangeAmount(i,-1,false);
        foreach(int i in new[]{201,202,203}){pack.ChangeAmount(i,-pack.GetAmount(i),false);if(pouch.GetAmount(i)>0)pouch.ChangeAmount(i,-pouch.GetAmount(i),false);}
        // Random bargaining. Totals never move and nobody goes negative.
        var rng=new Random(4105);int swaps=0;
        pack.ChangeAmount(201,20,false);pouch.ChangeAmount(202,20,false);pack.ChangeAmount(203,9,false);pouch.ChangeAmount(203,9,false);
        for(int n=0;n<4000;n++){
            bool side=rng.Next(2)==0;var own=side?pack:pouch;
            int item=201+rng.Next(3),have=own.GetAmount(item);
            int token=h.offer==null?0:h.offer.id,r=h.offer==null?0:h.offer.rev-(rng.Next(6)==0?1:0);
            string prior=stock();bool open=h.offer!=null;
            int roll=rng.Next(10);
            if(roll<4)h.ApplyTrade(side,TradeCmd.Offer,token,r,new TradeLine(item,rng.Next(have+2),have));
            else if(roll<9)h.ApplyTrade(side,TradeCmd.Accept,token,r);
            else h.ApplyTrade(side,TradeCmd.Cancel,token,r);
            if(prior!=stock()){swaps++;if(!open || h.offer!=null || roll<4 || roll>8)throw new Exception("Stock moved without a completed deal");}
            if(pack.GetAmount(201)+pouch.GetAmount(201)!=20 || pack.GetAmount(202)+pouch.GetAmount(202)!=20 || pack.GetAmount(203)+pouch.GetAmount(203)!=18)
                throw new Exception("Trade changed the totals at "+n);
        }
        Assert(swaps>50,"4000 random trade steps keep every total, with "+swaps+" completed swaps");
        h.offer=null;
        foreach(int i in new[]{201,202,203}){pack.ChangeAmount(i,-pack.GetAmount(i),false);pouch.ChangeAmount(i,-pouch.GetAmount(i),false);}
    }
    static void BuildTests(Plugin h,Plugin g,Action step){
        Action pump=()=>{for(int i=0;i<10;i++)step();};
        var pouch=(Bag)h.pouch;
        pouch.ChangeAmount(101,4,false);pouch.ChangeAmount(102,2,false);
        h.nextState=0;pump();
        var ui=new StorageWindow{sourceInventory=g.bag,targetInventory=g.box};ui.data=ui;
        ui.buildCosts=new[]{
            new BuildCost{item=new StorageItem{id=101},amount=4},
            new BuildCost{item=new StorageItem{id=102},amount=2}
        };
        h.box.extra=new BuildMarker{crafter=h.machine,inventory=h.box};
        h.box.gameObject=h.machine.gameObject;
        h.machine._inputInventories=new[]{h.box.inventory};
        h.machine.recipes.AllRecipes[0].input=ui.buildCosts.Select(x=>new Job.Ingredient{item=x.item,amount=x.amount}).ToArray();
        h.machine.CurrentRecipe=h.machine.recipes.AllRecipes[0];
        bool result=true;
        PartBuildTests(h,g,ui,pump);
        g.box.extra=g.machine;
        var row=new BuildRow{crafter=g.machine,Ingredient=ui.buildCosts[0]};
        ui.ingredients.Add(row);
        g.Select();RefreshBuildRows(ui);
        Assert(row.source==g.bag.inventory,"refresh native ingredient row from live player bag");
        g.box.extra=null;
        g.Select();StorageOpened(ui);
        ui.buildCosts[1].amount=3;
        BuildDeposit(ui,ref result);pump();
        Assert(g.note.Contains("stopped") && pouch.GetAmount(101)==4 && h.box.inventory.TotalAmount==0,
            "forged second ingredient cap rejects whole batch before touching first item");
        ui.buildCosts[1].amount=2;
        h.machine._inputInventories=new[]{h.bag.inventory};
        BuildDeposit(ui,ref result);pump();
        Assert(g.note.Contains("stopped") && h.box.inventory.TotalAmount==0,
            "site must actually consume the targeted inventory");
        h.machine._inputInventories=new[]{h.box.inventory,h.bag.inventory};
        BuildDeposit(ui,ref result);pump();
        Assert(g.note.Contains("stopped") && h.box.inventory.TotalAmount==0,
            "site callbacks cannot charge host private inventory for guest deposits");
        h.machine._inputInventories=new[]{h.box.inventory};
        h.machine.CurrentRecipe=null;
        BuildDeposit(ui,ref result);pump();
        Assert(g.note.Contains("stopped") && h.box.inventory.TotalAmount==0,
            "inactive catalog recipe cannot authorize a stale build UI");
        h.machine.CurrentRecipe=h.machine.recipes.AllRecipes[0];
        h.machine.recipeService.unlocked=false;
        BuildDeposit(ui,ref result);pump();h.machine.recipeService.unlocked=true;
        Assert(g.note.Contains("stopped") && h.box.inventory.TotalAmount==0,"locked host build recipe refused");
        g.SendMove(-2,42,101,1,4);pump();
        Assert(g.note=="Move rejected" && h.box.inventory.TotalAmount==0,"ordinary transfer cannot bypass site recipe");
        pouch.throwAfter=102;
        BuildDeposit(ui,ref result);pump();
        Assert(g.note.Contains("stopped") && h.box.inventory.TotalAmount==0 && pouch.GetAmount(101)==4 &&
               pouch.GetAmount(102)==2 && g.bag.inventory.GetAmount(101)==4 && !h.movingItems &&
               pouch.TotalAmount==g.bag.inventory.TotalAmount,
               "second debit failure restores both stacks and cached totals on both PCs");
        h.box.inventory.throwAfter=102;
        BuildDeposit(ui,ref result);pump();
        Assert(g.note.Contains("stopped") && h.box.inventory.TotalAmount==0 && pouch.GetAmount(101)==4 &&
               pouch.GetAmount(102)==2 && h.bag.inventory.GetAmount(101)==0,
               "throwing site listener restores host site and guest bag only");
        self=h;var usual=h.machine._inputInventories;
        Assert(!h.SharesHostBag(h.box),"a site with its own store takes held items");
        h.machine._inputInventories=new[]{h.box.inventory,(Bag)h.hostPack};
        Assert(h.SharesHostBag(h.box) && !h.SharesHostBag(h.machine),"a site that also takes from the host's bag is told apart");
        h.machine._inputInventories=usual;g.Select();
        g.bins[42].Token=0;
        Assert(!BuildDeposit(ui,ref result) && !result && g.pendingMove!=null && g.pendingMove.build.Count==2 &&
               g.box.inventory.TotalAmount==0,"guest queues both materials without speculative deposit");
        h.bins[42].Dirty=true;h.nextState=0;
        for(int i=0;i<10 && g.pendingMove!=null;i++)step();
        Assert(g.pendingMove==null,"all build lines resume on fresh storage token");
        h.box.inventory.ChangeAmount(101,2,false);
        pump();
        Assert(h.box.inventory.GetAmount(101)==4 && g.box.inventory.GetAmount(101)==4 &&
               pouch.GetAmount(101)==2 && g.bag.inventory.GetAmount(101)==2,"racing host deposit limits guest charge to remaining cost");
        Assert(h.box.inventory.GetAmount(102)==2 && g.box.inventory.GetAmount(102)==2 &&
               pouch.GetAmount(102)==0 && g.bag.inventory.GetAmount(102)==0,"second build material delivered once on both PCs");
        StorageClosed(ui);
        h.box.inventory.ChangeAmount(101,-4,false);h.box.inventory.ChangeAmount(102,-2,false);
        // The host completed the recipe. Native Craft already consumed the
        // last ingredients, but the site is still registered until frame end.
        h.bins[42].Dirty=true;h.nextState=0;pump();
        g.Select();g.SendBuild(-2,42,new List<BuildLine>{new BuildLine{item=101,cap=4,amount=2,seen=2}});
        h.deferredObject=h.box;h.bins[42].Dirty=true;h.nextState=0;pump();
        Assert(g.note.Contains("stopped") && h.box.inventory.GetAmount(101)==0 && g.box.inventory.GetAmount(101)==0 &&
               pouch.GetAmount(101)==2 && g.bag.inventory.GetAmount(101)==2,
               "queued guest deposit after final craft cannot lose parts into a disappearing site");
        h.deferredObject=null;
        h.box.transform.position=new Vector3(220,0,0);
        BuildDeposit(ui,ref result);pump();
        Assert(h.box.inventory.GetAmount(101)==0 && pouch.GetAmount(101)==2 && g.note.Contains("stopped"),"a site that is out of reach takes nothing");
        h.wallNearby=true;
        BuildDeposit(ui,ref result);pump();
        Assert(h.box.inventory.GetAmount(101)==2 && pouch.GetAmount(101)==0 && g.note.Contains("accepted"),
            "valid partial deposit works without all ingredients, at a wall whose pivot is 220 m away");
        h.wallNearby=false;h.box.transform.position=new Vector3();
        pouch.ChangeAmount(101,2,false);pouch.ChangeAmount(102,2,false);h.nextState=0;pump();
        int completions=0;bool paidBeforeCompletion=false;
        h.box.inventory.changed=(id,n)=>{
            if(n<=0 || h.box.inventory.GetAmount(101)<4 || h.box.inventory.GetAmount(102)<2)return;
            h.box.inventory.ChangeAmount(101,-4,false);h.box.inventory.ChangeAmount(102,-2,false);
            paidBeforeCompletion=pouch.GetAmount(101)==0 && pouch.GetAmount(102)==0;
            h.ObserveDepositCompletion(h.box.gameObject);completions++;
            throw new InvalidOperationException("Listener failed after irreversible completion");
        };
        BuildDeposit(ui,ref result);BuildDeposit(ui,ref result);pump();
        Assert(paidBeforeCompletion,"site completion listeners see player costs already debited");
        Assert(completions==1 && pouch.GetAmount(101)==0 && pouch.GetAmount(102)==0 &&
            h.box.inventory.TotalAmount==0 && g.box.inventory.TotalAmount==0 && g.note.Contains("stopped"),
            "completion listener failure never restores already consumed ingredients or retries a batch");
        pouch.ChangeAmount(101,4,false);pouch.ChangeAmount(102,2,false);h.nextState=0;pump();
        h.box.inventory.changed=(id,n)=>{
            if(n<0){CaptureDelta(h.box.inventory,id,n);return;}
            if(h.box.inventory.GetAmount(101)<4 || h.box.inventory.GetAmount(102)<2)return;
            h.box.inventory.ChangeAmount(101,-4,false);h.box.inventory.ChangeAmount(102,-2,false);
            throw new InvalidOperationException("Recipe failed before completion callback");
        };
        BuildDeposit(ui,ref result);pump();
        Assert(pouch.GetAmount(101)==0 && pouch.GetAmount(102)==0 && h.box.inventory.TotalAmount==0 &&
            g.note.Contains("stopped"),"observed site consumption prevents a second payout before completion callback");
        h.box.inventory.changed=null;h.box.extra=null;h.machine.CurrentRecipe=null;
        h.nextState=0;pump();
    }
    class CartLine {
        public StorageItem Item{get;set;}
        public int Amount{get;set;}
    }
    class TestShop {
        public List<CartLine> cartItems=new List<CartLine>();
        public TestShop moneyService,assetService;
        public class Pending {public int itemID,count;}
        public Dictionary<int,Pending> queued=new Dictionary<int,Pending>();
        public Bag globalInventory=new Bag();
        public int balance{get{return globalInventory.GetAmount(9);}}
        public int failAt,orders,minBalance=100,clears,refreshes;
        public void ClearCartItems(){cartItems.Clear();clears++;}
        public void UpdateCartValue(){refreshes++;}
        public Pending GetOrder(int id){return queued.ContainsKey(id)?queued[id]:null;}
        public bool unlocked=true,debitFailure,refundFailure;
        public int BuyValue{get{return 5;}}
        public TestShop(){
            moneyService=assetService=this;globalInventory.ChangeAmount(9,80,false);
            for(int id=1;id<=3;id++)cartItems.Add(new CartLine{Item=new StorageItem{id=id},Amount=1});
        }
        public bool IsItemUnlocked(int id){return unlocked;}
        public TestShop GetItemPrefab(int id){return this;}
        public int Get(){return balance;}
        public void Change(int n){
            if(n>0 && refundFailure)throw new InvalidOperationException("Injected refund failure");
            if(n<0 && debitFailure)globalInventory.throwAfter=9;
            globalInventory.ChangeAmount(9,n,false);
        }
        public void Order(int id,int n){
            minBalance=Math.Min(minBalance,balance);
            if(!queued.ContainsKey(id))queued.Add(id,new Pending{itemID=id});
            queued[id].count+=n;
            if(++orders==failAt)throw new InvalidOperationException("Listener failed after Order");
        }
    }
    static void PurchaseTests(Plugin h,Plugin g,Action step){
        Action pump=()=>{for(int i=0;i<8;i++)step();};
        var service=new TestShop();h.shop=service;
        var cart=new TestShop();
        bool result=true;
        h.Select();Assert(Purchase(cart,ref result),"native host purchase remains available");
        g.Select();
        g.Send(Op.Buy,w=>{w.Write(1);w.Write(g.bagEpoch);w.Write(2);w.Write(8);w.Write(1);w.Write(8);w.Write(1);});
        pump();
        Assert(h.lastBuy==0 && service.balance==80,"malformed duplicate order lines never touch the wallet");
        Assert(!Purchase(cart,ref result) && !result && g.pendingBuy==1 && !Purchase(cart,ref result) &&
            !result && g.buySequence==1 && service.orders==0 && g.CommerceStatus(Time.unscaledTime+8).Contains("Unconfirmed"),
            "guest cart waits for a receipt and ignores repeated clicks including delayed replies");
        using(var data=new MemoryStream())using(var w=new BinaryWriter(data)){
            w.Write(2);w.Write((byte)OrderStatus.Confirmed);w.Write(15);data.Position=0;
            g.WorldMessage(Op.BuyReceipt,new BinaryReader(data));
            Assert(g.pendingBuy==1 && cart.clears==0,"unrelated receipt cannot confirm an outstanding cart");
        }
        Action<int> replay=first=>g.Send(Op.Buy,w=>{
            w.Write(1);w.Write(g.bagEpoch);w.Write(3);
            for(int i=1;i<=3;i++){w.Write(i);w.Write(i==1?first:1);}
        });
        replay(1);replay(2);pump();
        Assert(service.orders==3 && service.balance==65 && service.minBalance==65 && g.pendingBuy==0 &&
            cart.clears==1 && cart.refreshes==1 && cart.cartItems.Count==0 && !result && g.buySequence==1,
            "one matching receipt finishes cart once, reservation precedes native orders, replay cannot charge again");
        cart=new TestShop();
        service.unlocked=false;
        Assert(!Purchase(cart,ref result) && !result,"new cart cannot reuse previous success");pump();
        Assert(service.orders==3 && service.balance==65 && g.note.Contains("rejected") && cart.clears==0,
            "host unlock refusal never reports success");
        service.unlocked=true;
        service.queued[1].count=int.MaxValue;
        Purchase(cart,ref result);pump();
        Assert(service.balance==65 && service.orders==3 && g.note.Contains("rejected"),
            "existing queued quantity cannot overflow during a shop order");
        service.queued[1].count=1;
        service.debitFailure=true;
        Purchase(cart,ref result);pump();
        Assert(service.orders==3 && service.balance==65 && service.globalInventory.TotalAmount==65 && g.note.Contains("rejected"),
            "debit callback failure refunds observed payment and issues no orders");
        service.debitFailure=false;
        Purchase(cart,ref result);cart.cartItems[0].Amount=2;pump();
        Assert(!result && g.pendingBuy==0 && cart.clears==0 && cart.cartItems[0].Amount==2 &&
            service.orders==6 && service.balance==50,"paid receipt cannot clear or submit a changed cart");
        cart.cartItems[0].Amount=1;
        Purchase(cart,ref result);cart.cartItems=new TestShop().cartItems;pump();
        Assert(cart.clears==0 && cart.cartItems.Count==3 && service.orders==9 && service.balance==35,
            "reopening a shop with identical item quantities preserves replacement rows");
        service.failAt=11;
        Purchase(cart,ref result);pump();
        Assert(service.orders==11 && service.balance==25 && g.reviewPurchase && h.reviewPurchase &&
            h.lastReceipt.charged==10 && !Purchase(cart,ref result) && !result && g.pendingBuy==0,
            "order interruption retains attempted charges, refunds unsubmitted lines and blocks accidental retry");
        replay(1);pump();
        Assert(service.orders==11 && service.balance==25,"late old request cannot bypass purchase review");
    }
    static void WorkshopTests(Plugin h,Plugin g){
        // Execute a minimal picker callback with the same callvirt stack
        // shape as the game, including the untouched ingredient predicate.
        var t=typeof(WorldObjects.Useables.Crafter);
        var method=new DynamicMethod("Choose",typeof(bool),new[]{typeof(Component),t,typeof(string)},typeof(Plugin),true);
        var il=method.GetILGenerator();
        var code=new[]{
            new CodeInstruction(OpCodes.Ldarg_1),new CodeInstruction(OpCodes.Ldarg_2),
            new CodeInstruction(OpCodes.Callvirt,t.GetMethod("SetCurrentRecipe")),
            new CodeInstruction(OpCodes.Ldarg_1),new CodeInstruction(OpCodes.Ldarg_1),
            new CodeInstruction(OpCodes.Callvirt,t.GetMethod("get_CurrentRecipe")),
            new CodeInstruction(OpCodes.Callvirt,t.GetMethod("HasAllIngredients")),new CodeInstruction(OpCodes.Ret)
        };
        foreach(var ins in WorkshopCalls(code)){
            if(ins.operand==null)il.Emit(ins.opcode);
            else if(ins.operand is Type)il.Emit(ins.opcode,(Type)ins.operand);
            else il.Emit(ins.opcode,(System.Reflection.MethodInfo)ins.operand);
        }
        var station=new WorldObjects.Useables.Crafter();
        var picker=new Component();
        Func<string,bool> choose=recipe=>(bool)method.Invoke(null,new object[]{picker,station,recipe});
        h.Select();
        Assert(!choose("missing") && station.CurrentRecipe=="missing","host workshop uses native selection and ingredient predicate");
        g.Select();
        Assert(choose("available") && station.CurrentRecipe=="missing","rewritten picker callback tests guest ingredients without modifying production");
        Assert(!choose("missing"),"rewritten picker callback keeps missing ingredients unavailable");
    }
    static void MachineTests(Plugin h,Plugin g){
        WorkshopTests(h,g);
        h.auto.RecipeQueue[0].recipeAssetID=83;
        h.machine.CurrentCraftTimer=7;
        Action snapshot=()=>{
            using(var stream=new MemoryStream()){
                var w=new BinaryWriter(stream);w.Write((uint)42);h.WriteMachine(w,h.machine);
                stream.Position=0;g.ReadMachine(new BinaryReader(stream));
                Assert(stream.Position==stream.Length,"factory frame fully consumed");
            }
        };
        var previous=g.auto.RecipeQueue[0];
        Func<ulong> signature=()=>{var ledger=new BuildingLedger();g.AddMachineHashes(ledger);return ledger.Digest();};
        var before=signature();g.machine.CurrentCraftTimer++;
        Assert(signature()==before,"free-running machine timer excluded from convergence check");
        g.machine.CurrentCraftTimer--;previous.Amount++;
        Assert(signature()!=before,"machine digest detects local queue drift");
        previous.Amount--;
        int prior=g.skips;g.machine.extra=null;snapshot();
        Assert(g.skips==prior+1 && g.machine.CurrentCraftTimer==2.75f,"missing automatic crafter cannot receive partial state");
        g.machine.extra=g.auto;
        g.machine.assetService.unlocked=false;
        snapshot();
        Assert(g.auto.RecipeQueue[0]==previous && g.machine.CurrentCraftTimer==2.75f,"missing queue recipe preserves existing job and timer");
        h.machine.CurrentRecipe=new Job();
        snapshot();
        Assert(g.machine.CurrentRecipe==null && g.auto.RecipeQueue[0]==previous,"missing current recipe defers full machine update");
        g.machine.assetService.unlocked=true;
        snapshot();
        Assert(g.auto.RecipeQueue[0].recipeAssetID==83 && g.machine.CurrentRecipe!=null && g.machine.CurrentCraftTimer==7,"machine recovers on next valid snapshot");
        g.Select();
        var picker=new Component();
        var selection=new Job{id=84};
        var hostJob=g.machine.CurrentRecipe;
        var production=signature();
        WorkshopSelect(g.machine,selection,picker);
        Assert(WorkshopRead(g.machine,picker)==selection && g.machine.CurrentRecipe==hostJob && signature()==production,
            "guest workshop selection leaves production and machine digest intact");
        Assert(WorkshopRead(g.machine,new Component())==hostJob && WorkshopRead(new Machine(),picker)==null,
            "workshop selection is scoped to picker and station");
        h.machine.CurrentRecipe=null;
        snapshot();
        Assert(g.machine.CurrentRecipe==null && WorkshopRead(g.machine,picker)==selection,
            "null host snapshot cannot disable guest workshop preview or redirect click");
        h.Select();
        WorkshopSelect(h.machine,selection,picker);
        Assert(WorkshopRead(h.machine,picker)==selection && h.machine.CurrentRecipe==selection,
            "host workshop still uses the native selection");
        h.machine.CurrentRecipe=null;g.Select();
    }
    static void RestartTests(){
        SteamNetworking.ResetNetwork();
        var h=new Plugin(true);
        var guest=new Wire(false,301);
        Action<Wire,Wire> hello=(a,b)=>{
            var packet=a.Write(Op.Hello);
            b.Read(packet,packet.Length,(op,r)=>{});
        };
        hello(h.wire,guest);hello(guest,h.wire);hello(h.wire,guest);
        var old=h.wire;
        var stale=guest.Write(Op.Bye);
        var replacement=new Wire(false,302);
        Action discover=()=>{
            SteamUser.current=2;
            new Steam(1).WorldSend(replacement.Write(Op.Hello));
            h.Tick();
        };
        discover();
        Assert(h.wire==old && old.Paired,"stray discovery cannot replace a live peer");
        h.lastWorld=Time.unscaledTime-7;
        discover();
        Assert(h.wire!=old && h.wire.Local!=old.Local && !h.wire.Paired &&
               !h.sentProfile && !h.matched && h.checkpoint.Length==0,"silent peer restart requires new handshake");
        hello(h.wire,replacement);hello(replacement,h.wire);hello(h.wire,replacement);
        h.wire.Read(stale,stale.Length,h.WorldMessage);
        Assert(h.wire.Paired && replacement.Paired && !h.wire.PeerEnded,"new session rejects prior disconnect");
        h.checkpoint.Start(new byte[Checkpoint.Block*2]);
        h.lastWorld=Time.unscaledTime-13;
        h.Tick();
        Assert(!h.wire.Paired && h.wire.Remote==0,"silent pre-play peer expires without bye");
        SteamUser.current=2;
        new Steam(1).WorldRead(replacement,(op,r)=>{});
        Assert(replacement.PeerEnded,"paused guest receives addressed expiry notice on resuming transfer");
        h.Select();
        var writing=new TaskCompletionSource<bool>();
        h.saving=writing.Task;
        string original=h.tempPath,route=null;
        h.Disconnect();h.Disconnect();h.BeginWorld(true);
        Assert(h.wire==null && !RouteSlot(HostSlot,ref route) && route==original &&
            RouteSlot("save0",ref route),"unfinished native checkpoint retains only its private path");
        File.WriteAllText(original,"delayed save");
        writing.SetResult(true);
        h.BeginWorld(true);
        Assert(h.wire!=null && h.tempPath!=original && !File.Exists(original),
            "rehost after native save completion uses fresh checkpoint and removes old file");
        h.Disconnect();
        SteamNetworking.ResetNetwork();
    }
    // A half-paid build site and a shared hand-in across leaving and rejoining.
    static void DepositRejoinTests(){
        SteamNetworking.ResetNetwork();
        var h=new Plugin(true);var g=new Plugin(false);
        Action step=()=>{Time.unscaledTime+=.1f;h.Tick();g.Tick();};
        Action pump=()=>{for(int i=0;i<12;i++)step();};
        var costs=new[]{
            new BuildCost{item=new StorageItem{id=101},amount=4},
            new BuildCost{item=new StorageItem{id=102},amount=2}
        };
        h.box.extra=new BuildMarker{crafter=h.machine,inventory=h.box};
        h.box.gameObject=h.machine.gameObject;
        h.machine._inputInventories=new[]{h.box.inventory};
        h.machine.recipes.AllRecipes[0].input=costs.Select(x=>new Job.Ingredient{item=x.item,amount=x.amount}).ToArray();
        h.machine.CurrentRecipe=h.machine.recipes.AllRecipes[0];
        h.auto.RecipeQueue[0].recipeAssetID=83;
        // The guest loads what the site held when the host saved.
        Action<Action,Action> join=(transfer,load)=>{
            Func<Bag,Bag> copy=from=>{
                var to=new Bag();foreach(var row in from.GetContent())to.ChangeAmount(row.Key,row.Value.amount,false);return to;
            };
            Bag saved=null;
            for(int i=0;i<60 && !g.checkpoint.Done;i++){
                step();
                if(saved==null && h.saving!=null){saved=copy(h.box.inventory);transfer();}
            }
            if(saved==null || !g.checkpoint.Done)throw new Exception("Checkpoint missing");
            g.guestLock=g.loadingGuest=true;
            string slot=null;RouteSlot("save0",ref slot);
            g.bag.specialInventories[1]=g.bag.inventory=new Bag();g.box.inventory=saved;load();
            g.player=new Player{extra=g.bag};Select(g);Entered();pump();
        };
        Action rejoin=()=>{
            bool ended=false;
            Select(g);g.Disconnect();Leaving();g.player=null;
            try{for(int i=0;i<4;i++){Time.unscaledTime+=.1f;h.Tick();}}catch(IOException){ended=true;}
            Assert(ended,"host hears the guest leave");
            Select(h);h.Disconnect();h.BeginWorld(true);
            Select(g);g.BeginWorld(false);
        };
        Action none=()=>{};
        join(none,none);
        var pouch=(Bag)h.pouch;
        pouch.ChangeAmount(101,2,false);h.nextState=0;pump();
        var ui=new StorageWindow{sourceInventory=g.bag,targetInventory=g.box,buildCosts=costs};ui.data=ui;
        bool result=true;
        Select(g);StorageOpened(ui);BuildDeposit(ui,ref result);pump();
        Assert(h.box.inventory.GetAmount(101)==2 && pouch.TotalAmount==0,"guest pays half a build site");
        var goal=new Check{inventory=h.bag.inventory};goal.inventories.Add(h.bag.inventory);
        Func<int> team=()=>{int n=h.bag.inventory.GetAmount(444);Select(h);TeamCount(goal,ref n);return n;};
        pouch.ChangeAmount(101,2,false);pouch.ChangeAmount(102,2,false);
        pouch.ChangeAmount(444,1,false);h.bag.inventory.ChangeAmount(444,1,false);h.nextState=0;pump();
        Assert(team()==2,"both bags count toward a shared hand-in");
        // The next payment is still on the way when the guest quits.
        Select(g);g.SendBuild(-2,42,new List<BuildLine>{new BuildLine{item=102,cap=2,amount=1,seen=2}});
        rejoin();
        Assert(h.box.inventory.GetAmount(102)==1 && pouch.GetAmount(102)==1 && !g.depositPending && g.pendingMove==null,
            "payment sent just before leaving is taken once and not kept for later");
        Assert(team()==1,"an absent guest's bag does not count");
        join(()=>{
            Assert(h.splitBags && team()==1,"a guest still loading does not pay for the host's hand-in");
            h.box.inventory.ChangeAmount(101,1,false);
        },()=>g.box.inventory.ChangeAmount(102,1,false));
        Assert(h.pouch==pouch && h.box.inventory.GetAmount(101)==3 && h.box.inventory.GetAmount(102)==1 &&
            g.box.inventory.GetAmount(101)==3 && g.box.inventory.GetAmount(102)==1 && g.box.inventory.TotalAmount==4,
            "half-paid site matches after rejoining, including a host payment during the transfer");
        Assert(g.bag.inventory.GetAmount(101)==2 && g.bag.inventory.GetAmount(102)==1 && team()==2,"returning guest keeps the same bag once");
        int built=0;
        h.box.inventory.changed=(id,n)=>{
            if(n<=0 || h.box.inventory.GetAmount(101)<4 || h.box.inventory.GetAmount(102)<2)return;
            h.box.inventory.ChangeAmount(101,-4,false);h.box.inventory.ChangeAmount(102,-2,false);
            h.ObserveDepositCompletion(h.box.gameObject);built++;h.machine.CurrentRecipe=null;
        };
        ui=new StorageWindow{sourceInventory=g.bag,targetInventory=g.box,buildCosts=costs};ui.data=ui;
        Select(g);StorageOpened(ui);BuildDeposit(ui,ref result);pump();
        Assert(built==1 && pouch.GetAmount(101)==1 && pouch.GetAmount(102)==0,"only the missing materials are charged and the site completes once");
        Select(h);
        Assert(!MissionCost(goal) && h.bag.inventory.GetAmount(444)==0 && pouch.GetAmount(444)==0 && team()==0,"shared hand-in after rejoining costs each player once");
        rejoin();join(none,none);
        pouch.ChangeAmount(101,3,false);pouch.ChangeAmount(102,2,false);h.nextState=0;pump();
        ui=new StorageWindow{sourceInventory=g.bag,targetInventory=g.box,buildCosts=costs};ui.data=ui;
        Select(g);StorageOpened(ui);BuildDeposit(ui,ref result);pump();
        Assert(built==1 && h.box.inventory.TotalAmount==0 && pouch.GetAmount(101)==4 && pouch.GetAmount(102)==2,
            "finished site neither charges nor completes again after another rejoin");
        Select(g);g.Disconnect();Select(h);h.Disconnect();
        SteamNetworking.ResetNetwork();
    }
    static void Select(Plugin p){p.Select();}
    static void TransferFailureTests(){
        var g=new Plugin(false);
        var host=new Wire(true,77);
        Action<Wire,Wire> hello=(from,to)=>{
            var data=from.Write(Op.Hello);to.Read(data,data.Length,(op,r)=>{});
        };
        var discover=host.Write(Op.Hello);
        g.wire.Read(discover,discover.Length,g.WorldMessage);
        g.lastProgress=Time.unscaledTime-121;
        bool waiting=false;
        try{g.Tick();}catch(TimeoutException){waiting=true;}
        Assert(waiting && !g.wire.Paired,"unaddressed greetings cannot keep a guest waiting forever");
        hello(g.wire,host);hello(host,g.wire);hello(g.wire,host);
        g.lastProgress=Time.unscaledTime-121;
        g.lastWorld=Time.unscaledTime;
        bool stalled=false;
        try{g.Tick();}catch(TimeoutException){stalled=true;}
        Assert(stalled,"heartbeats alone cannot stall an incoming checkpoint indefinitely");
        using(var profileData=new MemoryStream())using(var writer=new BinaryWriter(profileData)){
            PeerProfile.FromSteam().Write(writer);profileData.Position=0;
            g.WorldMessage(Op.Install,new BinaryReader(profileData));
            Assert(g.matched,"matching peer profile admits checkpoint messages");
        }
        var file=g.tempPath;
        File.WriteAllText(file,"existing");
        try{
            var body=new MemoryStream();var w=new BinaryWriter(body);
            w.Write(1);w.Write(0);w.Write((byte)12);body.Position=0;
            bool failed=false,acked=false;
            try{g.WorldMessage(Op.Chunk,new BinaryReader(body));}catch(IOException){failed=true;}
            SteamUser.current=1;
            new Steam(2).WorldRead(host,(op,r)=>{if(op==Op.Ack)acked=true;});
            g.Select();g.Disconnect();
            Assert(failed && !acked && File.ReadAllText(file)=="existing","failed staging never acknowledges final block or deletes existing file");
        }finally{File.Delete(file);}
        g=new Plugin(false);
        g.guestLock=g.loadingGuest=true;g.Disconnect();
        string slot=null;
        Assert(!RouteSlot("save0",ref slot) && !File.Exists(slot) && RouteSlot("autosave",ref slot),
            "cancelled asynchronous guest load cannot fall through to local save0");
    }
    static void BuildingTests(Plugin h,Plugin g,Action step){
        for(int i=0;i<4 && h.verifiedRevision!=g.verifiedRevision;i++)step();
        Assert(h.BuildingSync && g.BuildingSync && h.verifiedRevision>0 && h.verifiedRevision==g.verifiedRevision,
            "initial digest verifies a common applied revision over mock Steam");
#if CT_PAGE_TESTS
        PageSessionTests(h,g,step);
#endif
        var verified=h.verifiedRevision;
        // Make a guest-only storage edit. A normal state ACK must not
        // certify this state merely because the machine record decoded.
        g.box.inventory.ChangeAmount(333,1,false);
        h.fullAt=Time.unscaledTime+30;h.nextDigest=0;h.nextState=0;
        for(int i=0;i<8 && !h.buildMismatch;i++)step();
        Assert(h.buildMismatch && h.verifiedRevision==verified && h.repairedBucket==42,
            "guest drift requests only the affected storage bucket");
        for(int i=0;i<32 && h.buildMismatch;i++)step();
        Assert(!h.buildMismatch && h.verifiedRevision>verified && g.box.inventory.GetAmount(333)==0,
            "full repair eliminates extra stack and advances verified revision");
        // Hold a structure in the drifted bucket. The check stays inconclusive
        // for that bucket, without hiding an unrelated one.
        Action drift=()=>{
            g.Select();g.box.inventory.ChangeAmount(333,1,false);
            h.fullAt=Time.unscaledTime+30;h.nextDigest=0;h.nextState=0;h.repairedBucket=-1;
        };
        int samples=h.movedSamples;ulong held=h.verifiedRevision;
        g.holdingRoot=true;drift();
        for(int i=0;i<8;i++){h.GuestDragged(42,false);step();}
        Assert(h.movedSamples>samples && !h.buildMismatch && !g.buildMismatch && h.repairedBucket==-1 &&
            h.buildPending && g.buildPending && h.verifiedRevision==held,"held structure neither verifies nor requests a repair");
        h.inconclusiveAt=Time.unscaledTime-31f;h.nextDigest=0;h.nextState=0;
        for(int i=0;i<8 && h.repairedBucket<0;i++){h.fullAt=Time.unscaledTime+30;h.GuestDragged(42,false);step();}
        Assert(h.repairedBucket==42 && h.buildMismatch && h.inconclusiveAt==0,"a continuous hold still gets a verdict after 30 seconds");
        g.holdingRoot=false;h.guestDrags.Clear();
        for(int i=0;i<40 && (h.buildMismatch || g.buildMismatch);i++)step();
        g.holdingRoot=true;drift();
        for(int i=0;i<8;i++){h.GuestDragged(42,false);step();}
        Assert(h.repairedBucket==-1,"a later hold starts a new wait");
        h.GuestDragged(42,true);h.nextDigest=0;h.nextState=0;g.holdingRoot=false;
        for(int i=0;i<8 && h.repairedBucket<0;i++){h.fullAt=Time.unscaledTime+30;step();}
        Assert(h.repairedBucket==42,"drift is detected and repaired after the release");
        for(int i=0;i<40 && (h.buildMismatch || g.buildMismatch);i++)step();
        drift();g.holdingRoot=true;
        for(int i=0;i<8 && h.repairedBucket<0;i++){h.GuestDragged(43,false);step();}
        Assert(h.repairedBucket==42,"holding one structure cannot hide drift in another bucket");
        g.holdingRoot=false;h.guestDrags.Clear();
        for(int i=0;i<40 && (h.buildMismatch || g.buildMismatch);i++)step();
        // One reply with two differing buckets, arriving long after capture.
        Action<ulong> answer=wrong=>{
            h.AppliedBuildings();h.probeRevision=h.buildRevision;h.repairBuckets=0;
            using(var stream=new MemoryStream())using(var w=new BinaryWriter(stream)){
                w.Write(h.BuildingEpoch);w.Write(h.probeRevision);w.Write((byte)1);
                for(int i=0;i<64;i++)w.Write(h.buildings.Buckets[i]^(wrong>>i&1));
                stream.Position=0;h.WorldMessage(Op.BuildReply,new BinaryReader(stream));
            }
        };
        h.Select();h.GuestDragged(43,false);h.probeAt=Time.unscaledTime;h.PruneDrags(h.probeAt);
        Time.unscaledTime+=1.5f;
        answer(1UL<<42|1UL<<43);
        Assert(h.repairBuckets==1UL<<42 && h.buildMismatch,"mixed reply repairs only the bucket that is not held");
        h.inconclusiveAt=0;h.buildMismatch=false;answer(1UL<<43);
        Assert(h.repairBuckets==0 && !h.buildMismatch && h.buildPending,"slow reply keeps the hold recorded when the check was captured");
        h.inconclusiveAt=0;h.nextState=h.nextDigest=0;
        for(int i=0;i<40 && (h.buildPending || g.buildPending || h.buildMismatch);i++)step();
        h.GuestDragged(42,false);Time.unscaledTime+=1.5f;drift();
        for(int i=0;i<8 && h.repairedBucket<0;i++)step();
        Assert(h.repairedBucket==42 && h.guestDrags.Count==0,"abandoned hold expires and cannot mask drift");
        for(int i=0;i<40 && (h.buildMismatch || g.buildMismatch);i++)step();
        for(uint id=1000;id<1500;id++)h.GuestDragged(id,true);
        h.nextDigest=0;h.nextState=0;for(int i=0;i<4;i++)step();
        Assert(h.guestDrags.Count==0,"finished drags are pruned when checks match");
        Assert(!h.buildMismatch && !g.buildMismatch && !h.buildPending && !g.buildPending && g.box.inventory.GetAmount(333)==0,"both peers verify again after held repairs");
        ulong prior=g.buildRevision;
        Action<ulong> frame=revision=>{
            using(var stream=new MemoryStream())using(var w=new BinaryWriter(stream)){
                w.Write(revision);w.Write((byte)Op.State);w.Write((byte)0);
                stream.Position=0;g.WorldMessage(Op.BuildFrame,new BinaryReader(stream));
            }
        };
        frame(prior);
        Assert(g.buildRevision==prior,"duplicate revision ignored before reading body");
        bool gap=false;
        try{frame(prior+2);}catch(InvalidDataException){gap=true;}
        Assert(gap && g.buildRevision==prior,"revision gap cannot partially apply a later mutation");
        // A reply to a previous session or a duplicate cannot request repairs.
        h.Select();h.repairedBucket=-1;
        using(var stream=new MemoryStream())using(var w=new BinaryWriter(stream)){
            w.Write(h.BuildingEpoch^1u);w.Write(h.verifiedRevision);w.Write((byte)1);
            stream.Position=0;h.WorldMessage(Op.BuildReply,new BinaryReader(stream));
            Assert(!h.buildMismatch && h.repairBuckets==0,"wrong epoch repair request ignored");
        }
        g.Select();
    }
    static void DeltaTests(Plugin h,Plugin g){
        Assert(h.DeltaEnabled && g.DeltaEnabled,"stack deltas negotiated before initial host state");
        Func<byte[]> send=()=>{
            h.Select();
            using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream)){
                h.WriteState(writer);return stream.ToArray();
            }
        };
        Action<byte[]> receive=bytes=>{
            g.Select();
            using(var reader=new BinaryReader(new MemoryStream(bytes))){
                g.ReadState(reader);
                if(reader.BaseStream.Position!=bytes.Length)throw new Exception("Unconsumed state");
            }
        };
        var pouch=(Bag)h.pouch;
        for(int id=700;id<732;id++)pouch.ChangeAmount(id,2,false);
        h.fullAt=0;
        receive(send());
        Assert(g.bag.inventory.GetAmount(700)==2,"full state hydrates private stock");
        h.DeltaEnabled=g.DeltaEnabled=false;
        var legacy=send();receive(legacy);
        Assert(g.bag.inventory.GetAmount(731)==2,"legacy full-bin peer receives stock");
        h.DeltaEnabled=g.DeltaEnabled=true;
        h.fullAt=0;receive(send());
        var idle=send();receive(idle);
        int count=0,last=-1;
        Action<long,int,int> changed=(key,id,value)=>{if(key==-2 && id==700){count++;last=value;}};
        g.OnInventoryChanged+=changed;
        pouch.ChangeAmount(700,1,false);
        var patch=send();receive(patch);receive(patch);
        Assert(idle.Length==14 && patch.Length==42 && legacy.Length>patch.Length,
            "unchanged machines and bags omitted, one stack sends one record");
        Console.WriteLine("State body bytes, legacy idle "+legacy.Length+", delta idle "+idle.Length+", single change "+patch.Length);
        Assert(count==1 && last==3 && g.bag.inventory.GetAmount(700)==3,"duplicate absolute patch raises one change");
        pouch.ChangeAmount(700,-3,false);receive(send());
        Assert(count==2 && last==0 && g.bag.inventory.GetAmount(700)==0,"zero removes stack and raises change");
        g.OnInventoryChanged-=changed;
        g.bag.inventory.ChangeAmount(701,-1,false);g.wallet.ChangeAmount(3,-1,false);
        receive(send());
        Assert(g.bag.inventory.GetAmount(701)==2 && g.wallet.GetAmount(3)==70,"idle frame repairs local bag and wallet drift");
        g.bins[-2].Token=0;pouch.ChangeAmount(701,-1,false);receive(send());
        Assert(g.skips==1 && g.bag.inventory.GetAmount(701)==2,"unknown token cannot receive a patch");
        h.fullAt=0;receive(send());
        Assert(g.bag.inventory.GetAmount(701)==1 && g.skips==0,"full repair restores lost baseline");
        for(int id=701;id<732;id++)pouch.ChangeAmount(id,-pouch.GetAmount(id),false);
        receive(send());
        Assert(g.bag.inventory.TotalAmount==6,"multi-stack removals leave original stock");
    }
    static void Main(){
        var h=new Plugin(true);var g=new Plugin(false);
        Action step=()=>{Time.unscaledTime+=.1f;h.Tick();g.Tick();};
        for(int i=0;i<40;i++)step();
        Assert(g.checkpoint.Done && !g.Playing && !h.Playing,"staged checkpoint waits for guest consent");
        Assert(g.checkpoint.Data==null && h.checkpoint.Data==null && g.checkpoint.Length==550123 &&
               h.checkpoint.Confirmed==g.checkpoint.Length,"staged checkpoint releases host and guest arrays after final acknowledgement");
        for(int i=0;i<125;i++){Time.unscaledTime+=1;step();}
        Assert(g.checkpoint.Done && !g.Playing && !h.Playing,"completed checkpoint can wait for explicit confirmation beyond transfer timeout");
        string slot=null;
        Assert(RouteSlot("save0",ref slot),"regular guest slot unchanged before consent");
        g.guestLock=true;g.loadingGuest=true;
        Assert(!RouteSlot("save0",ref slot)&&new FileInfo(slot).Length==550123,"guest reads temporary checkpoint");
        Task save=null;Assert(!ProtectSave(ref save)&&save.IsCompleted,"guest writes blocked");
        g.player=new Player{extra=g.bag};Entered();
        h.wallet.ChangeAmount(3,70,false);h.bag.inventory.ChangeAmount(44,6,false);
        g.bag.inventory.ChangeAmount(99,5,false);
        h.auto.RecipeQueue[0].Amount=24;
        h.machine.AutoCraft=true;h.machine.CurrentCraftTimer=2.75f;
        for(int i=0;i<12;i++)step();
        Assert(h.snapshots>0 && g.receivedState && !HostTick(),"guest enters and acknowledges snapshots, local crafter paused");
        Assert(h.splitBags && g.splitBags && g.wallet.TotalAmount==70 && g.bag.inventory.TotalAmount==0 && h.bag.inventory.TotalAmount==6,"guest starts empty by default with shared wallet");
        ((Bag)h.pouch).ChangeAmount(44,6,false);
        for(int i=0;i<10;i++)step();
        Assert(g.bag.inventory.GetAmount(44)==6 && g.bag.inventory.TotalAmount==6,"guest bag reconciled including removal");
        Assert(g.machine.AutoCraft && g.machine.CurrentCraftTimer==2.75f && g.auto.RecipeQueue[0].Amount==24,"factory timer and queue progress");
        h.Select();h.Send(Op.Achievement,w=>w.Write(7));g.Select();g.Send(Op.Achievement,w=>w.Write(7));
        for(int i=0;i<10;i++)step();
        Assert(g.medals==1 && h.medals==0,"a shared achievement reaches the guest once and is never taken from one");
        BuildingTests(h,g,step);
        DeltaTests(h,g);
        StorageTests(h,g,step);
        BuildTests(h,g,step);
        MachineTests(h,g);
        PurchaseTests(h,g,step);
        BeginMove();CaptureDelta(g.box.inventory,44,5);CaptureDelta(g.bag.inventory,44,-5);EndMove();
        for(int i=0;i<10;i++)step();
        Assert(g.bag.inventory.TotalAmount==1 && g.box.inventory.TotalAmount==5 && h.box.inventory.TotalAmount==5,"guest deposit committed on host and reflected to guest");
        h.FreshPose=false;
        g.AskMove(g.bag.inventory,g.box.inventory,44,1);
        for(int i=0;i<10;i++)step();
        Assert(g.bag.inventory.TotalAmount==1 && h.box.inventory.TotalAmount==5 && g.note=="Move rejected","stale pose blocks otherwise valid movement of stock");
        h.FreshPose=true;
        g.AskMove(g.bag.inventory,g.box.inventory,44,1);
        ((Bag)h.pouch).ChangeAmount(44,-1,false);
        for(int i=0;i<10;i++)step();
        Assert(g.bag.inventory.TotalAmount==0 && g.box.inventory.TotalAmount==5 && g.note=="Move rejected","stale guest transfer rejected and resynced");
        h.Select();h.pick=new Pick{Returned=true};
        Assert(!CountRealPickup(),"manual drop pickup does not farm objectives");
        h.pick=null;BeginMove();Assert(!CountRealPickup(),"host storage moves do not farm objectives");EndMove();
        Assert(CountRealPickup(),"ordinary pickup still counts");
        h.AttachGuestBag();
        for(int i=0;i<10;i++)step();
        Assert(g.bag.inventory.TotalAmount==0 && h.bag.inventory.TotalAmount==6,"repeat attachment leaves bags unchanged");
        h.Select();
        Assert(!h.ApplyTrade(true,TradeCmd.Offer,0,0,new TradeLine(44,-3,6)),"negative offer rejected");
        h.ApplyTrade(true,TradeCmd.Offer,0,0,new TradeLine(44,3,6));
        int failedToken=h.offer.id,failedRev=h.offer.rev;
        h.ApplyTrade(true,TradeCmd.Accept,failedToken,failedRev);
        h.bag.inventory.throwAfter=44;
        Assert(!h.ApplyTrade(false,TradeCmd.Accept,failedToken,failedRev) && h.offer==null && !h.movingItems &&
            h.bag.inventory.GetAmount(44)==6 && h.bag.inventory.TotalAmount==6 && ((Bag)h.pouch).TotalAmount==0 &&
            !h.ApplyTrade(false,TradeCmd.Accept,failedToken,failedRev),
            "trade callback failure after source debit restores both players and retires the offer");
        Assert(h.ApplyTrade(true,TradeCmd.Offer,0,0,new TradeLine(44,3,6)),"host offer");
        int token=h.offer.id,terms=h.offer.rev;
        Assert(h.ApplyTrade(true,TradeCmd.Accept,token,terms) && h.offer!=null && h.bag.inventory.TotalAmount==6,"own acceptance alone does not complete a trade");
        for(int i=0;i<10;i++)step();
        Assert(g.offer.id==token && g.offer.host.Count==1 && g.offer.host[44]==3 && g.offer.hostReady && !g.offer.guestReady,"guest sees offer");
        g.Select();g.TradeCommand(TradeCmd.Accept);
        for(int i=0;i<10;i++)step();
        Assert(h.bag.inventory.TotalAmount==3 && g.bag.inventory.TotalAmount==3 && g.offer==null,"guest received offered goods");
        Assert(!h.ApplyTrade(false,TradeCmd.Accept,token,terms),"reject duplicate acceptance");
        h.Select();
        Assert(h.ApplyTrade(false,TradeCmd.Offer,0,0,new TradeLine(44,1,3)),"guest offers back");
        h.ApplyTrade(false,TradeCmd.Accept,h.offer.id,h.offer.rev);
        ((Bag)h.pouch).ChangeAmount(44,-3,false);
        Assert(!h.ApplyTrade(true,TradeCmd.Accept,h.offer.id,h.offer.rev) && h.offer==null,"an offer whose goods are gone cannot be accepted");
        ((Bag)h.pouch).ChangeAmount(44,3,false);
        Assert(h.ApplyTrade(false,TradeCmd.Offer,0,0,new TradeLine(44,1,3)),"second offer");
        h.ApplyTrade(false,TradeCmd.Accept,h.offer.id,h.offer.rev);
        Time.unscaledTime+=OfferLife+1;
        Assert(!h.ApplyTrade(true,TradeCmd.Accept,h.offer.id,h.offer.rev),"expired");
        Time.unscaledTime-=OfferLife+1;
        SwapTests(h);
        int key=((Bag)h.pouch).inventoryID;
        Assert(key < -1 && h.bag.inventories[key]==h.pouch && h.bag.inventories[key].inventoryID==key,"guest bag registered in host inventory service");
        Assert(key!=OldBagKey(h.partnerId) && File.ReadAllText(h.BagFile).Contains(h.partnerId+" "+key),
            "the number in the save does not tell the guest's account, only the host's own list does");
        Assert(ProtectSave(ref save) && h.bag.inventory.TotalAmount==3 && h.bag.inventories[key].TotalAmount==3,"host saving keeps separate stock");
        g.Select();g.AskMove(g.box.inventory,g.bag.inventory,44,5);
        h.box.inventory.ChangeAmount(44,-5,false);
        for(int i=0;i<10;i++)step();
        Assert(g.bag.inventory.TotalAmount==3 && g.box.inventory.TotalAmount==0,"concurrent last stock only goes to host");
        h.box.inventory.ChangeAmount(44,5,false);h.bins[42].Dirty=true;
        for(int i=0;i<10;i++)step();
        g.AskMove(g.box.inventory,g.bag.inventory,44,5);
        for(int i=0;i<10;i++)step();
        Assert(h.bag.inventory.TotalAmount==3 && g.bag.inventory.TotalAmount==8 && h.box.inventory.TotalAmount==0,"guest withdrawal credits guest only");
        h.Select();h.BenchTests();h.TradeStop();
        var board=new Service.Mission.Mission{modelKey=-420661529};
        h.boardAssembly=true;h.machine.missionParent=board;h.machine.modelKey=-1255342439;
        h.machine.localKey=972;h.indexDirty=true;h.Index();
        uint boardKey=h.machines.Keys.Single();
        h.machine.localKey=1676;h.indexDirty=true;h.Index();
        Assert(boardKey!=972 && h.Station(boardKey,-1255342439)==h.machine,
            "Sir's board crafter matches despite different local IDs");
        h.missingStation=true;
        Assert(!h.Station(boardKey,-1255342439),"board key cannot bypass a missing native owner");
        h.missingStation=false;h.machine.missionParent=null;h.indexDirty=true;h.Index();
        Assert(h.Station(boardKey,-1255342439)==h.machine,"native station detached from mission hierarchy still matches");
        var extraStation=new Machine{modelKey=-1255342439,localKey=99};
        UnityEngine.Object.scene=UnityEngine.Object.scene.Concat(new[]{extraStation}).ToArray();
        h.indexDirty=true;h.Index();
        Assert(!h.Station(boardKey,-1255342439),"ambiguous Sir stations cannot accept a craft");
        h.Select();h.boardAssembly=false;h.indexDirty=true;h.Index();
        Assert(h.Station(1676,-1255342439)==h.machine && !h.Station(boardKey,-1255342439),
            "standalone fish crafter keeps its own ID");
        h.machine.modelKey=8;h.machine.localKey=42;h.indexDirty=true;h.Index();
        Assert(h.bag.inventory.TotalAmount==3 && h.bag.inventories[key].TotalAmount==8,"disconnect retains native guest inventory");
        Set(h.bag.inventories[key],"TotalAmount",999);
        h.AttachGuestBag();
        Assert(((Bag)h.pouch).TotalAmount==8 && h.bag.inventories.Count==1,"same world rejoin reuses guest stock");
        g.Select();g.Disconnect();Assert(g.pendingBuy==0 && !g.reviewPurchase && g.lastReceipt==null && g.buySequence==0,"disconnect clears session receipt state");Assert(!ProtectSave(ref save)&&!File.Exists(slot),"disconnect removes staging file and retains save lock");
        h.Select();h.Disconnect();Assert(ProtectSave(ref save),"host saving allowed");
        guestOrphan=true;bool orphan=!ProtectSave(ref save);self=null;orphan&=!ProtectSave(ref save);guestOrphan=false;h.Select();
        Assert(orphan,"a guest world cannot be saved after the plugin is gone");
        var snapshot=h.SaveInventoryFixture();
        h=new Plugin(true);h.LoadInventoryFixture(snapshot);
        g.Select();Leaving();g.player=null;g.BeginWorld(false);
        Assert(g.guestLock && !g.loadingGuest && !g.loaded && ProtectSave(ref save)==false,"guest rejoin keeps save lock");
        Assert(RouteSlot("save0",ref slot),"rejoin does not redirect a manual slot before confirmation");
        for(int i=0;i<40;i++)step();
        g.guestLock=true;g.loadingGuest=true;
        slot=null;
        Assert(!RouteSlot("save0",ref slot) && g.checkpoint.Done,"second join receives host checkpoint");
        g.player=new Player{extra=g.bag};Entered();
        for(int i=0;i<12;i++)step();
        Assert(h.bag.inventory.TotalAmount==3 && g.bag.inventory.TotalAmount==8 && h.bag.inventories.Count==1,"fixture reload restores owner and guest independently");
        h.Select();
        Assert(h.buildMismatch && h.verifiedRevision==0,"unresolved recipe after rejoin prevents false building parity");
        h.auto.RecipeQueue[0].recipeAssetID=83;
        for(int i=0;i<40 && h.buildMismatch;i++)step();
        Assert(!h.buildMismatch && h.verifiedRevision>0 && h.verifiedRevision==g.verifiedRevision,
            "matching machine recipes recover the new session without stale verification");
        var interrupted=new TestShop{failAt=1,refundFailure=true};
        h.shop=interrupted;
        bool confirmed=true;
        g.Select();Purchase(new TestShop(),ref confirmed);
        for(int i=0;i<8;i++)step();
        Assert(!confirmed && interrupted.orders==1 && h.lastReceipt.charged==-1 && g.pendingBuy==0 &&
            g.reviewPurchase && g.CommerceStatus(Time.unscaledTime).Contains("balance"),
            "unverified refund reaches the guest as a review warning, never as a confirmed purchase");
        h.Select();
        var reserved=(Bag)h.pouch;
        int priorEpoch=h.bagEpoch;
        reserved.ChangeAmount(555,2,false);
        reserved.rejectTransfer=555;
        Assert(!h.MergePouch() && h.splitBags && h.bagEpoch==priorEpoch && !h.mergedThisSession &&
            reserved.GetAmount(44)==8 && reserved.GetAmount(555)==2 && h.bag.inventory.TotalAmount==3,
            "merge failure after first stack and second credit restores saved stacks without changing mode");
        h.bag.inventory.throwAfter=555;
        Assert(!h.MergePouch() && h.splitBags && reserved.TotalAmount==10 && h.bag.inventory.TotalAmount==3,
            "merge callback exception after credit restores both inventories");
        reserved.ChangeAmount(555,-2,false);
        Assert(h.MergePouch() && !h.MergePouch(),"explicit host merge only once");
        h.AttachGuestBag();
        for(int i=0;i<12;i++)step();
        Assert(!h.splitBags && !g.splitBags && h.bag.inventory.TotalAmount==11 && g.bag.inventory.TotalAmount==11 && h.bag.inventories[key].TotalAmount==0,"merge leaves no duplicate and cannot split until next join");
        g.Disconnect();h.Select();h.Disconnect();h.BeginWorld(true);h.AttachGuestBag();
        Assert(h.splitBags && h.bag.inventory.TotalAmount==11 && ((Bag)h.pouch).TotalAmount==0,"merged world rejoins with empty guest stock");
        h.Disconnect();
        var second=new Plugin(true);second.LoadInventoryFixture(snapshot);second.partnerId++;
        second.AttachGuestBag();
        Assert(((Bag)second.pouch).TotalAmount==0 && second.bag.inventories[key].TotalAmount==8,"different Steam user has isolated guest inventory");
        second.Disconnect();
        var other=new Plugin(true);other.AttachGuestBag();
        Assert(((Bag)other.pouch).TotalAmount==0,"different world has isolated guest inventory");
        other.Disconnect();
        var older=new Plugin(true);
        int mine=OldBagKey(older.partnerId),theirs=OldBagKey(absentGuest),unknown=OldBagKey(absentGuest+5);
        older.bag.inventories[mine]=new Bag(mine);older.bag.inventories[mine].ChangeAmount(44,7,false);
        older.bag.inventories[theirs]=new Bag(theirs);older.bag.inventories[theirs].ChangeAmount(555,2,false);
        older.bag.inventories[unknown]=new Bag(unknown);
        older.AttachGuestBag();
        Assert(((Bag)older.pouch).TotalAmount==7 && older.bag.inventories[key]==older.pouch && older.bag.inventories.Count==3 && older.bag.inventories[unknown].inventoryID==unknown &&
            !older.bag.inventories.ContainsKey(mine) && !older.bag.inventories.ContainsKey(theirs) &&
            older.bag.inventories.All(x=>x.Key==x.Value.inventoryID) && older.bag.inventories.Values.Any(x=>x.GetAmount(555)==2),
            "bags from test versions keep their contents and lose the account number, for absent guests too");
        older.Disconnect();
        // The list is lost: nobody may receive a bag by guessing.
        string list=File.ReadAllText(older.BagFile);File.Delete(older.BagFile);
        Assert(File.ReadAllText(older.BagFile+".bak")==list,"the copy to restore knows every friend");
        var missing=new Plugin(true);missing.bag.inventories[key]=new Bag(key);bool told=false;
        try{missing.AttachGuestBag();}catch(CompatibilityException ex){told=ex.Message.Contains("ChopBags.txt.bak");}
        Assert(told && missing.pouch==null && missing.bag.inventories.Count==1 && !File.Exists(missing.BagFile),"a missing list with a copy beside it stops the visit instead of handing out an empty bag");
        missing.Disconnect();File.Delete(older.BagFile+".bak");
        var lost=new Plugin(true);lost.bag.inventories[key]=new Bag(key);lost.bag.inventories[key].ChangeAmount(44,7,false);
        lost.AttachGuestBag();
        Assert(((Bag)lost.pouch).TotalAmount==0 && lost.bag.inventories[key].TotalAmount==7 && lost.bag.inventories[key].inventoryID==key,
            "without the list every bag stays as it is and the guest gets an empty one");
        Assert(lost.commerceNotice=="This world has a guest bag that ChopBags.txt does not know","the host is told about a bag nobody owns");
        lost.Disconnect();
        foreach(string bad in new[]{"","# only a header\n",lost.partnerId+" 12",lost.partnerId+" x","1 -5\n2 -5",list+"\n"+lost.partnerId}){
            File.WriteAllText(lost.BagFile,bad);
            var hurt=new Plugin(true);hurt.bag.inventories[mine]=new Bag(mine);bool refused=false;
            try{hurt.AttachGuestBag();}catch(CompatibilityException){refused=true;}
            Assert(refused && hurt.pouch==null && hurt.bag.inventories.ContainsKey(mine) && File.ReadAllText(hurt.BagFile)==bad,"a damaged list stops the visit and changes nothing");
            hurt.Disconnect();
        }
        File.WriteAllText(lost.BagFile,list);
        var twice=new Plugin(true);twice.bag.inventories[key]=new Bag(key);twice.bag.inventories[mine]=new Bag(mine);
        twice.bag.inventories[key].ChangeAmount(44,7,false);twice.bag.inventories[mine].ChangeAmount(44,2,false);twice.bag.inventories[mine].ChangeAmount(555,1,false);
        twice.AttachGuestBag();
        Assert(ReferenceEquals(twice.pouch,twice.bag.inventories[key]) && twice.bag.inventories.Count==1 && twice.commerceNotice==null &&
            ((Bag)twice.pouch).GetAmount(44)==9 && ((Bag)twice.pouch).GetAmount(555)==1 && ((Bag)twice.pouch).TotalAmount==10,"an old and a new bag of one friend become one, with everything in it");
        twice.Disconnect();
        var torn=new Plugin(true);torn.bag.inventories[key]=new Bag(key);torn.bag.inventories[mine]=new Bag(mine);
        torn.bag.inventories[key].ChangeAmount(44,7,false);torn.bag.inventories[mine].ChangeAmount(44,2,false);torn.bag.inventories[mine].ChangeAmount(555,1,false);
        torn.bag.inventories[key].throwAfter=555;bool broke=false;
        try{torn.AttachGuestBag();}catch(System.Reflection.TargetInvocationException){broke=true;}
        Assert(broke && torn.pouch==null && torn.bag.inventories[key].TotalAmount==7 && torn.bag.inventories[mine].TotalAmount==3 && torn.bag.inventories[mine].GetAmount(44)==2,
            "a merge that fails half-way leaves both bags as they were");
        torn.AttachGuestBag();
        Assert(((Bag)torn.pouch).TotalAmount==10 && ((Bag)torn.pouch).GetAmount(44)==9,"trying again counts nothing twice");
        torn.Disconnect();
        var mixed=new Plugin(true);mixed.bag.inventories[key]=mixed.bag.inventories[900]=new Bag(key);mixed.bag.inventories[mine]=new Bag(mine);
        mixed.bag.inventories[mine].ChangeAmount(44,2,false);bool twin=false;
        try{mixed.AttachGuestBag();}catch(InvalidDataException){twin=true;}
        Assert(twin && mixed.bag.inventories[mine].TotalAmount==2 && mixed.bag.inventories[900].TotalAmount==0,"nothing is merged into a bag that is listed twice");
        mixed.Disconnect();
        Assert(File.Exists(lost.BagFile+".old"),"an older list beside a newer copy keeps the newer owners");File.Delete(lost.BagFile+".old");
        // Version 0.5.0 left the copy one friend behind.
        File.WriteAllText(lost.BagFile+".bak","# old copy\n");
        var fresh=new Plugin(true);fresh.AttachGuestBag();fresh.Disconnect();
        Assert(File.ReadAllText(lost.BagFile+".bak")==File.ReadAllText(lost.BagFile),"an outdated copy is brought up to date");
        Assert(!File.Exists(lost.BagFile+".old"),"nothing is set aside when no owner would be lost");
        File.WriteAllText(lost.BagFile+".bak","# before the loss\n"+(absentGuest+9)+" -777\n");
        File.SetAttributes(lost.BagFile+".bak",FileAttributes.ReadOnly);
        var locked=new Plugin(true);locked.AttachGuestBag();
        Assert(locked.pouch!=null,"a copy that cannot be written keeps nobody out");locked.Disconnect();
        File.SetAttributes(lost.BagFile+".bak",FileAttributes.Normal);File.Delete(lost.BagFile+".old");
        var after=new Plugin(true);after.AttachGuestBag();after.Disconnect();
        Assert(File.ReadAllText(lost.BagFile+".old")==(absentGuest+9)+" -777\n" && File.ReadAllText(lost.BagFile+".bak")==File.ReadAllText(lost.BagFile),"an owner known only to the copy is set aside before it is replaced");
        File.Delete(lost.BagFile+".old");
        // A list that was never finished was never used either.
        File.Delete(lost.BagFile);File.Delete(lost.BagFile+".bak");File.WriteAllText(lost.BagFile+".new","# half");
        var first=new Plugin(true);first.AttachGuestBag();
        Assert(first.pouch!=null && File.Exists(first.BagFile),"an unfinished first list does not lock the host out");
        first.Disconnect();File.WriteAllText(lost.BagFile,list);
        int absent=int.Parse(list.Split('\n').Single(x=>x.StartsWith(absentGuest+" ")).Split(' ')[1]);
        var rich=new Plugin(true);rich.bag.inventories[absent]=new Bag(absent);rich.bag.inventories[theirs]=new Bag(theirs);
        rich.bag.inventories[absent].ChangeAmount(44,int.MaxValue,false);rich.bag.inventories[theirs].ChangeAmount(44,1,false);
        rich.AttachGuestBag();
        Assert(rich.pouch!=null && rich.bag.inventories[theirs].GetAmount(44)==1,"bags of an absent friend that do not fit together keep nobody else out");
        rich.Disconnect();
        var heavy=new Plugin(true);heavy.bag.inventories[key]=new Bag(key);heavy.bag.inventories[mine]=new Bag(mine);bool both=false;
        heavy.bag.inventories[key].ChangeAmount(44,int.MaxValue,false);heavy.bag.inventories[mine].ChangeAmount(44,1,false);
        try{heavy.AttachGuestBag();}catch(InvalidDataException){both=true;}
        Assert(both && heavy.bag.inventories.Count==2 && heavy.bag.inventories[mine].GetAmount(44)==1,"two bags too large for one stay as they are");
        heavy.Disconnect();
        var shared=new Plugin(true);shared.bag.inventories[theirs]=shared.bag.specialInventories[0];bool alias=false;
        try{shared.AttachGuestBag();}catch(InvalidDataException){alias=true;}
        Assert(alias && shared.bag.inventories.ContainsKey(theirs),"a shared bag is never renamed");
        shared.Disconnect();
        var copied=new Plugin(true);copied.bag.inventories[mine]=copied.bag.inventories[900]=new Bag(mine);alias=false;
        try{copied.AttachGuestBag();}catch(InvalidDataException){alias=true;}
        Assert(alias && copied.bag.inventories[900].inventoryID==mine && copied.bag.inventories.ContainsKey(mine),"a bag listed twice is refused before anything changes");
        copied.Disconnect();
        var conflict=new Plugin(true);
        conflict.bag.inventories[key]=new Bag(key-1);
        bool rejected=false;
        try{conflict.AttachGuestBag();}catch(InvalidDataException){rejected=true;}
        Assert(rejected && conflict.bag.inventories[key].inventoryID==key-1,"conflicting native inventory ID rejected without replacement");
        conflict.Disconnect();
        RestartTests();
        TransferFailureTests();
        DepositRejoinTests();
    }
}
