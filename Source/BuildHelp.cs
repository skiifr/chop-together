using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Building one site together. The game hides its Build button until a single
// bag covers everything that is left, so two players who each hold half could
// never finish a blueprint. Either player may now add the part they have, and
// the other one is told what is still short.
public partial class Plugin {
    const int HelpLines=8;
    const float HelpLife=180;
    static Dictionary<int,int> WindowCosts(object ui){
        var costs=new Dictionary<int,int>();
        foreach(var cost in (Array)Field(ui,"buildCosts")){
            int id=(int)Prop(Field(cost,"item"),"ItemID"),count=(int)Field(cost,"amount");
            if(count<=0)continue;
            int prior;costs.TryGetValue(id,out prior);
            costs[id]=checked(prior+count);
        }
        return costs;
    }
    // What this bag can add now, never more than the site still needs.
    static List<BuildLine> BuildLines(object from,object to,Dictionary<int,int> costs){
        var lines=new List<BuildLine>();
        foreach(var pair in costs){
            int seen=Amount(from,pair.Key),n=Math.Min(seen,pair.Value-Amount(to,pair.Key));
            if(n>0)lines.Add(new BuildLine{item=pair.Key,amount=n,seen=seen,cap=pair.Value});
        }
        return lines;
    }
    // Left over after everything this bag could add.
    static SortedDictionary<int,int> Short(object from,object to,Dictionary<int,int> costs){
        var left=new SortedDictionary<int,int>();
        foreach(var pair in costs){
            int n=pair.Value-Amount(to,pair.Key)-(from==null?0:Amount(from,pair.Key));
            if(n>0)left.Add(pair.Key,n);
        }
        return left;
    }
    partial void BuildCaption(Component button,bool adding);
    // Runs after the game's own check on every stock change and on opening.
    void ShareBuild(object ui,Component target,object from){
        object to=Field(target,"inventory");
        var costs=WindowCosts(ui);
        var left=Short(from,to,costs);
        bool adding=left.Count!=0 && BuildLines(from,to,costs).Count!=0;
        var button=Field(ui,"buildButton") as Component;
        var missing=Field(ui,"missingResources") as Component;
        if(button && missing && adding){
            button.gameObject.SetActive(true);missing.gameObject.SetActive(false);
        }
        if(button)BuildCaption(button,adding);
        // A state frame may be half applied here. HelpTick works out and sends
        // the request.
        if(!ReferenceEquals(askSite,target))askAt=0;
        askSite=target;askUntil=Time.unscaledTime+HelpLife;
    }
    // True when handled here. A bag that covers the rest keeps the native path,
    // including its completion callbacks.
    bool HostPartBuild(object ui,ref bool result){
        var journal=NewJournal();
        try{
            var data=Field(ui,"data");
            var target=Field(data,"targetInventory") as Component;
            object from=Field(Field(data,"sourceInventory"),"inventory"),to=Field(target,"inventory");
            var costs=WindowCosts(ui);
            if(Short(from,to,costs).Count==0)return false;
            result=false;
            var station=target.GetComponent(crafterType);
            var lines=BuildLines(from,to,costs);
            if(!station || Despawning(target) || lines.Count==0){CommerceNotice("Nothing to add from your bag");return true;}
            foreach(var line in lines){journal.Watch(from,line.item);journal.Watch(to,line.item);}
            result=SpendOnSite(from,to,target,station,lines,journal);
            if(result)CommerceNotice("Materials added");
            // Same as a guest move: a refusal also resends the true amounts.
            foreach(var bin in bins.Values)if(ReferenceEquals(bin.Inventory,to) || ReferenceEquals(bin.Inventory,from)){
                bin.Changed=true;if(!result)bin.Dirty=true;
            }
            nextState=0;
        }catch(Exception error){result=StockFailure("Deposit",journal,error);}
        return true;
    }

