using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

public partial class Plugin {
    float nextTool,nextPlacement,nextHostDrop,nextGuestDrop;
    int HeldId(){
        var hand=player.GetComponent(heldType);
        var item=hand?Field(hand,"item") as Component:null;
        return item?(int)Prop(item,"ItemID"):0;
    }
    static int ActionIndex(Component item,Component action){
        return Array.IndexOf((GameObject[])Field(item,"actions"),action.gameObject);
    }
    GameObject ValidAction(int tool,int index){
        if(!Live || !bins.ContainsKey(-2) || Amount(PartnerBag,tool)<1)return null;
        var item=(Component)Call(assets,"GetItemPrefab",tool);
        if(!item)return null;
        var list=(GameObject[])Field(item,"actions");
        return index>=0 && index<list.Length?list[index]:null;
    }
    int CurrentAction(Component action){
        var hand=player.GetComponent(heldType);
        var item=hand?Field(hand,"item") as Component:null;
        return item?ActionIndex(item,action):-1;
    }
    [ThreadStatic] static Component toolAction;
    static bool Damage(Component __instance,int __0,object __1,ref int __result){
        if(!self || self.link==null || self.wire==null || !target || __instance.gameObject!=target || __0>=0)return true;
        target=null;
        try{
            if(self.wire.Host || self.replaying || __instance.GetComponentInParent(self.playerType))return true;
            __result=(int)self.getHealth.Invoke(__instance,null);
            if(toolAction && self.CanRequest){
                int tool=self.HeldId(),index=self.CurrentAction(toolAction);
                if(index>=0){
                    self.Request(Op.Tool,w=>{
                        w.Write(self.NetworkId(__instance));w.Write(Model(__instance));w.Write(tool);w.Write(index);
                    });self.sent++;
                }
            }
            return false;
        }catch(Exception e){self.Fail(e);return !Guest;}
    }

