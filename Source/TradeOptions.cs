using System;
using System.Collections.Generic;
using UnityEngine;
public partial class Plugin {
    int tradeItem,tradePage,tradeAmount;
    bool tradeBrowse,tradeQuantity;
    float tradeNoticeUntil,tradeArmAt;
    Op? pendingTrade;
    bool awaitingTradeState;
    bool TradePending {get{return pendingTrade.HasValue || awaitingTradeState;}}
    int armedOffer,armedRev,armedItem,armedCount;
    int noticedOffer,noticedRev;
    float tradeSeenUntil;
    string tradeNotice;
    partial void ResetTradeInput(){
        tradeBrowse=tradeQuantity=false;tradeItem=tradePage=tradeAmount=armedOffer=armedRev=armedItem=armedCount=noticedOffer=noticedRev=0;tradeSeenUntil=0;
        tradeArmAt=tradeNoticeUntil=0;tradeNotice=null;
        pendingTrade=null;awaitingTradeState=false;queuedDrop=null;ResetTable();
    }
    void TradeMessage(string message,float seconds=1.1f){
        tradeNotice=message;tradeNoticeUntil=Time.unscaledTime+seconds;menuRefresh=0;
    }
    // Results and snapshots share the ordered reliable world channel. An
    // earlier snapshot can be in flight when the host receives our request.
    partial void TradeStateReceived(){
        if(!awaitingTradeState)return;
        awaitingTradeState=false;menuRefresh=0;
    }
    partial void TradeReply(Op result,bool ok){
        if(!wire.Host){
            if(pendingTrade!=result)return;
            pendingTrade=null;awaitingTradeState=true;
        }
        if(result==Op.Trade && GiftReply(ok))return;
        if(result==Op.Trade && !ok && tableOpen)TableNote("Stock or terms changed. Try again");
        if(result==Op.Drop)TradeMessage(ok?"DROPPED ONE":"CHECK ITEM AND CLEAR SPACE");
        else if(!ok)TradeMessage("OFFER EXPIRED OR STOCK CHANGED");
        else {tradeNoticeUntil=0;tradeArmAt=Time.unscaledTime+.35f;menuRefresh=0;}
    }
    bool TradeReady {get{return Playing && Live && (wire.Host || CanRequest) && bins.ContainsKey(-2) &&
        (!wire.Host || !splitBags || HostBagCurrent);}}
    // A click counts only for the session, bag, deal and stock it was drawn for.
    bool TradeAction(Wire session,int epoch,object bag,int token,int rev,int id,int count,Op operation=Op.Trade){
        if(page!=MenuPage.Trade || !atPause || !TradeReady || wire!=session || bagEpoch!=epoch ||
           !ReferenceEquals(bag,bins[-2].Inventory) || TradePending || queuedDrop!=null || Time.unscaledTime<tradeArmAt)return false;
        if(token==0?offer!=null:offer==null || offer.id!=token || offer.rev!=rev || Time.unscaledTime>=offer.until)return false;
        if(id!=0 && (id!=tradeItem || count<=0 || Amount(bins[-2].Inventory,id)!=count))return false;
        tradeQuantity=tradeBrowse=false;menuRefresh=0;tradeArmAt=Time.unscaledTime+.35f;
        if(!wire.Host)pendingTrade=operation;
        return true;
    }
    static string TradeLines(IEnumerable<KeyValuePair<int,int>> side,string none){
        string text="";int n=0;
        foreach(var line in side)if(n++<2)text+=(text==""?"":", ")+line.Value+" × "+TradeName(line.Key);
        return n==0?none:n>2?text+" +"+(n-2):text;
    }
    // One, five, ten, half and all, without repeats.
    static int NextAmount(int current,int count){
        int best=0;
        foreach(int step in new[]{1,5,10,count/2,count})
            if(step>current && step<=count && (best==0 || step<best))best=step;
        return best==0?1:best;
    }
    // Shown outside the menu when the partner changed or accepted the deal.
    string TradeNotice(float now){
        if(offer==null || wire==null)return null;
        bool mine=offer.Ready(wire.Host),theirs=offer.Ready(!wire.Host);
        if(offer.id!=noticedOffer || offer.rev!=noticedRev){
            noticedOffer=offer.id;noticedRev=offer.rev;tradeSeenUntil=now+10;
        }
        if(mine || now>=tradeSeenUntil && !theirs || offer.Side(!wire.Host).Count==0 && !theirs)return null;
        return (theirs?"Your partner accepted the trade":"Your partner wants to trade")+" · Press "+tradeKey;
    }
    void TradeOptions(float now,int slots,Action<string,Action> add){
        if(slots<4)throw new InvalidOperationException("Pause layout too small");
        var session=wire;
        int epoch=bagEpoch;
        add("BACK",()=>{
            if(tradeBrowse || tradeQuantity){tradeBrowse=tradeQuantity=false;menuRefresh=0;}
            else Go(MenuPage.Game);
        });
        if(!TradeReady || TradePending){add("WAITING FOR PARTNER",null);return;}
        if(now<tradeNoticeUntil){add(tradeNotice,null);return;}
        var bag=bins[-2].Inventory;
        if(session.Host && offer!=null){
            int before=offer.rev;
            TrimOffer();
            if(offer==null || offer.rev!=before)nextState=0;
        }else if(offer!=null && now>=offer.until)offer=null;
        int token=offer==null?0:offer.id,rev=offer==null?0:offer.rev;
        if(token!=armedOffer || rev!=armedRev){
            // New terms. Leave time to see them before Accept works again.
            if(token!=armedOffer)tradeQuantity=tradeBrowse=false;
            armedOffer=token;armedRev=rev;tradeArmAt=Math.Max(tradeArmAt,now+.6f);
        }
        var items=TradeKeys(bag);
        items.RemoveAll(k=>Amount(bag,k)<=0);
        if(offer!=null && !tradeBrowse && !tradeQuantity){
            DealRows(now,slots,add,session,epoch,bag,items);return;
        }
        if(items.Count==0){tradeBrowse=tradeQuantity=false;add("EMPTY BACKPACK",null);return;}
        if(!items.Contains(tradeItem)){tradeItem=items[0];if(tradeQuantity){tradeQuantity=false;menuRefresh=0;}}
        if(tradeBrowse){
            int size=slots-2, pages=(items.Count+size-1)/size;
            tradePage=Math.Min(tradePage,pages-1);
            for(int i=tradePage*size;i<items.Count && i<(tradePage+1)*size;i++){
                int key=items[i],put=0;
                if(offer!=null)offer.Side(session.Host).TryGetValue(key,out put);
                add((put>0?put+" OF ":"")+Amount(bag,key)+" × "+TradeName(key),()=>{
                    tradeItem=key;tradeBrowse=false;tradeQuantity=offer!=null;tradeAmount=0;
                    menuRefresh=0;tradeArmAt=Time.unscaledTime+.35f;
                });
            }
            if(pages>1)add("NEXT  "+(tradePage+1)+" / "+pages,()=>{tradePage=(tradePage+1)%pages;menuRefresh=0;});
            return;
        }
        int id=tradeItem,count=Amount(bag,id);
        if(id!=armedItem || count!=armedCount){
            armedItem=id;armedCount=count;tradeArmAt=Math.Max(tradeArmAt,now+.35f);tradeAmount=0;
        }
        if(tradeQuantity){QuantityRows(add,session,epoch,bag,token,rev,id,count);return;}
        add(count+" × "+TradeName(id)+(items.Count>1?"  ·  CHANGE":""),items.Count>1?(Action)(()=>{
            tradePage=items.IndexOf(id)/(slots-2);tradeBrowse=true;menuRefresh=0;
        }):null);
        if(splitBags){
            add("OFFER",()=>{tradeQuantity=true;tradeAmount=0;tradeArmAt=Time.unscaledTime+.35f;menuRefresh=0;});
            var gift=HelpGift();
            if(gift.Count!=0){
                var parts=new List<KeyValuePair<int,int>>();
                foreach(var line in gift)parts.Add(new KeyValuePair<int,int>(line.item,line.count));
                add("GIVE FOR BUILD  "+TradeLines(parts,""),()=>{
                    // Work the list out again. Stock can change after drawing.
                    var now2=HelpGift();
                    if(now2.Count!=0 && TradeAction(session,epoch,bag,0,0,0,0))TradeCommand(TradeCmd.Offer,now2.ToArray());
                });
                if(slots==4)return;
            }
        }
        add("DROP ONE",()=>{
            if(!TradeAction(session,epoch,bag,0,0,id,count,Op.Drop))return;
            DropOne(id);
            if(Playing && wire.Host)TradeMessage(note);
        });
    }
    void QuantityRows(Action<string,Action> add,Wire session,int epoch,object bag,int token,int rev,int id,int count){
        int put=0;
        if(offer!=null)offer.Side(session.Host).TryGetValue(id,out put);
        if(tradeAmount<1 || tradeAmount>count)tradeAmount=put>0?Math.Min(put,count):1;
        int amount=tradeAmount;
        add(amount+" OF "+count+" × "+TradeName(id)+(count>1?"  ·  MORE":""),count>1?(Action)(()=>{
            tradeAmount=NextAmount(amount,count);menuRefresh=0;
        }):null);
        add(token==0?"OFFER  "+amount:put>0?"CHANGE TO  "+amount:"ADD  "+amount,()=>{
            if(TradeAction(session,epoch,bag,token,rev,id,count))TradeCommand(TradeCmd.Offer,new TradeLine(id,amount,count));
        });
        if(put>0)add("TAKE OUT",()=>{
            if(TradeAction(session,epoch,bag,token,rev,id,count))TradeCommand(TradeCmd.Offer,new TradeLine(id,0,count));
        });
    }
    void DealRows(float now,int slots,Action<string,Action> add,Wire session,int epoch,object bag,List<int> items){
        int token=offer.id,rev=offer.rev;
        bool mine=offer.Ready(session.Host),theirs=offer.Ready(!session.Host);
        string give=TradeLines(offer.Side(session.Host),"NOTHING"),get=TradeLines(offer.Side(!session.Host),"NOTHING");
        Action edit=items.Count==0?(Action)null:()=>{
            tradePage=0;tradeBrowse=true;menuRefresh=0;tradeArmAt=Time.unscaledTime+.35f;
        };
        if(slots==4)add("GIVE "+give+"  ·  GET "+get,edit);
        else{
            add("YOU GIVE  "+give+(edit==null?"":"  ·  CHANGE"),edit);
            add("YOU GET  "+get,null);
        }
        if(mine)add("ACCEPTED · WAITING FOR PARTNER",null);
        else add(theirs?"ACCEPT · PARTNER IS READY":"ACCEPT",()=>{
            if(TradeAction(session,epoch,bag,token,rev,0,0))TradeCommand(TradeCmd.Accept);
        });
        add("CANCEL  "+Math.Max(0,(int)Math.Ceiling(offer.until-now))+"s",
            ()=>{if(TradeAction(session,epoch,bag,token,rev,0,0))TradeCommand(TradeCmd.Cancel);});
    }
}