    // The request names a site and what is short. It only informs. Every
    // deposit and trade is still checked by the host as usual.
    Component askSite;
    string askSent="";
    float askAt,askUntil;
    uint helpSite;
    int helpAsset;
    float helpUntil,helpNoticeUntil;
    readonly SortedDictionary<int,int> helpShort=new SortedDictionary<int,int>();
    // Follow the site after its window closes. A trade or a pickup changes what
    // is still short, and the partner should not hand over the same parts twice.
    SortedDictionary<int,int> AskShort(float now){
        Bin bag;
        if(!askSite || now>=askUntil || Despawning(askSite) || !bins.TryGetValue(-2,out bag))return null;
        var station=askSite.GetComponent(crafterType);
        var costs=station?RecipeCosts(Prop(station,"CurrentRecipe")):null;
        return costs==null?null:Short(bag.Inventory,Field(askSite,"inventory"),costs);
    }
    void HelpTick(float now){
        if(helpSite!=0 && (now>=helpUntil || (HelpStation() && HelpMissing().Count==0)))ClearHelp();
        if(now<askAt || (ReferenceEquals(askSite,null) && askSent=="") || (!wire.Host && !CanRequest))return;
        askAt=now+1;
        var left=AskShort(now);
        uint id=left==null || left.Count==0?0:NetworkId(askSite);
        var send=new List<KeyValuePair<int,int>>();
        if(id!=0)foreach(var line in left)if(send.Count<HelpLines)send.Add(line);
        if(id==0)askSite=null;
        string key="";
        if(id!=0){
            key=id.ToString();
            foreach(var line in send)key+=" "+line.Key+":"+line.Value;
        }
        if(key==askSent)return;
        int asset=id==0?0:Model(askSite);
        Send(Op.BuildHelp,w=>{
            w.Write(id);w.Write(asset);w.Write(send.Count);
            foreach(var line in send){w.Write(line.Key);w.Write(line.Value);}
        });
        askSent=key;
    }
    void ReadBuildHelp(BinaryReader r){
        uint id=r.ReadUInt32();int asset=r.ReadInt32();
        var lines=Rules.Items(r,HelpLines);
        if(r.BaseStream.Position!=r.BaseStream.Length)return;
        bool same=id!=0 && id==helpSite;
        ClearHelp();
        if(id==0 || lines.Count==0)return;
        foreach(var line in lines)if(line.Value>0)helpShort.Add(line.Key,line.Value);
        helpSite=id;helpAsset=asset;
        helpUntil=Time.unscaledTime+HelpLife;
        if(!same)helpNoticeUntil=Time.unscaledTime+10;
    }
    void ClearHelp(){helpSite=0;helpAsset=0;helpUntil=0;helpShort.Clear();}
    void ResetHelp(){ClearHelp();askSite=null;askSent="";askAt=askUntil=helpNoticeUntil=0;}
    Component HelpStation(){return helpSite==0?null:Station(helpSite,helpAsset);}
    // Live needs from this PC's synced copy of the site. The partner's figures
    // only lower them, because their own bag covers part of the cost.
    SortedDictionary<int,int> HelpMissing(){
        var need=new SortedDictionary<int,int>();
        var station=HelpStation();
        Bin site;
        if(!station || !bins.TryGetValue(helpSite,out site))return need;
        var costs=RecipeCosts(Prop(station,"CurrentRecipe"));
        if(costs==null)return need;
        foreach(var line in Short(null,site.Inventory,costs)){
            int asked;
            if(helpShort.TryGetValue(line.Key,out asked))need.Add(line.Key,Math.Min(asked,line.Value));
        }
        return need;
    }
    // What this player could hand over for the partner's site.
    List<TradeLine> HelpGift(){
        var gift=new List<TradeLine>();
        Bin bag;
        if(helpSite==0 || !bins.TryGetValue(-2,out bag))return gift;
        foreach(var line in HelpMissing()){
            int have=Amount(bag.Inventory,line.Key);
            if(have>0 && gift.Count<Offer.Lines)gift.Add(new TradeLine(line.Key,Math.Min(have,line.Value),have));
        }
        return gift;
    }
}
