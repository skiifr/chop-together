using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object=UnityEngine.Object;

public partial class Plugin {
    object shop;
    static void CaptureShop(object __instance){if(self)self.shop=__instance;}
    class Bin {
        public object Inventory;
        public Component Owner;
        public int Asset,Token;
        // Dirty requests an authoritative repair, even if values match.
        public bool Dirty=true,Changed;
        public Dictionary<int,int> Baseline;
        public int BaselineToken;
    }
    readonly Dictionary<long,Bin> bins=new Dictionary<long,Bin>();
    readonly Dictionary<object,long> keys=new Dictionary<object,long>();
    readonly Dictionary<uint,Component> machines=new Dictionary<uint,Component>();
    bool indexDirty=true;
    int binSerial;
    float reindexAt,fullAt,earliestDelta;
    void Index(){
        if(!indexDirty && bins.Count>0 && Time.unscaledTime<reindexAt)return;
        reindexAt=Time.unscaledTime+3f;indexDirty=false;
        var previous=new Dictionary<long,Bin>(bins);
        bins.Clear();keys.Clear();machines.Clear();consumed.RemoveWhere(x=>!x);manualDrops.RemoveWhere(x=>!x);
        var inv=player.GetComponent(inventoryType);
        if(!inv)throw new Exception("Player inventory not found");
        var data=Field(Field(inv,"inventoryService"),"serviceData");
        foreach(DictionaryEntry pair in (IDictionary)Field(data,"specialInventories")){
            int type=Convert.ToInt32(pair.Key);
            if(type==3)continue; // keep equipment local
            long key=-1L-type;
            bins.Add(key,new Bin{Inventory=pair.Value});
            keys.Add(pair.Value,key);
        }
        if(!bins.ContainsKey(-1) || !bins.ContainsKey(-2))throw new Exception("Missing global or player inventory");
        foreach(Component owner in Object.FindObjectsOfType(inventoryType)){
            object bag=Field(owner,"inventory");
            if(bag==null)continue;
            long known;
            if(keys.TryGetValue(bag,out known)){
                if(known<0 && Rules.Storage(known))bins[known].Owner=owner;
                continue;
            }
            if((bool)Field(owner,"isSpecialInventory"))continue;
            long key=NetworkId(owner);
            if(key==0 || bins.ContainsKey(key))continue;
            bins.Add(key,new Bin{Inventory=bag,Owner=owner,Asset=Model(owner)});
            keys.Add(bag,key);
        }
        foreach(var pair in bins){
            Bin prior;
            if(previous.TryGetValue(pair.Key,out prior) && prior.Inventory==pair.Value.Inventory &&
                prior.Owner==pair.Value.Owner && prior.Asset==pair.Value.Asset){
                pair.Value.Token=prior.Token;
                pair.Value.Dirty=prior.Dirty;
                pair.Value.Changed=prior.Changed;
                pair.Value.Baseline=prior.Baseline;
                pair.Value.BaselineToken=prior.BaselineToken;
            }
            else pair.Value.Token=wire.Host?++binSerial:0;
        }
        foreach(Component c in Object.FindObjectsOfType(crafterType)){
            uint id=StationKey(c);
            if(id==BoardStation && machines.ContainsKey(id))machines[id]=null;
            else if(id!=0)machines[id]=c;
        }
    }
    static int Amount(object bag,int id){return (int)Call(bag,"GetAmount",id);}
    static void WriteBin(BinaryWriter w,object bag){
        var items=(IDictionary)Call(bag,"GetContent");
        w.Write(items.Count);
        foreach(DictionaryEntry item in items){w.Write((int)item.Key);w.Write((int)Field(item.Value,"amount"));}
    }
    static void UpdateBin(object bag,Dictionary<int,int> items){
        var existing=new List<int>();
        foreach(int id in ((IDictionary)Call(bag,"GetContent")).Keys)existing.Add(id);
        // Apply debits first so TotalAmount cannot overflow during reconciliation.
        foreach(int id in existing){
            int want; items.TryGetValue(id,out want);
            int delta=want-Amount(bag,id);
            if(delta<0)Call(bag,"ChangeAmount",id,delta,false);
        }
        foreach(var pair in items){
            int delta=pair.Value-Amount(bag,pair.Key);
            if(delta>0)Call(bag,"ChangeAmount",pair.Key,delta,false);
        }
    }
    // Absolute quantities make a repeated patch idempotent. A zero deletes
    // the stack. The initial baseline is a snapshot, not a collection event.
    internal event Action<long,int,int> OnInventoryChanged;
    int? stateEpoch;
    static Dictionary<int,int> Snapshot(object bag){
        var result=new Dictionary<int,int>();
        foreach(DictionaryEntry entry in (IDictionary)Call(bag,"GetContent")){
            int amount=(int)Field(entry.Value,"amount");
            if(amount!=0)result.Add((int)entry.Key,amount);
        }
        return result;
    }
    static Dictionary<int,int> Changes(Dictionary<int,int> before,Dictionary<int,int> after){
        var diff=new Dictionary<int,int>();
        foreach(var pair in after){
            int old;
            if(!before.TryGetValue(pair.Key,out old) || old!=pair.Value)diff.Add(pair.Key,pair.Value);
        }
        foreach(int id in before.Keys)if(!after.ContainsKey(id))diff.Add(id,0);
        return diff;
    }
    void NotifyStacks(long key,Dictionary<int,int> diff){
        var notify=OnInventoryChanged;
        if(notify==null || diff==null)return;
        foreach(var pair in diff){
            try{notify(key,pair.Key,pair.Value);}
            catch(Exception e){Logger.LogWarning("Inventory listener: "+e.Message);}
        }
    }
    // Wire.Write uses a seekable memory stream. Patch record counts in place
    // so unchanged bins and machines never need a second serialization pass.
    static void FinishCount(BinaryWriter w,long position,int count){
        long end=w.BaseStream.Position;
        w.BaseStream.Position=position;w.Write(count);w.BaseStream.Position=end;
    }
    bool WriteInventory(BinaryWriter w,long key,Bin b,bool full){
        object bag=key==-2?PartnerBag:b.Inventory;
        var current=DeltaEnabled || OnInventoryChanged!=null?Snapshot(bag):null;
        var before=stateEpoch==bagEpoch && b.BaselineToken==b.Token?b.Baseline:null;
        bool patch=DeltaEnabled && !full && !b.Dirty && before!=null;
        var diff=before!=null && (patch || OnInventoryChanged!=null)?Changes(before,current):null;
        b.Changed=b.Dirty=false;
        if(patch && diff.Count==0)return false;
        w.Write(key);w.Write(b.Asset);w.Write(b.Token);
        if(!DeltaEnabled)WriteBin(w,bag);
        else{
            var items=patch?diff:current;
            w.Write(patch?~items.Count:items.Count);
            foreach(var item in items){w.Write(item.Key);w.Write(item.Value);}
        }
        b.BaselineToken=b.Token;b.Baseline=current;
        NotifyStacks(key,diff);
        return true;
    }
    void WriteState(BinaryWriter w){
        Index();WriteTrade(w);earliestDelta=Time.unscaledTime+.125f;
        bool full=Time.unscaledTime>=fullAt || stateEpoch!=bagEpoch;
        if(full)fullAt=Time.unscaledTime+2f;
        foreach(var pair in bins){
            var b=pair.Value;
            if(pair.Key>0 && b.Owner && Field(b.Owner,"inventory")!=b.Inventory){indexDirty=true;break;}
        }
        if(indexDirty)Index();
        long position=w.BaseStream.Position;w.Write(0);
        int count=0;
        foreach(var pair in bins){
            var b=pair.Value;
            if(pair.Key>0 && !b.Owner)continue;
            if(!full && pair.Key!=-1 && pair.Key!=-2 && !b.Dirty && !b.Changed && b.BaselineToken==b.Token)continue;
            if(WriteInventory(w,pair.Key,b,full))count++;
        }
        FinishCount(w,position,count);
        WriteMachines(w,full || !DeltaEnabled);
        stateEpoch=bagEpoch;
    }
    static Dictionary<int,int> ReadStacks(BinaryReader r,bool delta,out bool patch){
        int count=r.ReadInt32();
        // Only negotiated peers interpret a complemented count as a patch.
        patch=delta && count<0;
        if(patch)count=~count;
        if(count<0 || count>4096)throw new InvalidDataException("Invalid stack count");
        var items=new Dictionary<int,int>();
        long total=0;
        for(int i=0;i<count;i++){
            int id=r.ReadInt32(),amount=r.ReadInt32();
            total+=amount;
            if(amount<0 || total>int.MaxValue || items.ContainsKey(id))throw new InvalidDataException("Invalid stack");
            items.Add(id,amount);
        }
        return items;
    }
    static Dictionary<int,int> MergeStacks(Dictionary<int,int> before,Dictionary<int,int> diff){
        var next=new Dictionary<int,int>(before);
        foreach(var pair in diff){
            if(pair.Value==0)next.Remove(pair.Key);
            else next[pair.Key]=pair.Value;
        }
        long total=0;
        foreach(int amount in next.Values)total+=amount;
        if(total>int.MaxValue || next.Count>4096)throw new InvalidDataException("Inventory overflow");
        return next;
    }
    void ApplyInventory(long key,Bin local,Dictionary<int,int> items,bool notify){
        var before=notify && OnInventoryChanged!=null?Snapshot(local.Inventory):null;
        UpdateBin(local.Inventory,items);
        if(before!=null)NotifyStacks(key,Changes(before,items));
    }
    void RepairIdleBag(long key){
        // Guest-native UI and mission paths can still write locally. Preserve
        // the original per-state correction without resending unchanged bags.
        var b=bins[key];
        if(b.Token!=0 && b.BaselineToken==b.Token && b.Baseline!=null)
            ApplyInventory(key,b,b.Baseline,true);
    }
    bool applying;
    void ReadState(BinaryReader r){
        Index();ReadTrade(r);skips=0;applying=true;
        try{
            if(stateEpoch!=bagEpoch){
                foreach(var b in bins.Values){b.Token=0;b.Baseline=null;}
                stateEpoch=bagEpoch;
            }
            int n=Rules.Count(r,16384);
            bool refreshed=false,walletSeen=false,packSeen=false;
            for(int i=0;i<n;i++){
                long key=r.ReadInt64();int asset=r.ReadInt32(),token=r.ReadInt32();
                if(key==-1)walletSeen=true;
                if(key==-2)packSeen=true;
                bool patch;
                var items=ReadStacks(r,DeltaEnabled,out patch);
                Bin local;
                // A live owner may have had its bag swapped since the last scene scan.
                // Never credit the detached bag or give it the new host token.
                if(key>0 && bins.TryGetValue(key,out local) && local.Owner && Field(local.Owner,"inventory")!=local.Inventory){
                    if(refreshed){skips++;continue;}
                    refreshed=true;indexDirty=true;Index();
                }
                if(!bins.TryGetValue(key,out local) || local.Asset!=asset || (key>0 && !local.Owner) || token==0){skips++;continue;}
                var before=local.Token==token && local.BaselineToken==token?local.Baseline:null;
                if(patch){
                    if(before==null){skips++;continue;}
                    items=MergeStacks(before,items);
                }
                ApplyInventory(key,local,items,before!=null);
                local.Token=local.BaselineToken=token;local.Baseline=items;
            }
            if(DeltaEnabled){
                if(!walletSeen)RepairIdleBag(-1);
                if(!packSeen)RepairIdleBag(-2);
            }
            n=Rules.Count(r,4096);
            for(int i=0;i<n;i++)ReadMachine(r);
        }finally{applying=false;}
        ResumeMove();
    }
    bool CanRequest {get{return Playing && !wire.Host && receivedState && Live && !applying;}}
    void Request(Op op,Action<BinaryWriter> write){
        if(!CanRequest){note="Waiting for host";return;}
        try{Send(op,write);ActionFeedback(op,0);note=op+" requested";}catch(Exception e){Fail(e);}
    }
    // Several transfer UI paths issue two ChangeAmount calls instead of TryToTransferAmount.
    class MovePair { public object first; public int id,delta; }
    MovePair move;
    bool hostStorageMove;
    static void BeginMove(){if(self && self.Playing && self.wire.Host)self.hostStorageMove=true;if(Guest && !self.applying)self.move=new MovePair();}
    static void EndMove(){if(self){self.move=null;self.hostStorageMove=false;}}
    static bool CaptureDelta(object __instance,int __0,int __1){
        if(!self)return true;
        if(self.Playing && self.wire.Host){
            // A recipe can consume stock before its completion callback runs.
            // Never mint replacements if a later native listener then fails.
            if(__1<0 && ReferenceEquals(__instance,self.depositInventory))self.depositConsumed=true;
            long key;Bin updated;
            if(self.splitBags && ReferenceEquals(__instance,self.pouch))key=-2;
            else if(!self.keys.TryGetValue(__instance,out key))key=0;
            if(self.bins.TryGetValue(key,out updated)){
                updated.Changed=true;
                self.nextState=Math.Min(self.nextState,self.earliestDelta);
            }
        }
        if(self.pick!=null && __1>0 && self.pick.Item==__0)self.pick.Added=true;
        var m=self.move;
        if(!Guest || m==null || self.applying)return true;
        if(m.first==null){m.first=__instance;m.id=__0;m.delta=__1;}
        else if(m.id==__0 && m.delta==-__1 && __1!=0){
            if(__1>0)self.AskMove(m.first,__instance,__0,__1);
            else self.AskMove(__instance,m.first,__0,-__1);
            self.move=null;
        }
        return false;
    }
    static bool Transfer(object __instance,int __0,int __1,object __2,ref bool __result){
        if(!Guest)return true;
        __result=false;
        if(!self.applying)self.AskMove(__instance,__2,__0,__1);
        return false;
    }
    Component storageUI,storageTitle;
    string originalStorageName,shownStorageName;
    float restoreStorageAt;
    static void StorageOpened(Component __instance){
        if(!Guest || !self.Playing)return;
        self.CloseStorage();
        self.indexDirty=true;
        self.storageUI=__instance;
        try{
            self.storageTitle=Field(__instance,"targetName") as Component;
            if(self.storageTitle)self.originalStorageName=(string)Prop(self.storageTitle,"text");
            var data=Field(__instance,"data");
            var owner=Field(data,"targetInventory") as Component;
            if(owner && Field(owner,"inventory")!=null){
                long key;
                if(!self.keys.TryGetValue(Field(owner,"inventory"),out key) || self.bins[key].Token==0)
                    self.MoveNotice("Waiting for storage sync");
            }
        }catch(Exception e){self.Logger.LogWarning(e.Message);}
    }
    static void StorageClosed(Component __instance){
        if(self && self.storageUI==__instance)self.CloseStorage();
    }
    void RestoreStorage(){
        try{
            if(storageTitle && shownStorageName!=null && (string)Prop(storageTitle,"text")==shownStorageName)
                Set(storageTitle,"text",originalStorageName);
        }catch(Exception e){Logger.LogWarning(e.Message);}
        shownStorageName=null;restoreStorageAt=0;
    }
    void CloseStorage(){
        RestoreStorage();storageUI=storageTitle=null;originalStorageName=null;pendingMove=null;
    }
    void MoveNotice(string message){
        note=message;
        if(!storageTitle || originalStorageName==null)return;
        try{
            shownStorageName=originalStorageName+"  ·  "+message;
            Set(storageTitle,"text",shownStorageName);restoreStorageAt=Time.unscaledTime+3;
        }catch(Exception e){Logger.LogWarning(e.Message);}
    }
    void StorageTick(float now){
        if(restoreStorageAt!=0 && now>=restoreStorageAt)RestoreStorage();
        if(pendingMove!=null && now>pendingMove.until){
            pendingMove=null;MoveNotice("Storage sync timed out");
        }
    }
    // Read the native selection before the UI writes either half of a transfer.
    // The current host already accepts Op.Move. No guest-side inventory edits.
    static bool MoveWhole(object __instance,object __0){return QuickStack(__instance,__0,false);}
    static bool MoveHalf(object __instance,object __0){return QuickStack(__instance,__0,true);}
    static bool QuickStack(object ui,object row,bool half){
        if(!Guest){BeginMove();return true;}
        try{
            var item=Prop(row,"ItemPrefab");
            if(!(bool)Call(ui,"CanMoveToTargetInventory",item)){self.MoveNotice("Item restricted");return false;}
            var data=Field(ui,"data");
            var left=Field(Field(data,"sourceInventory"),"inventory");
            var right=Field(Field(data,"targetInventory"),"inventory");
            var from=Prop(row,"Inventory");
            if(from!=left && from!=right){self.MoveNotice("Reopen storage");return false;}
            int id=(int)Prop(item,"ItemID"),n=Amount(from,id);
            self.AskMove(from,from==left?right:left,id,half && n>0?Math.Max(1,n/2):n);
        }catch(Exception e){return FallbackMove(e);}
        return false;
    }
    static bool OpenStack(object __instance,object __0,object __1,object __2){
        if(!Guest){BeginMove();return true;}
        try{
            int id=(int)Prop(__2,"ItemID");
            if(Amount(__0,id)!=1){BeginMove();return true;} // vanilla quantity picker
            if((bool)Call(__instance,"CanMoveToTargetInventory",__2))self.AskMove(__0,__1,id,1);
            else self.MoveNotice("Item restricted");
        }catch(Exception e){return FallbackMove(e);}
        return false;
    }
    static bool ConfirmStack(object __instance){
        if(!Guest){
            try{
                // The game always moves at least one. The friend may have taken
                // the last one while this window was open.
                if(self && self.Playing && Amount(Field(__instance,"sourceInventory"),(int)Prop(Field(__instance,"itemPrefab"),"ItemID"))<1){
                    self.MoveNotice("Already taken");
                    try{Call(__instance,"Hide");}catch(Exception e){self.Logger.LogWarning(e.GetBaseException().Message);}
                    return false;
                }
            }catch(Exception e){return FallbackMove(e);}
            BeginMove();return true;
        }
        try{
            int selected;
            if(!int.TryParse((string)Prop(Field(__instance,"inputField"),"text"),out selected) || selected<1){
                self.MoveNotice("Choose a positive amount");return false;
            }
            var from=Field(__instance,"sourceInventory");
            var to=Field(__instance,"targetInventory");
            int id=(int)Prop(Field(__instance,"itemPrefab"),"ItemID");
            self.AskMove(from,to,id,Math.Min(selected,Amount(from,id)));
        }catch(Exception e){return FallbackMove(e);}
        // Never repeat the transfer if closing the quantity picker fails.
        try{Call(__instance,"Hide");}catch(Exception e){self.Logger.LogWarning(e.Message);}
        return false;
    }
    static bool FallbackMove(Exception e){
        self.Logger.LogWarning("Storage UI fallback: "+e.GetBaseException().Message);
        BeginMove();return true;
    }
    sealed class BuildLine { public int item,amount,seen,cap; }
    // Vanilla rechecks button visibility on either inventory event, but only
    // paints ingredient amounts at open. Reuse each active native row.
    static void RefreshBuildRows(object __instance){
        if(!self || !self.Playing)return;
        try{
            var data=Field(__instance,"data");
            var target=Field(data,"targetInventory") as Component;
            var source=Field(data,"sourceInventory") as Component;
            if(!target || !source)return;
            var crafter=target.GetComponent(self.crafterType);
            if(!crafter)return;
            var bag=Field(source,"inventory");
            foreach(Component row in (IList)Field(__instance,"ingredients")){
                if(row && ReferenceEquals(Field(row,"crafter"),crafter))
                    Call(row,"Setup",Prop(row,"Ingredient"),null,crafter,bag);
            }
            self.ShareBuild(__instance,target,bag);
        }catch(Exception e){self.Logger.LogWarning("Build UI refresh: "+e.GetBaseException().Message);}
    }
    // The native button ignores the return value. Only the host performs the
    // actual transfers, including the final onAmountChanged that builds the site.
    static bool BuildDeposit(object __instance,ref bool __result){
        if(!Guest)return !self || !self.Playing || !self.HostPartBuild(__instance,ref __result);
        __result=false;
        if(!self.CanRequest){self.MoveNotice("Waiting for host");return false;}
        try{
            var data=Field(__instance,"data");
            object from=Field(Field(data,"sourceInventory"),"inventory");
            object to=Field(Field(data,"targetInventory"),"inventory");
            var lines=BuildLines(from,to,WindowCosts(__instance));
            if(lines.Count>0)self.AskMove(from,to,lines[0].item,lines[0].amount,lines);
            else self.MoveNotice("No materials needed from your bag");
        }catch(Exception e){self.MoveNotice("Reopen build site");self.Logger.LogWarning(e.GetBaseException().Message);}
        return false;
    }
    sealed class WaitingMove {
        public object from,to;
        public Component owner;
        public long a,b;
        public int item,n,seen,epoch,asset,sourceToken,targetToken;
        public float until;
        public List<BuildLine> build;
    }
    WaitingMove pendingMove;
    void AskMove(object from,object to,int item,int amount,List<BuildLine> build=null){
        if(!CanRequest){MoveNotice("Waiting for host");return;}
        if(from==null || to==null || from==to || amount<=0){MoveNotice("Invalid transfer");return;}
        long a,b;
        if(!keys.ContainsKey(from) || !keys.ContainsKey(to)){
            // The menu may be open on storage added since our last three-second scan.
            indexDirty=true;Index();
        }
        if(!keys.TryGetValue(from,out a) || !keys.TryGetValue(to,out b)){
            MoveNotice("Storage not indexed. Reopen it.");
            Logger.LogWarning("Storage move stopped. Open inventory has no matching world object.");
            return;
        }
        int seen=Amount(from,item);
        if(!Rules.Transfer(a,b,amount,seen,(int)Prop(to,"TotalAmount"))){
            MoveNotice(amount>seen?"Stock changed":"Unsupported storage");
            return;
        }
        var box=bins[a==-2?b:a];
        // One stack dragged into a build site is a deposit of that material.
        // The host refuses an ordinary transfer into a site.
        if(a==-2 && build==null && box.Owner && box.Owner.GetComponent(siteCrafter)){
            var station=box.Owner.GetComponent(crafterType);
            var costs=station?RecipeCosts(Prop(station,"CurrentRecipe")):null;
            int cap;
            if(costs==null || !costs.TryGetValue(item,out cap)){MoveNotice("Not needed here");return;}
            amount=Math.Min(amount,cap-Amount(to,item));
            if(amount<=0){MoveNotice("Materials already supplied");return;}
            build=new List<BuildLine>{new BuildLine{item=item,amount=amount,seen=seen,cap=cap}};
        }
        if(!box.Owner || Field(box.Owner,"inventory")!=box.Inventory){
            MoveNotice("Storage changed. Reopen it.");return;
        }
        if(pendingMove!=null && Time.unscaledTime<=pendingMove.until){MoveNotice("Waiting for storage sync");return;}
        pendingMove=null;
        if(bins[a].Token==0 || bins[b].Token==0){
            pendingMove=new WaitingMove{from=from,to=to,a=a,b=b,owner=box.Owner,asset=box.Asset,
                sourceToken=bins[a].Token,targetToken=bins[b].Token,
                item=item,n=amount,seen=seen,epoch=bagEpoch,build=build,until=Time.unscaledTime+4};
            MoveNotice("Waiting for storage sync");return;
        }
        if(build!=null)SendBuild(a,b,build);
        else SendMove(a,b,item,amount,seen);
    }
    void ResumeMove(){
        var m=pendingMove;if(m==null)return;
        Bin src,dst;
        if(!CanRequest || Time.unscaledTime>m.until || bagEpoch!=m.epoch || !m.owner ||
           !bins.TryGetValue(m.a,out src) || !bins.TryGetValue(m.b,out dst) ||
           src.Inventory!=m.from || dst.Inventory!=m.to || Amount(m.from,m.item)!=m.seen){
            pendingMove=null;MoveNotice("Storage changed or timed out. Try again.");return;
        }
        var box=m.a==-2?dst:src;
        if(box.Owner!=m.owner || box.Asset!=m.asset || Field(m.owner,"inventory")!=box.Inventory ||
           (m.sourceToken!=0 && m.sourceToken!=src.Token) || (m.targetToken!=0 && m.targetToken!=dst.Token)){
            pendingMove=null;MoveNotice("Storage replaced. Reopen it.");return;
        }
        if(src.Token==0 || dst.Token==0)return;
        pendingMove=null;
        if(m.build!=null)SendBuild(m.a,m.b,m.build);
        else SendMove(m.a,m.b,m.item,m.n,m.seen);
    }
    bool depositPending,depositComplete,depositConsumed;
    GameObject depositSite;
    object depositInventory;
    partial void ObserveDepositCompletion(GameObject caller){
        if(depositSite!=null && caller==depositSite)depositComplete=true;
    }
    void SendBuild(long a,long b,List<BuildLine> lines){
        if(a!=-2 || b<=0 || lines.Count>64){MoveNotice("Reopen build site");return;}
        if(depositPending){MoveNotice("Deposit pending");return;}
        var batch=new List<BuildLine>();
        foreach(var line in lines){
            if(Amount(bins[a].Inventory,line.item)!=line.seen){
                MoveNotice("Stock changed. Try again.");return;
            }
            int needed=line.cap-Amount(bins[b].Inventory,line.item);
            if(needed<=0)continue;
            line.amount=Math.Min(needed,line.amount);
            batch.Add(line);
        }
        if(batch.Count==0){MoveNotice("Materials already supplied");return;}
        depositPending=true;
        Request(Op.BuildDeposit,w=>{
            w.Write(a);w.Write(b);
            w.Write(bins[a].Asset);w.Write(bins[b].Asset);w.Write(bins[a].Token);w.Write(bins[b].Token);
            w.Write(bagEpoch);w.Write(batch.Count);
            foreach(var line in batch){
                w.Write(line.item);w.Write(line.amount);w.Write(line.seen);w.Write(line.cap);
            }
        });
        if(depositPending)MoveNotice("Deposit pending");
    }
    void DepositReply(bool ok){
        if(!depositPending)return;
        depositPending=false;
        MoveNotice(ok?"Deposit accepted":"Deposit stopped. Check site");
        CommerceNotice(note);
    }
    // UIInventoryTransferBuildObject reads the selected recipe's input.
    // Resolve the same selection independently on the host.
    static Dictionary<int,int> RecipeCosts(object recipe){
        var input=recipe==null?null:Field(recipe,"input") as Array;
        if(input==null || input.Length==0 || input.Length>256)return null;
        var costs=new Dictionary<int,int>();
        foreach(var part in input){
            int id=(int)Prop(Field(part,"item"),"ItemID"),n=(int)Field(part,"amount");
            if(n<=0)return null;
            int old;costs.TryGetValue(id,out old);
            costs[id]=checked(old+n);
        }
        return costs;
    }
    // Such a site would also use up what the host carries.
    bool SharesHostBag(Component store){
        var auto=splitBags?store.GetComponent(siteCrafter):null;
        if(!auto)return false;
        var station=Field(auto,"crafter") as Component;
        var inputs=station?Prop(station,"InputInventories") as IList:null;
        return inputs==null || inputs.Contains(hostPack);
    }
    bool AuthorizedBuild(Component station,Bin target,List<BuildLine> lines){
        var auto=target.Owner.GetComponent(siteCrafter);
        if(!auto || (Field(auto,"crafter") as Component)!=station || (Field(auto,"inventory") as Component)!=target.Owner)return false;
        var inputs=Prop(station,"InputInventories") as IList;
        if(inputs==null || !inputs.Contains(target.Inventory) || (splitBags && inputs.Contains(hostPack)))return false;
        var recipe=Prop(station,"CurrentRecipe");
        if(recipe==null || StationRecipe(station,RecipeId(recipe))!=recipe ||
           !(bool)Call(Field(station,"recipeService"),"IsRecipeUnlocked",recipe))return false;
        var costs=RecipeCosts(recipe);
        if(costs==null)return false;
        foreach(var line in lines){
            int n;
            if(!costs.TryGetValue(line.item,out n) || n!=line.cap)return false;
        }
        return true;
    }
    // Native TryToTransferAmount credits the site first. A completion
    // listener can throw before that routine ever debits the player.
    void DepositMaterial(object from,object to,BuildLine line){
        bool prior=movingItems;movingItems=true;
        try{
            Call(from,"ChangeAmount",line.item,-line.amount,false);
            if(Amount(from,line.item)!=line.seen-line.amount)
                throw new InvalidOperationException("Material debit failed");
            Call(to,"ChangeAmount",line.item,line.amount,false);
        }finally{movingItems=prior;}
    }
    bool HostBuildDeposit(BinaryReader r){
        // Always send an authoritative correction, even for a declined batch.
        fullAt=nextState=0;
        var journal=NewJournal();
        try{
            long a=r.ReadInt64(),b=r.ReadInt64();
            Bin src,dst;
            if(!Live || !FreshPose || a!=-2 || b<=0 || b>uint.MaxValue ||
               !bins.TryGetValue(a,out src) || !bins.TryGetValue(b,out dst) ||
               src.Asset!=r.ReadInt32() || dst.Asset!=r.ReadInt32() || src.Token==0 || dst.Token==0 ||
               src.Token!=r.ReadInt32() || dst.Token!=r.ReadInt32() || r.ReadInt32()!=bagEpoch ||
               (splitBags && (pouch==null || !HostBagCurrent)))return false;
            var station=Station((uint)b,dst.Asset);
            if(!station || !dst.Owner || dst.Owner.gameObject!=station.gameObject ||
               Despawning(dst.Owner) ||
               Field(dst.Owner,"inventory")!=dst.Inventory || !InReach(dst.Owner))return false;
            int count=Rules.Count(r,64);
            if(count==0 || r.BaseStream.Length-r.BaseStream.Position!=16*count)return false;
            object from=PartnerBag,to=dst.Inventory;
            var lines=new List<BuildLine>();
            var ids=new HashSet<int>();
            int total=(int)Prop(to,"TotalAmount");
            for(int i=0;i<count;i++){
                var line=new BuildLine{item=r.ReadInt32(),amount=r.ReadInt32(),seen=r.ReadInt32(),cap=r.ReadInt32()};
                if(!ids.Add(line.item) || line.cap<=0 || line.amount>line.cap || line.amount<=0 ||
                   line.amount>line.seen || journal.Watch(from,line.item)!=line.seen)return false;
                int present=journal.Watch(to,line.item);
                line.amount=Math.Max(0,Math.Min(line.amount,line.cap-present));
                if(line.amount>0 && !Rules.Transfer(a,b,line.amount,line.seen,total))return false;
                total+=line.amount;
                lines.Add(line);
            }
            if(!AuthorizedBuild(station,dst,lines))return false;
            return SpendOnSite(from,to,dst.Owner,station,lines,journal);
        }catch(Exception error){return StockFailure("Deposit",journal,error);}
    }
    // Shared by both players' deposits. The journal already watches every line.
    bool SpendOnSite(object from,object to,Component owner,Component station,List<BuildLine> lines,StockJournal journal){
        try{
            depositSite=station.gameObject;depositInventory=to;depositComplete=depositConsumed=false;
            foreach(var line in lines){
                if(line.amount==0)continue;
                int id=line.item,before=Amount(to,id);
                if(!owner || Despawning(owner) || Field(owner,"inventory")!=to ||
                   Amount(from,id)!=line.seen || before>line.cap-line.amount)
                    throw new InvalidOperationException("Material transfer failed");
                DepositMaterial(from,to,line);
                // The last native onAmountChanged may already have consumed
                // ingredients, triggered rewards and scheduled destruction.
                if(depositComplete)return true;
                if(!owner || Despawning(owner) || Amount(to,id)<before+line.amount)depositConsumed=true;
                if(depositConsumed || Amount(from,id)!=line.seen-line.amount || Amount(to,id)!=before+line.amount)
                    throw new InvalidOperationException("Material transfer mismatch");
            }
            return true;
        }catch(Exception error){
            bool reversible=!depositComplete && !depositConsumed;
            depositInventory=null;
            return StockFailure("Deposit",journal,error,reversible);
        }finally{depositSite=null;depositInventory=null;depositComplete=depositConsumed=false;}
    }
    void SendMove(long a,long b,int item,int amount,int seen){
        Request(Op.Move,w=>{
            w.Write(a);w.Write(b);w.Write(item);w.Write(amount);
            w.Write(bins[a].Asset);w.Write(bins[b].Asset);w.Write(bins[a].Token);w.Write(bins[b].Token);
            w.Write(seen);w.Write(bagEpoch);
        });
    }
    bool HostMove(BinaryReader r){
        long a=r.ReadInt64(),b=r.ReadInt64();int item=r.ReadInt32(),n=r.ReadInt32();
        // Return both authoritative bins on refusal, including corrections
        // for guest-only drift that cannot appear in a host-side diff.
        bool accepted=TryHostMove(r,a,b,item,n);
        Bin changed;
        if(bins.TryGetValue(a,out changed)){changed.Changed=true;if(!accepted)changed.Dirty=true;}
        if(bins.TryGetValue(b,out changed)){changed.Changed=true;if(!accepted)changed.Dirty=true;}
        return accepted;
    }
    bool TryHostMove(BinaryReader r,long a,long b,int item,int n){
        Bin src,dst;
        // A reused world ID must never redirect a request to a new chest.
        if(!Live || !bins.TryGetValue(a,out src) || !bins.TryGetValue(b,out dst) ||
           src.Asset!=r.ReadInt32() || dst.Asset!=r.ReadInt32() ||
           src.Token!=r.ReadInt32() || dst.Token!=r.ReadInt32())return false;
        object source=a==-2?PartnerBag:src.Inventory, destination=b==-2?PartnerBag:dst.Inventory;
        int available=Amount(source,item);
        if(available!=r.ReadInt32() || bagEpoch!=r.ReadInt32() ||
           !Rules.Transfer(a,b,n,available,(int)Prop(destination,"TotalAmount")))return false;
        var box=a==-2?dst:src;
        if(!box.Owner || Despawning(box.Owner) || !InReach(box.Owner) ||
           Field(box.Owner,"inventory")!=box.Inventory)return false;
        if(r.BaseStream.Position!=r.BaseStream.Length ||
           (a==-2 && box.Owner.GetComponent(siteCrafter)))return false;
        return Handoff(source,destination,item,n);
    }
    // The ordered world channel and nonces scope one outstanding order and one
    // replayable receipt to this session. A reconnect never retries an order.
    int buySequence,pendingBuy,lastBuy,lastBuyEpoch;
    Dictionary<int,int> pendingCart,lastCart;
    object pendingShop;
    object[] pendingRows;
    ShopReceipt lastReceipt;
    bool reviewPurchase;
    float receiptDue,commerceUntil;
    string commerceNotice;
    string CommerceStatus(float now){
        if(pendingBuy!=0)return now<receiptDue?"Order pending":"Unconfirmed · Check with host";
        if(now<commerceUntil)return commerceNotice;
        if(reviewPurchase)return "Shop paused · Check orders before reconnecting";
        return depositPending?"Deposit pending":null;
    }
    void CommerceNotice(string message){
        note=commerceNotice=message;commerceUntil=Time.unscaledTime+5;
    }
    void ResetCommerce(){
        if(pendingBuy!=0){
            CommerceNotice("Unconfirmed order · Check with host before buying again");
            Logger.LogWarning(note);
        }else{commerceUntil=0;commerceNotice=null;}
        buySequence=pendingBuy=lastBuy=lastBuyEpoch=0;
        pendingCart=lastCart=null;pendingRows=null;pendingShop=null;
        lastReceipt=null;reviewPurchase=depositPending=depositComplete=depositConsumed=false;
        depositSite=null;depositInventory=null;
        receiptDue=0;
    }
    static bool SameCart(Dictionary<int,int> left,Dictionary<int,int> right){
        if(left==null || right==null || left.Count!=right.Count)return false;
        foreach(var line in left){
            int n;
            if(!right.TryGetValue(line.Key,out n) || n!=line.Value)return false;
        }
        return true;
    }
    static bool Purchase(object __instance,ref bool __result){
        if(!Guest)return true;
        __result=false;
        if(!self.CanRequest){self.note="Waiting for host";return false;}
        if(self.pendingBuy!=0 || self.reviewPurchase){self.note=self.CommerceStatus(Time.unscaledTime);return false;}
        var cart=new Dictionary<int,int>();
        try{
            var list=(IList)Field(__instance,"cartItems");
            if(list.Count<1 || list.Count>64)return false;
            foreach(var line in list){
                int n=(int)Prop(line,"Amount");
                if(n<1 || n>9999)return false;
                cart.Add((int)Prop(Prop(line,"Item"),"ItemID"),n);
            }
            self.pendingRows=new object[list.Count];list.CopyTo(self.pendingRows,0);
        }catch(Exception e){self.CommerceNotice("Review cart");self.Logger.LogWarning(e.Message);return false;}
        self.pendingShop=__instance;
        self.pendingCart=cart;
        self.pendingBuy=checked(++self.buySequence);
        self.receiptDue=Time.unscaledTime+6;
        self.Request(Op.Buy,w=>{
            w.Write(self.pendingBuy);w.Write(self.bagEpoch);w.Write(cart.Count);
            foreach(var line in cart){w.Write(line.Key);w.Write(line.Value);}
        });
        return false;
    }
    void HostBuy(BinaryReader r){
        int id=r.ReadInt32(),epoch=r.ReadInt32();
        Dictionary<int,int> lines;
        try{lines=Rules.Items(r,64);}
        catch(InvalidDataException){return;}
        if(id<=0 || r.BaseStream.Position!=r.BaseStream.Length)return;
        if(id==lastBuy){
            if(epoch!=lastBuyEpoch || !SameCart(lines,lastCart))return;
        }else{
            if(id!=lastBuy+1)return;
            lastBuy=id;lastCart=lines;lastBuyEpoch=epoch;
            lastReceipt=new ShopReceipt();
            if(shop!=null && Live && epoch==bagEpoch && !reviewPurchase){
                try{
                    object money=Field(shop,"moneyService"),assets=Field(shop,"assetService");
                    lastReceipt=ShopReceipt.Submit(lines,item=>{
                        if(!(bool)Call(shop,"IsItemUnlocked",item))return -1;
                        var prefab=Call(assets,"GetItemPrefab",item);
                        return prefab==null?-1:(int)Prop(prefab,"BuyValue");
                    },()=>(int)Call(money,"Get"),n=>Call(money,"Change",n),item=>{
                        var order=Call(shop,"GetOrder",item);
                        if(order==null)return 0;
                        return (int)Field(order,"itemID")==item?(int)Field(order,"count"):-1;
                    },(item,n)=>Call(shop,"Order",item,n));
                    if(lastReceipt.warning!=null)RepairTotal(Field(money,"globalInventory"));
                }catch(Exception error){lastReceipt.warning=error.GetBaseException().Message;}
            }
            if(lastReceipt.warning!=null)Logger.LogWarning("Shop #"+id+" · "+lastReceipt.warning);
            if(lastReceipt.status==OrderStatus.Review)reviewPurchase=true;
            CommerceNotice(ReceiptText(lastReceipt.status,lastReceipt.charged));
            nextState=fullAt=0;
        }
        Send(Op.BuyReceipt,w=>{w.Write(id);w.Write((byte)lastReceipt.status);w.Write(lastReceipt.charged);});
    }
    static string ReceiptText(OrderStatus status,int charged){
        if(status==OrderStatus.Rejected)return "Order rejected · Check cart";
        if(status==OrderStatus.Review)return charged<0?"Check orders and balance":"Check orders · Charged "+charged;
        return "Order paid · "+charged;
    }
    // The synchronous button handler clears a paid cart. It may become
    // disabled as soon as the wallet syncs, so finish on the receipt. A
    // reopened shop, changed quantities or replaced rows belong to a new cart.
    bool ClearPaidCart(){
        var rows=(IList)Field(pendingShop,"cartItems");
        if(rows.Count!=pendingRows.Length)return false;
        for(int i=0;i<rows.Count;i++){
            if(!ReferenceEquals(rows[i],pendingRows[i]))return false;
            int id=(int)Prop(Prop(rows[i],"Item"),"ItemID"),n;
            if(!pendingCart.TryGetValue(id,out n) || n!=(int)Prop(rows[i],"Amount"))return false;
        }
        Call(pendingShop,"ClearCartItems");
        Call(pendingShop,"UpdateCartValue");
        return true;
    }
    void ReadBuyReceipt(BinaryReader r){
        int id=r.ReadInt32();var status=(OrderStatus)r.ReadByte();int charged=r.ReadInt32();
#if CT_HARNESS
        LabReceipt(id,status,charged);
#endif
        if(id==0 || id!=pendingBuy || status>OrderStatus.Review || charged< -1 ||
           (status==OrderStatus.Confirmed && charged<0) || (status==OrderStatus.Rejected && charged!=0) ||
           r.BaseStream.Position!=r.BaseStream.Length)return;
        string message=ReceiptText(status,charged);
        if(status==OrderStatus.Confirmed){
            try{if(!ClearPaidCart())message+=" · Cart changed";}
            catch(Exception error){
                message+=" · Reopen shop";
                Logger.LogWarning("Paid cart UI: "+error.GetBaseException().Message);
            }
        }
        if(status==OrderStatus.Review)reviewPurchase=true;
        pendingBuy=0;pendingCart=null;pendingRows=null;pendingShop=null;
        ActionFeedback(Op.Buy,status==OrderStatus.Confirmed?1:2);
        CommerceNotice(message);
    }
}
