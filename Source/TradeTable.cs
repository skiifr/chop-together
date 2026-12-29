using System;
using System.Collections.Generic;
using UnityEngine;

// The rules behind the picture trade window and the hand-over key. TableView
// draws it. The host still checks every change like any other trade request.
public partial class Plugin {
    // One key, two meanings. A tap opens the trade window. Holding it hands
    // over materials, but only while there is something to hand over.
    internal sealed class TapHold {
        internal const float Hold=.5f;
        bool was=true,done=true;
        float start;
        internal float Progress {get;private set;}
        // 0 nothing, 1 tap, 2 hold
        internal int Step(bool down,float now,bool canHold){
            int result=0;
            if(down && !was){start=now;done=!canHold;if(done)result=1;}
            else if(down && !done && canHold && now-start>=Hold){done=true;result=2;}
            else if(!down && was && !done){done=true;result=1;}
            was=down;
            Progress=down && !done && canHold?Math.Min(1,(now-start)/Hold):0;
            return result;
        }
        // Ignore a press that began in another window.
        internal void Reset(){was=done=true;Progress=0;}
    }
    const int BagSlots=20;
    static readonly int[] TableSteps={1,10,int.MaxValue};
    bool tableOpen,nativeUi;
    float tableHold,tableSend,tableArm,tableNoteUntil;
    int tablePage,tableStep,tableOffer,tableRev;
    string tableNote,tradeKey="T";
    // Clicks collect here and go out together, so quick clicking neither
    // floods the host nor gets lost while a reply is on its way.
    readonly SortedDictionary<int,int> tableDraft=new SortedDictionary<int,int>(),tableSent=new SortedDictionary<int,int>();
    Offer tableDeal;
    readonly Dictionary<int,int> tableExpect=new Dictionary<int,int>();
    TradeLine[] handing;

