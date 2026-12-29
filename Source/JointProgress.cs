using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
public partial class Plugin {
    static void InstallJointProgress(Assembly game,Harmony h){
        foreach(string type in new[]{"InventoryAmount","InventoryAmountRange","InventoryTotalAmount"}){
            var t=game.GetType("Service.Mission.MissionChecks.MissionCheck_"+type,true);
            h.Patch(AccessTools.Method(t,"CalculateCurrentAmount"),
                postfix:new HarmonyMethod(typeof(Plugin),type=="InventoryTotalAmount"?"TeamTotal":"TeamCount"));
        }
        var charge=game.GetType("Service.Mission.MissionActions.MissionAction_ChangeInventory",true);
        h.Patch(AccessTools.Method(charge,"Trigger"),prefix:new HarmonyMethod(typeof(Plugin),"MissionCost"));
    }
    bool TeamBags {get{return Playing && wire.Host && splitBags && hostPack!=null && pouch!=null;}}
    static bool CountsPlayer(object check){
        if(!self || !self.TeamBags)return false;
        var bags=(IList)Field(check,"inventories");
        return bags.Contains(self.hostPack) && !bags.Contains(self.pouch);
    }
    static int SafeSum(int a,int b){return (int)Math.Min(int.MaxValue,(long)a+b);}
    static void TeamCount(object __instance,ref int __result){
        if(CountsPlayer(__instance))
            __result=SafeSum(__result,Amount(self.pouch,(int)Prop(Field(__instance,"item"),"ItemID")));
    }
    static void TeamTotal(object __instance,ref int __result){
        if(CountsPlayer(__instance))__result=SafeSum(__result,(int)Prop(self.pouch,"TotalAmount"));
    }
    // For a hand-in that spends player items, spend the host's stock first and
    // cover only the remainder from the guest. Never redirect storage or rewards.
    static bool MissionCost(object __instance){
        if(!self || !self.TeamBags || Convert.ToInt32(Field(__instance,"inventoryType"))!=1)return true;
        int delta=(int)Field(__instance,"amount");
        if(delta>=0)return true;
        var journal=self.NewJournal();
        try{
            if(!self.HostBagCurrent || delta==int.MinValue)throw new InvalidOperationException("Invalid hand-in");
            int id=(int)Prop(Field(__instance,"item"),"ItemID");
            int host=journal.Watch(self.hostPack,id),missing=-delta-host;
            if(missing<=0)return true; // a host-only debit remains native
            int guest=journal.Watch(self.pouch,id);
            if(guest<missing)throw new InvalidOperationException("Insufficient team stock");
            Call(self.pouch,"ChangeAmount",id,-missing,false);
            if(Amount(self.pouch,id)!=guest-missing || Amount(self.hostPack,id)!=host)
                throw new InvalidOperationException("Guest hand-in failed");
            if(host>0)Call(self.hostPack,"ChangeAmount",id,-host,false);
            if(Amount(self.hostPack,id)!=0 || Amount(self.pouch,id)!=guest-missing)
                throw new InvalidOperationException("Host hand-in failed");
            self.nextState=0;
            return false;
        }catch(Exception error){return self.StockFailure("Hand-in",journal,error);}
    }
    // A manual drop can satisfy an outstanding collect goal only to the extent
    // that distinct units actually exist. Repeating a drop cannot increase that bound.
    static bool MissionPickup(object __instance,int __0,ref int __3,bool __4){
        if(CountRealPickup())return true;
        if(!self || self.applying || self.movingItems || self.hostStorageMove ||
           self.pick==null || !self.pick.Returned || self.pick.Item!=__0 || __3<=0 || __4 ||
           !self.Playing || !self.wire.Host || (int)Field(__instance,"count")<=0 ||
           Convert.ToInt32(Field(__instance,"checkFor"))==1 ||
           (int)Prop(Field(__instance,"item"),"ItemID")!=__0)return false;
        Bin bin;
        if(!self.bins.TryGetValue(-2,out bin) || Field(__instance,"inventory")!=bin.Inventory)return false;
        int stock=Amount(bin.Inventory,__0);
        if(self.TeamBags)stock=SafeSum(stock,Amount(self.pouch,__0));
        int already=(int)Field(Field(__instance,"saveData"),"currentCount");
        __3=Math.Min(__3,Math.Max(0,stock-Math.Max(0,already)));
        return __3>0;
    }
}
