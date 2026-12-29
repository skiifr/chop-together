using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

public partial class Plugin {
    // The minigame picker uses the factory's production recipe for both its
    // ingredient check and click. A host snapshot can replace it between the
    // two. Give just this guest UI its own selection, scoped to one station.
    Component workshopPicker,workshopStation;
    object workshopJob;
    static object WorkshopRead(Component station,Component picker){
        if(Guest && self.workshopPicker==picker && self.workshopStation==station)
            return self.workshopJob;
        return Prop(station,"CurrentRecipe");
    }
    static void WorkshopSelect(Component station,object recipe,Component picker){
        if(!Guest){Call(station,"SetCurrentRecipe",recipe);return;}
        self.workshopPicker=picker;self.workshopStation=station;self.workshopJob=recipe;
    }
    // Leave the native ingredient checks, unlock filtering, puzzle setup and
    // final Craft request intact. Only redirect these four UI methods' calls.
    static IEnumerable<CodeInstruction> WorkshopCalls(IEnumerable<CodeInstruction> instructions){
        foreach(var ins in instructions){
            var m=ins.operand as MethodInfo;
            if(ins.opcode!=OpCodes.Callvirt || m==null || m.DeclaringType.FullName!="WorldObjects.Useables.Crafter" ||
                (m.Name!="get_CurrentRecipe" && m.Name!="SetCurrentRecipe")){
                yield return ins;continue;
            }
            bool read=m.Name=="get_CurrentRecipe";
            // Preserve branch targets on the first instruction of the replacement.
            ins.opcode=OpCodes.Ldarg_0;ins.operand=null;
            yield return ins;
            yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Plugin),read?"WorkshopRead":"WorkshopSelect"));
            if(read)yield return new CodeInstruction(OpCodes.Castclass,m.ReturnType);
        }
    }
    static bool HostTick(){return !Guest;}
    static int RecipeId(object o){return o==null?0:(int)Call(o,"GetAssetID");}
    static object Recipe(Component c,int id){
        if(id==0)return null;
        var assets=Field(c,"assetService");
        if(assets==null)return null;
        try{return Call(assets,"GetRecipe",id);}
        // AssetService throws for unresolved IDs. The next snapshot retries.
        catch(System.Reflection.TargetInvocationException){return null;}
    }
    class Entry {
        public int recipe,amount,skip,current;
        public bool unlimited,onFail;
        public Entry(BinaryReader r){
            recipe=r.ReadInt32();amount=r.ReadInt32();unlimited=r.ReadBoolean();
            skip=r.ReadInt32();current=r.ReadInt32();onFail=r.ReadBoolean();
        }
        public static void Write(BinaryWriter w,object item){
            w.Write((int)Field(item,"recipeAssetID"));w.Write((int)Prop(item,"Amount"));
            w.Write((bool)Prop(item,"UnlimitedAmount"));w.Write((int)Prop(item,"MoveToNextQueueAfterCraftAmount"));
            w.Write((int)Prop(item,"MoveToNextQueueAfterCraftAmountCurrent"));w.Write((bool)Prop(item,"MoveToNextQueueAfterTrying"));
        }
        public void Apply(object item){
            Set(item,"Amount",amount);Set(item,"UnlimitedAmount",unlimited);
            Set(item,"MoveToNextQueueAfterCraftAmount",skip);
            Set(item,"MoveToNextQueueAfterCraftAmountCurrent",current);Set(item,"MoveToNextQueueAfterTrying",onFail);
        }
    }
    // The scene may retire a native ID between inventory index scans. A
    // dictionary hit alone must never authorize a debit or a queue update.
    readonly List<Component> stationParts=new List<Component>(2);
    // The board mission instantiates its own station independently on each
    // PC. While that step runs, reserve a key for its unique station. Its owner must
    // still be present locally for every read, craft and bench interaction.
    const uint BoardStation=uint.MaxValue;
    uint StationKey(Component c){
        uint local=NetworkId(c);
        if(local==0 || local==BoardStation)return 0;
        return boardAssembly && Model(c)==-1255342439?BoardStation:local;
    }
    bool OwnsStation(uint id,Component c){
        if(!c || id==0 || Despawning(c) || StationKey(c)!=id)return false;
        var owner=Lookup(id==BoardStation?NetworkId(c):id);
        if(!owner || owner.gameObject!=c.gameObject)return false;
        owner.GetComponents(crafterType,stationParts);
        bool unique=stationParts.Count==1 && stationParts[0]==c;
        stationParts.Clear();
        return unique;
    }
    Component Station(uint id,int asset){
        Component c;
        return machines.TryGetValue(id,out c) && OwnsStation(id,c) && Model(c)==asset?c:null;
    }
    void WriteMachine(BinaryWriter w,Component c,bool includeTimer=true){
        w.Write(Model(c));w.Write(RecipeId(Prop(c,"CurrentRecipe")));
        if(includeTimer)w.Write((float)Prop(c,"CurrentCraftTimer"));
        w.Write((bool)Prop(c,"AutoCraft"));
        var auto=c.GetComponent(autoType);
        w.Write(auto!=null);
        if(!auto)return;
        var queue=(IList)Prop(auto,"RecipeQueue");
        w.Write(queue.IndexOf(Prop(auto,"CurrentRecipeQueueEntry")));
        w.Write(queue.Count);
        foreach(var e in queue)Entry.Write(w,e);
    }
    void AddMachineHashes(BuildingLedger ledger){
        // Read the live queue, never the most recently received frame. Native
        // UI edits and incomplete snapshot applications must remain observable.
        using(var frame=new MemoryStream())
        using(var scratch=new BinaryWriter(frame)){
            foreach(var pair in machines){
                if(!OwnsStation(pair.Key,pair.Value))continue;
                frame.SetLength(0);
                WriteMachine(scratch,pair.Value,false);
                ulong hash=14695981039346656037UL;
                var data=frame.GetBuffer();
                for(int i=0;i<frame.Length;i++)hash=BuildingLedger.Mix(hash,data[i]);
                ledger.Add(pair.Key,Model(pair.Value),-2,hash);
            }
        }
    }
    readonly Dictionary<uint,byte[]> machineFrames=new Dictionary<uint,byte[]>();
    static bool SameFrame(byte[] previous,MemoryStream frame){
        if(previous.Length!=frame.Length)return false;
        var bytes=frame.GetBuffer();
        for(int i=0;i<previous.Length;i++)if(previous[i]!=bytes[i])return false;
        return true;
    }
    void WriteMachines(BinaryWriter w,bool full){
        if(full)machineFrames.Clear();
        long position=w.BaseStream.Position;w.Write(0);
        int count=0;
        // Compare the whole native representation, including queue options
        // and timer bits. Reuse scratch space for every machine in this tick.
        using(var frame=new MemoryStream())
        using(var scratch=new BinaryWriter(frame)){
            foreach(var pair in machines){
                if(!OwnsStation(pair.Key,pair.Value)){machineFrames.Remove(pair.Key);continue;}
                if(!DeltaEnabled){
                    w.Write(pair.Key);WriteMachine(w,pair.Value);count++;continue;
                }
                frame.SetLength(0);WriteMachine(scratch,pair.Value);
                byte[] last;
                if(machineFrames.TryGetValue(pair.Key,out last) && SameFrame(last,frame))continue;
                byte[] data=frame.ToArray();
                machineFrames[pair.Key]=data;
                w.Write(pair.Key);w.Write(data);count++;
            }
        }
        FinishCount(w,position,count);
    }
    void ReadMachine(BinaryReader r){
        uint id=r.ReadUInt32();int asset=r.ReadInt32(),recipe=r.ReadInt32();
        float time=r.ReadSingle();bool running=r.ReadBoolean();
        int index=-1;Entry[] entries=null;
        if(r.ReadBoolean()){
            index=r.ReadInt32();entries=new Entry[Rules.Count(r,512)];
            if(index < -1 || index>=entries.Length)throw new InvalidDataException("Queue index");
            for(int i=0;i<entries.Length;i++)entries[i]=new Entry(r);
        }
        var c=Station(id,asset);
        if(!c){indexDirty=true;skips++;return;}
        var auto=c.GetComponent(autoType);
        if((entries!=null)!=(auto!=null) || !(Math.Abs(time)<1e8f)){skips++;return;}
        var selected=Prop(c,"CurrentRecipe");
        if(RecipeId(selected)!=recipe){
            selected=Recipe(c,recipe);
            if(RecipeId(selected)!=recipe){skips++;return;}
        }
        if(entries!=null){
            var queue=(IList)Prop(auto,"RecipeQueue");
            bool rebuild=queue.Count!=entries.Length;
            for(int i=0;!rebuild && i<entries.Length;i++)
                rebuild=(int)Field(queue[i],"recipeAssetID")!=entries[i].recipe;
            if(rebuild){
                // Removing the last entry also clears CurrentRecipe in vanilla.
                // Resolve the full replacement before touching the existing queue.
                var jobs=new object[entries.Length];
                for(int i=0;i<entries.Length;i++){
                    jobs[i]=Recipe(c,entries[i].recipe);
                    if(jobs[i]==null || RecipeId(jobs[i])!=entries[i].recipe){skips++;return;}
                }
                for(int i=queue.Count-1;i>=0;i--)Call(auto,"RemoveQueueEntry",queue[i]);
                for(int i=0;i<entries.Length;i++){
                    var e=entries[i];
                    Call(auto,"CreateQueueEntry",jobs[i],e.amount,e.unlimited,e.skip,e.onFail);
                }
            }
            for(int i=0;i<entries.Length;i++)entries[i].Apply(queue[i]);
            if(queue.IndexOf(Prop(auto,"CurrentRecipeQueueEntry"))!=index)Call(auto,"SetCurrentQueueEntry",index);
        }
        if(Prop(c,"CurrentRecipe")!=selected)Call(c,"SetCurrentRecipe",selected);
        Set(c,"AutoCraft",running);Set(c,"CurrentCraftTimer",time);
    }
    static bool CraftRequest(Component __instance,object __0,ref bool __result){
        if(!Guest)return true;
        __result=false;
        if(self.CanRequest && __instance && __0!=null){
            uint id=self.StationKey(__instance);
            int asset=Model(__instance),wanted=RecipeId(__0);
            if(self.Station(id,asset)==__instance && StationRecipe(__instance,wanted)!=null)
                self.Request(Op.Craft,w=>{w.Write(id);w.Write(asset);w.Write(wanted);w.Write(self.bagEpoch);});
        }
        return false;
    }
    static object StationRecipe(Component c,int wanted){
        if(wanted==0)return null;
        var book=Field(c,"recipes");
        var recipes=book==null?null:Prop(book,"AllRecipes") as Array;
        if(recipes==null)return null;
        foreach(var candidate in recipes)if(RecipeId(candidate)==wanted)return candidate;
        return null;
    }
    // The vanilla workbench sends the recipe in its preview, which can differ
    // from the station's automatic production selection. Resolve it on the host.
    bool HostCraft(BinaryReader r){
        long bytes=r.BaseStream.Length-r.BaseStream.Position;
        if(bytes!=16 && (bytes!=12 || BuildingSync))return false;
        uint station=r.ReadUInt32();
        int asset=r.ReadInt32(),wanted=r.ReadInt32();
        if(!FreshPose || (bytes==16 && r.ReadInt32()!=bagEpoch))return false;
        var c=Station(station,asset);
        if(!c || !(Vector3.Distance(remote,c.transform.position)<=12))return false;
        var recipe=StationRecipe(c,wanted);
        if(recipe==null || !(bool)Call(Field(c,"recipeService"),"IsRecipeUnlocked",recipe))return false;
        // Keep shared station bins and their normal debit order. Substitute only
        // the guest's private bag for the player slot during this synchronous call.
        var inputs=Prop(c,"InputInventories") as Array;
        if(inputs==null || inputs.Length==0 || (splitBags && (!HostBagCurrent || pouch==null)))return false;
        var local=(Array)inputs.Clone();
        var unique=new HashSet<object>();
        for(int i=0;i<local.Length;i++){
            object bag=local.GetValue(i);
            long key;Bin bin;
            if(bag==null || !keys.TryGetValue(bag,out key) || !bins.TryGetValue(key,out bin) ||
               !ReferenceEquals(bin.Inventory,bag) || (key>0 && (!bin.Owner || Despawning(bin.Owner) ||
               !ReferenceEquals(Field(bin.Owner,"inventory"),bag))))return false;
            if(splitBags && ReferenceEquals(bag,hostPack))local.SetValue(bag=pouch,i);
            if(!unique.Add(bag))return false;
        }
        var slot=AccessTools.Field(c.GetType(),"_inputInventories");
        if(slot==null)return false;
        slot.SetValue(c,local);
        try{
            if(!(bool)Call(c,"HasAllIngredients",recipe))return false;
            bool done=(bool)Call(c,"Craft",recipe);
            if(done){fullAt=0;nextState=0;}
            return done;
        }catch{
            foreach(var bag in unique)RepairTotal(bag);
            throw;
        }finally{if(c)slot.SetValue(c,inputs);}
    }
    static void WritePosition(BinaryWriter w,Vector3 v){w.Write(v.x);w.Write(v.y);w.Write(v.z);}
    static Vector3 ReadPosition(BinaryReader r){
        var v=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
        if(!(v.sqrMagnitude<1e11f))throw new InvalidDataException("Invalid position");
        return v;
    }
    class Pick {
        public int Item;
        public Vector3 Position;
        public uint Id;
        public bool Added,Returned;
        public void Write(BinaryWriter w){w.Write(Item);w.Write(Id);WritePosition(w,Position);}
    }
    Pick pick;
    readonly HashSet<Component> manualDrops=new HashSet<Component>();
    bool accepted;
    readonly HashSet<Component> consumed=new HashSet<Component>();
    void ClearFactory(){
        workshopPicker=workshopStation=null;workshopJob=null;
        machineFrames.Clear();stateEpoch=null;fullAt=earliestDelta=0;indexDirty=true;
        consumed.Clear();pick=null;move=null;pendingMove=null;hostStorageMove=false;bins.Clear();keys.Clear();machines.Clear();
    }
    // Step 07 makes five independent pickups in each world. Native IDs
    // differ. Only those five parts at the rock use this pickup-only key.
    const uint BoardPickup=uint.MaxValue-1;
    static bool BoardPart(int item,Vector3 pos){
        switch(item){
            case 106836953:case -775971571:case 600270922:case -41646836:case 421825172:
                return Vector3.Distance(pos,new Vector3(337.5f,102f,315.5f))<=4f;
            default:return false;
        }
    }
    uint PickupKey(Component c,int item,Vector3 pos){
        uint id=NetworkId(c);
        if(!boardAssembly || id==0 || id>=0x80000000 || !BoardPart(item,pos) || Model(c)!=item ||
           manualDrops.Contains(c))return id;
        var owner=Lookup(id);
        return owner && owner.GetComponent(collectType)==c?BoardPickup:id;
    }
    Component BoardPickupAt(int item,Vector3 pos){
        if(!boardAssembly || !BoardPart(item,pos))return null;
        Component found=null;
        foreach(Component c in Object.FindObjectsOfType(collectType)){
            if(!c || Vector3.Distance(c.transform.position,pos)>.75f || Model(c)!=item ||
                (int)Prop(c,"ItemID")!=item || PickupKey(c,item,c.transform.position)!=BoardPickup)continue;
            if(found)return null;
            found=c;
        }
        return found?Lookup(NetworkId(found)):null;
    }
    static bool Collect(Component __instance,GameObject __0){
        if(!self || !self.Playing || !self.player || self.player.gameObject!=__0)return true;
        try{
            if(self.consumed.Contains(__instance) || self.Despawning(__instance))return false;
            var p=new Pick{Item=(int)Prop(__instance,"ItemID"),Position=__instance.transform.position};
            p.Id=self.PickupKey(__instance,p.Item,p.Position);
            if(!self.wire.Host){self.Request(Op.Pickup,p.Write);return false;}
            p.Returned=self.manualDrops.Contains(__instance);self.pick=p;
        }catch(Exception e){self.Fail(e);return !Guest;}
        return true;
    }
    static void Collected(Component __instance){
        if(!self || self.pick==null)return;
        var p=self.pick;self.pick=null;
        if(!p.Added || !self.Playing)return;
        self.manualDrops.Remove(__instance);self.consumed.Add(__instance);
        self.accepted=true;
        try{self.Send(Op.Removed,p.Write);}catch(Exception e){self.Fail(e);}
    }
    Component FindPick(BinaryReader r,bool host){
        int item=r.ReadInt32();uint id=r.ReadUInt32();var pos=ReadPosition(r);
        if(host && (!Live || Vector3.Distance(remote,pos)>12))return null;
        var obj=id==BoardPickup?BoardPickupAt(item,pos):Lookup(id);
        if(!obj || Despawning(obj))return null;
        Component c=obj.GetComponent(collectType);
        if(!c || consumed.Contains(c) || (int)Prop(c,"ItemID")!=item ||
            (host && Vector3.Distance(c.transform.position,remote)>8))return null;
        return c;
    }
    bool HostPickup(BinaryReader r){
        var c=FindPick(r,true);
        if(!c)return false;
        accepted=false;
        GuestCollect(c);
        return accepted;
    }
    void RemovePickup(BinaryReader r){
        var c=FindPick(r,false);
        if(!c)return;
        consumed.Add(c);
        var service=Field(c,"worldObjectService");
        AccessTools.Method(service.GetType(),"DestroyInstance",new[]{typeof(GameObject)}).Invoke(service,new object[]{c.gameObject});
    }
}
