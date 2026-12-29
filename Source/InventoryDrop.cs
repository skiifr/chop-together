using System;
using System.Collections;
using UnityEngine;

public partial class Plugin {
    // Only the normal player's inventory calls this handler. The original
    // equip callback runs first. Never act on chest, build or shop UI events.
    static void ReleasedInventoryItem(Component __instance,object __0,Vector3 __1){
        var p=self;
        if(!p || !p.TradeReady || p.offer!=null || !Application.isFocused ||
            !__instance || !__instance.gameObject.activeInHierarchy || p.queuedDrop!=null ||
            p.TradePending)return;
        try{
            var pos=(Vector2)__1;
            var area=Field(__instance,"inventoryArea") as RectTransform;
            if(!area || !area.gameObject.activeInHierarchy || RectTransformUtility.RectangleContainsScreenPoint(area,pos))return;
            if(!InsideWindow(pos.x,pos.y,Screen.width,Screen.height))return;
            var corners=new Vector3[4];
            if(Covers(area,pos,corners) || OnSlot(Field(__instance,"playerItemSlot") as Component,pos,corners))return;
            var slots=Field(__instance,"uniqueEquipmentSlots") as Array;
            if(slots==null)return;
            foreach(Component slot in slots)if(OnSlot(slot,pos,corners))return;
            var bag=Prop(__0,"Inventory");
            if(bag==null || !ReferenceEquals(bag,p.bins[-2].Inventory))return;
            int id=(int)Prop(Prop(__0,"ItemPrefab"),"ItemID");
            int count=Amount(bag,id);
            var row=__0 as Component;
            if(count<=0 || !CurrentRow(__instance,row,bag,id))return;
            // Wait until OnEndDrag has finished removing its drag graphic.
            p.queuedDrop=new DropRequest{session=p.wire,epoch=p.bagEpoch,item=id,count=count,bag=bag,owner=__instance,row=row,
                until=Time.unscaledTime+.6f};
        }catch(Exception e){p.Logger.LogWarning("Inventory drag cancelled · "+e.GetBaseException().Message);}
    }
    // The native inventory clears inventoryObjects on close and replaces a
    // row when its stack reaches zero. A new row with the same count is stale.
    static bool CurrentRow(Component owner,Component row,object bag,int item){
        return owner && owner.gameObject.activeInHierarchy && row && row.gameObject.activeInHierarchy &&
            ReferenceEquals(((IDictionary)Field(owner,"inventoryObjects"))[item],row) &&
            ReferenceEquals(Field(Field(owner,"data"),"playerInventory"),bag);
    }
    static bool Covers(RectTransform rect,Vector2 pos,Vector3[] corners){
        if(!rect)throw new InvalidOperationException("Missing inventory bounds");
        rect.GetWorldCorners(corners);
        float left=float.MaxValue,right=float.MinValue,top=float.MinValue,bottom=float.MaxValue;
        // The game's own OnInventoryItemDrop uses screen overlay coordinates.
        foreach(var point in corners){
            left=Math.Min(left,point.x);right=Math.Max(right,point.x);
            bottom=Math.Min(bottom,point.y);top=Math.Max(top,point.y);
        }
        return OnPanel(pos.x,pos.y,left,right,bottom,top);
    }
    static bool OnSlot(Component slot,Vector2 pos,Vector3[] corners){
        return slot && slot.gameObject.activeInHierarchy &&
            (Covers(Prop(slot,"DragDropArea") as RectTransform,pos,corners) ||
             Covers(slot.transform as RectTransform,pos,corners));
    }
    sealed class DropRequest{
        internal Wire session;internal int epoch,item,count;internal float until;internal object bag;
        internal Component owner,row;
    }
    DropRequest queuedDrop;
    void CompleteDrop(){
        var q=queuedDrop;queuedDrop=null;
        if(q==null || !Application.isFocused || Time.unscaledTime>q.until || !TradeReady)return;
        try{
            if(!CurrentRow(q.owner,q.row,q.bag,q.item) ||
                !CanRelease(q.session,wire,q.epoch,bagEpoch,q.bag,bins[-2].Inventory,q.count,Amount(bins[-2].Inventory,q.item),
                offer!=null,TradePending))return;
            if(!wire.Host)pendingTrade=Op.Drop;
            DropOne(q.item);
            if(Playing && wire.Host)TradeMessage(note);
        }catch(Exception e){Logger.LogWarning("Inventory release skipped · "+e.GetBaseException().Message);}
    }
    static void PauseClosing(Component __instance){
        if(self && self.menuOwner==__instance && self.page==MenuPage.Trade){
            self.RestoreTrade();
            self.page=MenuPage.Game;
            self.menuRefresh=0;
        }
    }
}