    static void HealthResult(Component __instance,int __result,object __1){
        if(!self || !self.recording || !self.wire.Host || !__instance || __instance.GetComponentInParent(self.playerType))return;
        try{
            uint id=self.NetworkId(__instance);
            if(id==0 || self.unheard.Contains(id) || !self.Lookup(id))return;
            self.journal.Enqueue(new SceneChange{op=Change.Health,id=id,asset=Model(__instance),health=Math.Max(0,__result),kind=Convert.ToInt32(__1)});
        }catch(Exception e){self.Logger.LogWarning(e.GetBaseException().Message);}
    }
    // Building pieces can keep their pivot at the middle of the whole building.
    // Measure to the solid part a player can hit, never only to the pivot.
    bool InReach(Component wo){
        if(Vector3.Distance(wo.transform.position,remote)<=12)return true;
        foreach(var part in wo.gameObject.GetComponentsInChildren<Collider>(false))
            if(part.enabled && !part.isTrigger && part.bounds.SqrDistance(remote)<=144)return true;
        return false;
    }
    bool HostTool(BinaryReader r){
        if(Time.unscaledTime<nextTool)return false;
        var wo=Lookup(r.ReadUInt32());int asset=r.ReadInt32();
        var action=ValidAction(r.ReadInt32(),r.ReadInt32());
#if CT_HARNESS
        Logger.LogInfo("Tool target "+wo+" action "+action+" pose "+remote+" target "+(wo?wo.transform.position.ToString():"missing"));
#endif
        if(!wo || Despawning(wo) || !action || wo.GetComponentInParent(playerType) || Model(wo)!=asset || !InReach(wo))return false;
        var hp=wo.GetComponent(healthType);var tool=action.GetComponent(toolType);
        if(!hp || !tool || (int)getHealth.Invoke(hp,null)<=0)return false;
        // Calculate damage from the host's prefab and stats, never from peer-supplied damage.
        float delta=(int)Field(tool,"delta");object stat=Field(tool,"boostingStat");
        if(Convert.ToInt32(stat)!=0)delta*=(float)Call(Field(player,"playerService"),"GetStatValue",stat)*(float)Field(tool,"boostingStatFactor");
#if CT_HARNESS
        Logger.LogInfo("Tool stat "+stat+" delta "+delta);
#endif
        if(!(delta<=-1 && delta>=-100000))return false;
        nextTool=Time.unscaledTime+.09f;
#if CT_HARNESS
        uint hitId=NetworkId(hp);
        int before=(int)getHealth.Invoke(hp,null);
        int after=(int)change.Invoke(hp,new object[]{(int)delta,Field(tool,"changeType")});
        LabDamage(hitId,before,after);
#else
        change.Invoke(hp,new object[]{(int)delta,Field(tool,"changeType")});
#endif
        applied++;return true;
    }
    static bool PlaceRequest(Component __instance,GameObject __1,ref RaycastHit __2){
        if(!Guest || !self.Playing || !__1)return true;
        var cost=__instance.GetComponent(self.costType);
        if(!cost || (int)Field(cost,"deltaAmount")>=0)return true;
        try{
            int tool=self.HeldId(),index=self.CurrentAction(__instance);
            var pos=__2.point;var normal=__2.normal;
            if(index>=0)self.Request(Op.Place,w=>{
                w.Write(self.bagEpoch);w.Write(tool);w.Write(index);WritePosition(w,pos);WritePosition(w,normal);
            });
        }catch(Exception ex){self.Fail(ex);}
        return false;
    }
    static bool PlacementDebit(Component __instance,GameObject __1){
        if(!Guest || !self.Playing || (int)Field(__instance,"deltaAmount")>=0)return true;
        if(!__instance.GetComponent(self.placeType))self.AskUse(__instance,__1);
        return false;
    }
    // Eating, drinking and putting a held item into something. The host owns
    // both inventories, so it takes the item first. Only then does the guest
    // get the health or boost, which the guest's own game keeps.
    Type creditType,vitalType,boostType;
    readonly Queue<List<Component>> heldUses=new Queue<List<Component>>();
    bool applyingUse;
    float nextUse;
    Component HeldCost(Component part){
        if(part.GetComponent(placeType))return null;
        foreach(var cost in part.GetComponents(costType))if((int)Field(cost,"deltaAmount")<0)return cost;
        return null;
    }
    static bool HeldEffect(Component __instance){
        return !Guest || !self.Playing || self.applyingUse || !self.HeldCost(__instance);
    }
    void AskUse(Component cost,GameObject target){
        try{
            // One action can have several costs. The first one asks for all.
            if(HeldCost(cost)!=cost || !CanRequest || heldUses.Count>=4 || Time.unscaledTime<nextUse)return;
            int tool=HeldId(),index=CurrentAction(cost),asset=0;
            uint id=0;
            if(index<0)return;
            if(cost.GetComponent(creditType)){
                var store=target?target.GetComponent(inventoryType):null;
                id=store?NetworkId(store):0;
                if(id==0)return;
                asset=Model(store);
            }
            nextUse=Time.unscaledTime+.15f;
            var effects=new List<Component>(cost.GetComponents(vitalType));
            effects.AddRange(cost.GetComponents(boostType));
            heldUses.Enqueue(effects);
            Request(Op.Use,w=>{w.Write(bagEpoch);w.Write(tool);w.Write(index);w.Write(id);w.Write(asset);});
        }catch(Exception e){Fail(e);}
    }
    void UseReply(bool ok){
        if(heldUses.Count==0)return;
        var effects=heldUses.Dequeue();
        if(!ok)return;
        applyingUse=true;
        // The hand can hold something else by now. These two actions need only
        // their own settings and the player, not the item object.
        try{foreach(var effect in effects)Call(effect,"Use",player.gameObject,null,new RaycastHit());}
        catch(Exception e){Logger.LogWarning("Item effect: "+e.GetBaseException().Message);}
        finally{applyingUse=false;}
    }
    // Amounts come from the host's own prefab, never from the guest.
    static Dictionary<int,int> UseBill(Component[] parts,int sign){
        if(parts.Length>8)return null;
        var bill=new Dictionary<int,int>();
        foreach(var part in parts){
            int n=sign*(int)Field(part,"deltaAmount"),id=(int)Prop(Field(part,"itemPrefab"),"ItemID"),prior;
            if(n==0)continue;
            if(n<0 || n>1000)return null;
            bill.TryGetValue(id,out prior);bill[id]=prior+n;
        }
        return bill;
    }
    bool HostUse(BinaryReader r){
        if(movingItems || Time.unscaledTime<nextUse || r.ReadInt32()!=bagEpoch)return false;
        var action=ValidAction(r.ReadInt32(),r.ReadInt32());
        uint id=r.ReadUInt32();int asset=r.ReadInt32();
        if(!action || action.GetComponent(placeType) || action.GetComponent(toolType))return false;
        var spend=UseBill(action.GetComponents(costType),-1);
        var gain=UseBill(action.GetComponents(creditType),1);
        if(spend==null || gain==null || spend.Count==0 || (gain.Count==0)!=(id==0))return false;
        object bag=PartnerBag,box=null;
        Component store=null;
        if(id!=0){
            var wo=Lookup(id);
            if(!wo || Despawning(wo) || wo.GetComponentInParent(playerType) || !InReach(wo))return false;
            store=wo.GetComponent(inventoryType);
            if(!store || Model(store)!=asset)return false;
            box=Field(store,"inventory");
            if(box==null || box==bag || SharesHostBag(store))return false;
        }
        var bagBefore=new Dictionary<int,int>();var boxBefore=new Dictionary<int,int>();
        foreach(var line in spend){
            int have=Amount(bag,line.Key);
            if(have<line.Value)return false;
            bagBefore.Add(line.Key,have);
        }
        long filled=box==null?0:(int)Prop(box,"TotalAmount");
        foreach(var line in gain){
            int have=Amount(box,line.Key);
            filled+=line.Value;
            if(have>int.MaxValue-line.Value || filled>int.MaxValue)return false;
            boxBefore.Add(line.Key,have);
        }
        nextUse=Time.unscaledTime+.08f;
        movingItems=true;depositInventory=box;depositConsumed=false;
        bool given=false;
        try{
            foreach(var line in spend){
                Call(bag,"ChangeAmount",line.Key,-line.Value,false);
                if(Amount(bag,line.Key)!=bagBefore[line.Key]-line.Value)throw new InvalidOperationException("Item debit failed");
            }
            foreach(var line in gain){
                // An earlier line may have finished the thing it went into.
                if(!store || Despawning(store)){
                    if(given)break;
                    throw new InvalidOperationException("Target is gone");
                }
                given=true;
                Call(box,"ChangeAmount",line.Key,line.Value,false);
            }
            return true;
        }catch(Exception e){
            // A recipe that already used the item must not hand it back.
            bool spent=depositConsumed || (given && (!store || Despawning(store)));
            depositInventory=null;
            // Only what the target gave back may return, or items would double.
            if(!spent && (box==null || RestoreBalances(box,boxBefore)))RestoreBalances(bag,bagBefore);
            RepairTotal(bag);
            if(box!=null)RepairTotal(box);
            Logger.LogWarning("Item use "+(spent?"finished with an error: ":"rejected: ")+e.GetBaseException().Message);
            return spent;
        }finally{movingItems=false;depositInventory=null;depositConsumed=false;}
    }
    bool HostPlace(BinaryReader r){
        if(placementSpawns!=null || Time.unscaledTime<nextPlacement || r.ReadInt32()!=bagEpoch)return false;
        var action=ValidAction(r.ReadInt32(),r.ReadInt32());
        Vector3 pos=ReadPosition(r),normal=ReadPosition(r);
        if(!action || Vector3.Distance(pos,remote)>9 || Mathf.Abs(normal.sqrMagnitude-1)>.05f)return false;
        var place=action.GetComponent(placeType);var costs=action.GetComponents(costType);
        if(!place || costs.Length==0 || costs.Length>32)return false;
        var prefabs=(GameObject[])Field(place,"prefabs");
        if(prefabs==null || prefabs.Length==0 || prefabs.Length>16)return false;
        // Native placement can include local VFX beside the one persistent world object.
        GameObject prefab=null;
        foreach(var obj in prefabs){
            if(!obj || !obj.GetComponent(woType))continue;
            if(prefab || obj.GetComponent(playerType))return false;
            prefab=obj;
        }
        if(!prefab)return false;
        var bill=new Dictionary<int,int>();
        foreach(var cost in costs){
            int id=(int)Prop(Field(cost,"itemPrefab"),"ItemID"),n=-(int)Field(cost,"deltaAmount"),prior;
            bill.TryGetValue(id,out prior);
            if(n<1 || n>int.MaxValue-prior || Amount(PartnerBag,id)<n+prior)return false;
            bill[id]=prior+n;
        }
        // Occupied and missed attempts also consume the physics cooldown.
        nextPlacement=Time.unscaledTime+.25f;
        var origin=remote+Vector3.up*1.4f;
        Physics.SyncTransforms();
        RaycastHit hit;
        if(!Physics.Raycast(origin,(pos-origin).normalized,out hit,11,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
            || Vector3.Distance(hit.point,pos)>.75f)return false;
        var rot=(bool)Field(place,"alignRotationToSurfaceNormal")?Quaternion.LookRotation(hit.normal):Quaternion.identity;
        var range=(Vector2)Field(place,"scale");
        float k=range.x>0?range.x:1;
        var wo=prefab.GetComponent(woType);
        if(!ClearFootprint(prefab,hit.point,rot,k,false))return false;
        object bag=PartnerBag;
        var before=new Dictionary<int,int>();
        foreach(var line in bill){
            int count=Amount(bag,line.Key);
            if(count<line.Value)return false;
            before.Add(line.Key,count);
        }
        bool previous=movingItems;
        movingItems=true;
        placementSpawns=new List<Component>();
        try{
            foreach(var line in bill){
                Call(bag,"ChangeAmount",line.Key,-line.Value,false);
                if(Amount(bag,line.Key)!=before[line.Key]-line.Value)
                    throw new InvalidOperationException("Incomplete placement debit");
            }
            var created=Call(world,"CreateInstance",prefab,hit.point,rot,Vector3.one*k,null,
                (bool)Field(wo,"serializeWorldObject"),true,null);
            var component=created as Component;
            var placed=component?component.gameObject:created as GameObject;
            if(!placed && created!=null)placed=Field(created,"gameObject") as GameObject;
            if(!placed)throw new InvalidOperationException("Placement failed");
            var result=placed.GetComponent(woType);
            if(!result || !placementSpawns.Contains(result) || !waiting.Contains(result) ||
               destroying.Contains(result) || !placed.activeInHierarchy || Model(result)!=Model(wo) ||
               !ClearFootprint(placed,placed.transform.position,placed.transform.rotation,0,false))
                throw new InvalidOperationException("Invalid or obstructed placement");
            foreach(var line in bill)
                if(Amount(bag,line.Key)!=before[line.Key]-line.Value)
                    throw new InvalidOperationException("Placement balance changed");
            products.Add(result);
            foreach(var spawn in placementSpawns)births.Enqueue(spawn);
        }catch(Exception e){
            var failed=placementSpawns;
            placementSpawns=null;
            if(RemoveUnpublished(failed))RestoreBalances(bag,before);
            RepairTotal(bag);
            Logger.LogWarning("Placement rejected: "+e.GetBaseException().Message);return false;
        }finally{placementSpawns=null;movingItems=previous;}
        return true;
    }
    bool RemoveUnpublished(List<Component> failed){
            // Leave waiting intact until Gone, including deferred unregister.
            // No birth was queued, so the guest sees neither spawn nor removal.
            bool safeToRefund=true;
            for(int i=failed.Count-1;i>=0;i--){
                var spawn=failed[i];
                if(!spawn || !waiting.Contains(spawn) || destroying.Contains(spawn))continue;
                try{
                    HarmonyLib.AccessTools.Method(world.GetType(),"DestroyInstance",new[]{typeof(GameObject)})
                        .Invoke(world,new object[]{spawn.gameObject});
                }catch(Exception ex){Logger.LogWarning("Rollback: cleanup failed: "+ex.GetBaseException().Message);}
                if(spawn && waiting.Contains(spawn) && !destroying.Contains(spawn)){
                    // The service failed before accepting the despawn. Retire
                    // only this unpublished spawn, never a nearby object.
                    try{
                        spawn.gameObject.SetActive(false);
                        UnityEngine.Object.Destroy(spawn.gameObject);
                    }catch(Exception ex){
                        safeToRefund=false;
                        Logger.LogWarning("Rollback: cannot remove spawn, refund withheld: "+ex.GetBaseException().Message);
                    }
                }
            }
            return safeToRefund;
    }
    bool RestoreBalances(object bag,Dictionary<int,int> before){
            bool exact=true;
            // A native callback can throw before OR after changing its stack.
            // Re-read every balance before compensating, even on a retry.
            foreach(var line in before){
                for(int attempt=0;attempt<2;attempt++){
                    try{
                        int missing=line.Value-Amount(bag,line.Key);
                        if(missing==0)break;
                        Call(bag,"ChangeAmount",line.Key,missing,false);
                    }catch(Exception ex){Logger.LogWarning("Stock refund: "+ex.GetBaseException().Message);}
                }
                try{
                    if(Amount(bag,line.Key)!=line.Value){exact=false;Logger.LogWarning("Stock rollback incomplete for "+line.Key);}
                }catch(Exception ex){exact=false;Logger.LogWarning("Stock balance unavailable: "+ex.GetBaseException().Message);}
            }
            return exact;
    }
    void DropOne(int itemId){
        try{
            if(!wire.Host){
                Request(Op.Drop,w=>{w.Write(bagEpoch);w.Write(itemId);w.Write(Amount(bins[-2].Inventory,itemId));});
                return;
            }
            if(Time.unscaledTime<nextHostDrop){note="Wait before dropping again";return;}
            nextHostDrop=Time.unscaledTime+.2f;
            note=DropFrom(bins[-2].Inventory,itemId,player.transform.position,player.transform.forward)?"DROPPED ONE":"CHECK MATERIAL AND CLEAR SPACE";
        }catch(Exception e){Logger.LogWarning(e);note="Drop unavailable";}
    }
    bool HostDrop(BinaryReader r){
        if(!Live || offer!=null || r.ReadInt32()!=bagEpoch || Time.unscaledTime<nextGuestDrop)return false;
        int id=r.ReadInt32();
        if(!bins.ContainsKey(-2) || Amount(PartnerBag,id)!=r.ReadInt32())return false;
        nextGuestDrop=Time.unscaledTime+.2f;
        return DropFrom(PartnerBag,id,remote,Quaternion.Euler(0,heading,0)*Vector3.forward);
    }
    // The pointer chooses whether to release, never a network spawn position.
    // Keep the usual forward spot first, then look beside the player. Check
    // all candidates before debiting stock so there is only one spawn attempt.
    static bool ClearDrop(Vector3 start,Vector3 direction,float distance,out Vector3 spot){
        spot=start+direction*distance;
        const int mask=Physics.DefaultRaycastLayers;
        const QueryTriggerInteraction ignore=QueryTriggerInteraction.Ignore;
        return !Physics.Raycast(start,direction,distance,mask,ignore) &&
            !Physics.CheckSphere(spot,.2f,mask,ignore) &&
            Physics.Raycast(spot,Vector3.up*-1f,2.5f,mask,ignore);
    }
    static bool FindDropSpot(Vector3 start,Vector3 forward,out Vector3 spot){
        var right=new Vector3(forward.z,0,-forward.x);
        return ClearDrop(start,forward,1.6f,out spot) ||
            ClearDrop(start,right,1.2f,out spot) ||
            ClearDrop(start,right*-1f,1.2f,out spot) ||
            ClearDrop(start,forward*-1f,1.2f,out spot);
    }
    bool DropFrom(object bag,int id,Vector3 origin,Vector3 direction){
        if(Amount(bag,id)<1)return false;
        var item=(Component)Call(assets,"GetItemPrefab",id);
        if(!item || !(bool)Field(item,"isSellable") || (bool)Prop(item,"CanWield"))return false;
        Vector3 pos;
        if(!FindDropSpot(origin+Vector3.up,direction,out pos))return false;
        int before=Amount(bag,id);
        if(placementSpawns!=null || movingItems || !recording)return false;
        movingItems=true;
        try{
            Call(bag,"ChangeAmount",id,-1,false);
            if(Amount(bag,id)!=before-1)throw new InvalidOperationException("Drop debit refused");
            placementSpawns=new List<Component>();
            var result=(Component)Call(world,"CreateItemInstance",id,pos,Quaternion.identity,Vector3.one,null,true,true,null);
            var wo=result?result.GetComponent(woType):null;
            if(!wo || !placementSpawns.Contains(wo) || !waiting.Contains(wo) || destroying.Contains(wo))
                throw new InvalidOperationException("Missing drop spawn");
            var collectible=result.GetComponent(collectType);
            Set(collectible,"Amount",1);
            if((int)Prop(collectible,"Amount")!=1 || Amount(bag,id)!=before-1)
                throw new InvalidOperationException("Invalid drop balance");
            manualDrops.Add(collectible);
            foreach(var spawn in placementSpawns)births.Enqueue(spawn);
            nextState=0;
            return true;
        }catch(Exception e){
            var failed=placementSpawns;placementSpawns=null;
            if(failed==null || RemoveUnpublished(failed))
                RestoreBalances(bag,new Dictionary<int,int>{{id,before}});
            RepairTotal(bag);
            nextState=0;
            Logger.LogWarning("Drop rejected: "+e.GetBaseException().Message);
            return false;
        }finally{placementSpawns=null;movingItems=false;}
    }
}