    // The game asks this before it moves the player, shows the cursor or opens
    // the pause menu. The short tail keeps the same Esc from doing both.
    static void HoldControls(ref bool __result){
        if(!self)return;
        self.nativeUi=__result;
        if(self.tableOpen || Time.unscaledTime<self.tableHold)__result=true;
    }
    void TableNote(string text,float seconds=2.5f){tableNote=text;tableNoteUntil=Time.unscaledTime+seconds;}
    bool OpenTable(float now){
        if(tableOpen || !TradeReady || !splitBags)return false;
        tableOpen=true;tablePage=0;tableDeal=null;tableNote=null;
        tableDraft.Clear();tableSent.Clear();
        tableOffer=offer==null?0:offer.id;tableRev=offer==null?0:offer.rev;
        tableArm=now+.35f;
        return true;
    }
    // The deal itself stays open, so either player can look around and return.
    void CloseTable(float now){
        if(!tableOpen)return;
        tableOpen=false;tableHold=now+.2f;
        tableDraft.Clear();tableSent.Clear();tableDeal=null;tableExpect.Clear();
    }
    void ResetTable(){
        CloseTable(Time.unscaledTime);
        tableHold=0;handing=null;tableNote=null;tableStep=0;
    }
    // What the window shows on this player's side, including clicks on the way.
    int TableAmount(int id){
        int n;
        if(tableDraft.TryGetValue(id,out n))return n;
        if(TradePending && tableSent.TryGetValue(id,out n))return n;
        if(offer!=null)offer.Side(wire.Host).TryGetValue(id,out n);
        return n;
    }
    SortedDictionary<int,int> TableMine(){
        var side=offer==null?new SortedDictionary<int,int>():new SortedDictionary<int,int>(offer.Side(wire.Host));
        if(TradePending)foreach(var line in tableSent)side[line.Key]=line.Value;
        foreach(var line in tableDraft)side[line.Key]=line.Value;
        foreach(int id in new List<int>(side.Keys))if(side[id]<=0)side.Remove(id);
        return side;
    }
    bool TablePut(int id,bool give,bool all){
        if(!tableOpen || !TradeReady)return false;
        int have=Amount(bins[-2].Inventory,id),now=TableAmount(id),step=all?int.MaxValue:TableSteps[tableStep];
        int next=give?(step>=have-now?have:now+step):(step>=now?0:now-step);
        if(next==now)return false;
        if(give && now==0 && TableMine().Count>=Offer.Lines){TableNote("At most "+Offer.Lines+" kinds of items");return false;}
        tableDraft[id]=next;
        tableSend=Math.Max(tableSend,Time.unscaledTime+.12f);
        return true;
    }
    bool TableAccept(int id,int rev){
        if(!tableOpen || !TradeReady || TradePending || tableDraft.Count!=0 || Time.unscaledTime<tableArm ||
           offer==null || offer.id!=id || offer.rev!=rev || offer.Ready(wire.Host))return false;
        if(!wire.Host)pendingTrade=Op.Trade;
        TradeCommand(TradeCmd.Accept);
        return true;
    }
    bool TableCancel(){
        if(!tableOpen)return false;
        if(offer!=null){
            if(!TradeReady || TradePending)return false;
            if(!wire.Host)pendingTrade=Op.Trade;
            TradeCommand(TradeCmd.Cancel);
        }
        CloseTable(Time.unscaledTime);
        return true;
    }
    void TableStep(float now){
        if(!tableOpen)return;
        if(!Playing || !splitBags || !bins.ContainsKey(-2)){CloseTable(now);return;}
        if(!TradeReady)return;
        if(wire.Host && offer!=null){
            int before=offer.rev;
            TrimOffer();
            if(offer==null || offer.rev!=before)nextState=0;
        }else if(offer!=null && now>=offer.until)offer=null;
        WatchDeal();
        int id=offer==null?0:offer.id,rev=offer==null?0:offer.rev;
        // New terms. Leave time to see them before Accept works again.
        if(id!=tableOffer || rev!=tableRev){tableOffer=id;tableRev=rev;tableArm=now+.6f;}
        if(TradePending)return;
        tableSent.Clear();
        if(tableDraft.Count==0 || now<tableSend)return;
        var bag=bins[-2].Inventory;
        var lines=new List<TradeLine>();
        foreach(var line in tableDraft){
            int have=Amount(bag,line.Key),shown=0;
            if(offer!=null)offer.Side(wire.Host).TryGetValue(line.Key,out shown);
            int count=Math.Min(have,line.Value);
            if(count!=shown && lines.Count<Offer.Lines)lines.Add(new TradeLine(line.Key,count,have));
        }
        // More than eight changed kinds take a second message.
        foreach(var line in lines)tableSent[line.item]=line.count;
        if(lines.Count<Offer.Lines)tableDraft.Clear();
        else foreach(var line in lines)tableDraft.Remove(line.item);
        if(lines.Count==0)return;
        tableSend=now+.12f;
        if(!wire.Host)pendingTrade=Op.Trade;
        TradeCommand(TradeCmd.Offer,lines.ToArray());
    }
    // A finished deal and a cancelled one both simply disappear. The bag tells
    // them apart.
    void WatchDeal(){
        var bag=bins[-2].Inventory;
        if(offer!=null){
            tableDeal=offer;tableExpect.Clear();
            foreach(var line in offer.Side(wire.Host))tableExpect[line.Key]=Amount(bag,line.Key)-line.Value;
            foreach(var line in offer.Side(!wire.Host)){
                int n;
                if(!tableExpect.TryGetValue(line.Key,out n))n=Amount(bag,line.Key);
                tableExpect[line.Key]=n+line.Value;
            }
            return;
        }
        if(tableDeal==null)return;
        bool done=tableDeal.Ready(wire.Host) || tableDeal.Ready(!wire.Host);
        foreach(var line in tableExpect)if(Amount(bag,line.Key)!=line.Value)done=false;
        tableDeal=null;tableDraft.Clear();
        TableNote(done?"Trade complete":"Trade closed",4);
    }
    // Straight into the partner's bag, because they asked for exactly this.
    bool HandOver(){
        if(!TradeReady || !splitBags || TradePending || handing!=null)return false;
        var gift=HelpGift();
        if(gift.Count==0)return false;
        handing=gift.ToArray();
        if(!wire.Host)pendingTrade=Op.Trade;
        TradeCommand(TradeCmd.Give,handing);
        return true;
    }
    bool GiftReply(bool ok){
        var lines=handing;handing=null;
        if(lines==null)return false;
        // The partner's next message has the true figure. Until then, the same
        // materials must not be offered a second time.
        if(ok)foreach(var line in lines){
            int left;
            if(!helpShort.TryGetValue(line.item,out left))continue;
            if(left>line.count)helpShort[line.item]=left-line.count;else helpShort.Remove(line.item);
        }
        CommerceNotice(ok?"Materials handed over":"Could not hand that over. Stay close and try again");
        return true;
    }
}
