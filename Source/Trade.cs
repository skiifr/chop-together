using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

public partial class Plugin {
    // Guest inventory is owned by the host's current world and serialized by the
    // native Inventory service. Only an explicit host action pools current stock.
    bool mergedThisSession;
    float confirmMergeUntil;
    bool splitBags,movingItems;
    int bagEpoch,offerSeq;
    object pouch,hostPack;
    object PartnerBag {get{return splitBags && pouch!=null?pouch:bins[-2].Inventory;}}
    bool HostBagCurrent {get{return hostPack!=null && bins.ContainsKey(-2) && ReferenceEquals(hostPack,bins[-2].Inventory);}}
    // One open deal. Each side lists what that player gives. Every change
    // raises rev and withdraws both acceptances, so nobody can accept terms
    // they have not seen. Only the host changes stock.
    sealed class Offer {
        internal const int Lines=8;
        internal int id,rev;
        internal readonly SortedDictionary<int,int> host=new SortedDictionary<int,int>(),guest=new SortedDictionary<int,int>();
        internal bool hostReady,guestReady;
        internal float until;
        internal SortedDictionary<int,int> Side(bool ofHost){return ofHost?host:guest;}
        internal bool Ready(bool ofHost){return ofHost?hostReady:guestReady;}
        internal bool Empty {get{return host.Count==0 && guest.Count==0;}}
        internal void Changed(){rev++;hostReady=guestReady=false;}
    }
    struct TradeLine {
        internal int item,count,seen;
        internal TradeLine(int item,int count,int seen){this.item=item;this.count=count;this.seen=seen;}
    }
    const float OfferLife=90;
    Offer offer;
    // Offer sets how many of each listed item the sender gives. Zero takes it out.
    // Give skips the deal, but only for materials the other player asked for.
    enum TradeCmd:byte {Offer,Accept,Cancel,Give}
    const float GiveReach=6;
    int giftSeq,giftSeen=-1;
    static bool CountRealPickup(){return !self || (!self.applying && !self.movingItems && !self.hostStorageMove && (self.pick==null || !self.pick.Returned));}
    partial void EarlierGuests(List<ulong> ids);
    // Every guest receives the save, so a bag's number must not tell whose it is.
    // The numbers are random. Who owns which stays on the host's PC.
    int BagKey(ulong friend,IDictionary all,IDictionary special){
        var owners=new SortedDictionary<ulong,int>();
        // Without the list the guest would get an empty bag beside their own.
        // A lone .new file is a first list that was never finished or used.
        if(!File.Exists(BagFile) && File.Exists(BagFile+".bak"))
            throw new CompatibilityException("ChopBags.txt is missing. Restore ChopBags.txt.bak in the game folder.");
        if(File.Exists(BagFile))foreach(string line in File.ReadAllLines(BagFile)){
            if(line.Trim()=="" || line[0]=='#')continue;
            var parts=line.Split(' ');
            ulong id;int number;
            // Guessing here could give a bag to somebody else.
            if(parts.Length!=2 || !ulong.TryParse(parts[0],out id) || !int.TryParse(parts[1],out number) || number>=-1 ||
               owners.ContainsKey(id) || owners.ContainsValue(number))
                throw new CompatibilityException("ChopBags.txt is damaged. Restore ChopBags.txt.bak in the game folder.");
            owners.Add(id,number);
        }
        int known=owners.Count;
        if(known==0 && File.Exists(BagFile))throw new CompatibilityException("ChopBags.txt is empty. Restore ChopBags.txt.bak in the game folder.");
        var random=new System.Random(Guid.NewGuid().GetHashCode());
        Func<ulong,int> numberOf=id=>{
            int number;
            if(owners.TryGetValue(id,out number))return number;
            do number=-2-random.Next(int.MaxValue-2);while(all.Contains(number) || owners.ContainsValue(number));
            owners.Add(id,number);
            return number;
        };
        // Test versions before 0.5.0 made the number from the account. Rename
        // those bags for every friend this PC knows. Any other bag is left alone.
        const ulong accounts=76561197960265728UL;
        var guests=new List<ulong>{friend};
        EarlierGuests(guests);
        var renamed=new List<KeyValuePair<int,int>>();
        var merged=new HashSet<int>();
        foreach(ulong id in new SortedSet<ulong>(guests)){
            if(id<=accounts || id-accounts>=int.MaxValue)continue;
            int old=-1-(int)(id-accounts);
            if(!all.Contains(old) || owners.ContainsValue(old))continue;
            object bag=all[old];
            if(bag==null || (int)Field(bag,"inventoryID")!=old)throw new InvalidDataException("Reserved guest inventory ID conflict");
            foreach(object other in special.Values)
                if(ReferenceEquals(other,bag))throw new InvalidDataException("Guest inventory aliases a shared bag");
            foreach(DictionaryEntry entry in all)
                if((int)entry.Key!=old && ReferenceEquals(entry.Value,bag))throw new InvalidDataException("Guest inventory aliases another inventory");
            int next=numberOf(id);
            // An old version, used again on this world, gave the friend a second
            // bag. Both hold different things, so put them together.
            if(all.Contains(next)){
                object into=all[next];
                if(into==null || into.GetType()!=bag.GetType() || (int)Field(into,"inventoryID")!=next)throw new InvalidDataException("Reserved guest inventory ID conflict");
                foreach(object other in special.Values)
                    if(ReferenceEquals(other,into))throw new InvalidDataException("Guest inventory aliases a shared bag");
                foreach(DictionaryEntry entry in all)
                    if((int)entry.Key!=next && ReferenceEquals(entry.Value,into))throw new InvalidDataException("Guest inventory aliases another inventory");
                long sum=0;
                foreach(object part in new[]{bag,into})foreach(int item in TradeKeys(part)){
                    int n=Amount(part,item);
                    if(n<0)throw new InvalidDataException("Invalid guest inventory stack");
                    sum+=n;
                }
                if(sum>int.MaxValue){
                    if(id!=friend)continue; // Their own next visit reports it.
                    throw new InvalidDataException("Guest inventory overflow");
                }
                merged.Add(old);
            }
            renamed.Add(new KeyValuePair<int,int>(old,next));
        }
        int key=numberOf(friend);
        // Written first. A bag nobody can name again would be lost.
        if(owners.Count!=known){
            var lines=new List<string>{"# Chop Together · which guest bag in your worlds belongs to which friend. Keep this file with your saves."};
            foreach(var row in owners)lines.Add(row.Key+" "+row.Value);
            SafeFile.Write(BagFile,lines);
        }
        // The copy to restore must know the newest friend as well. Older
        // versions left it one friend behind.
        string spare=BagFile+".bak";
        try{
            if(!File.Exists(spare) || File.ReadAllText(spare)!=File.ReadAllText(BagFile)){
                // The only record of an owner may be here, after a lost list.
                var kept=new HashSet<string>(File.ReadAllLines(BagFile));
                var gone=new List<string>();
                if(File.Exists(spare))foreach(string line in File.ReadAllLines(spare))
                    if(line.Trim()!="" && !line.StartsWith("#") && !kept.Contains(line))gone.Add(line);
                if(gone.Count!=0){
                    File.AppendAllText(BagFile+".old",string.Join("\n",gone.ToArray())+"\n");
                    Logger.LogWarning("ChopBags.txt.old keeps "+gone.Count+" bag owners that ChopBags.txt does not have");
                }
                File.Copy(BagFile,spare,true);
            }
        }catch(Exception e){Logger.LogWarning("Copy of ChopBags.txt: "+e.GetBaseException().Message);}
        foreach(var pair in renamed){
            object bag=all[pair.Key];
            if(merged.Contains(pair.Key)){
                object into=all[pair.Value];
                var journal=NewJournal();
                try{
                    foreach(int item in TradeKeys(bag)){
                        int n=journal.Watch(bag,item),had=journal.Watch(into,item);
                        Call(bag,"ChangeAmount",item,-n,false);
                        Call(into,"ChangeAmount",item,n,false);
                        if(Amount(bag,item)!=0 || Amount(into,item)!=had+n)throw new InvalidOperationException("Bag stacks differ");
                    }
                }catch(Exception error){
                    // Both bags stay as they were, for the next try.
                    StockFailure("Bag merge",journal,error);throw;
                }
                RepairTotal(into);
                all.Remove(pair.Key);
                Logger.LogInfo("Two guest bags of one friend put together");
                continue;
            }
            AccessTools.Field(bag.GetType(),"inventoryID").SetValue(bag,pair.Value);
            all.Remove(pair.Key);all.Add(pair.Value,bag);
        }
        if(!all.Contains(key))foreach(DictionaryEntry entry in all){
            int number=(int)entry.Key;
            if(number>=-1 || owners.ContainsValue(number) || entry.Value==null || (int)Prop(entry.Value,"TotalAmount")<1)continue;
            CommerceNotice("This world has a guest bag that ChopBags.txt does not know");
            Logger.LogWarning(note+" · the list may be on another PC or in a backup of the game folder");
            break;
        }
        return key;
    }
    void AttachGuestBag(){
        if(!wire.Host || splitBags || mergedThisSession)return;
#if CT_HARNESS
        // Dedicated to the cloned lab world. No paired account or partner file.
        int key=int.MinValue;
#else
        int key;
#endif
        var carrier=player.GetComponent(inventoryType);
        var data=Field(Field(carrier,"inventoryService"),"serviceData");
        var all=(IDictionary)Field(data,"inventories");
        var special=(IDictionary)Field(data,"specialInventories");
#if !CT_HARNESS
        if(all==null || special==null)throw new InvalidDataException("Host inventory unavailable");
        key=BagKey(partnerId,all,special);
#endif
        object owner=null;
        foreach(DictionaryEntry entry in special)
            if(Convert.ToInt32(entry.Key)==1)owner=entry.Value;
        if(owner==null || all==null)throw new InvalidDataException("Host inventory unavailable");
        bool fresh=!all.Contains(key);
        object bag=fresh?AccessTools.Constructor(owner.GetType(),new[]{typeof(int)}).Invoke(new object[]{key}):all[key];
        if(bag==null || bag.GetType()!=owner.GetType() || (int)Field(bag,"inventoryID")!=key)
            throw new InvalidDataException("Reserved guest inventory ID conflict");
        foreach(object other in special.Values)
            if(ReferenceEquals(other,bag))throw new InvalidDataException("Guest inventory aliases a shared bag");
        foreach(DictionaryEntry entry in all)
            if((int)entry.Key!=key && ReferenceEquals(entry.Value,bag))
                throw new InvalidDataException("Guest inventory aliases another inventory");
        long total=0;
        foreach(int item in TradeKeys(bag)){
            int n=Amount(bag,item);
            if(n<0)throw new InvalidDataException("Invalid guest inventory stack");
            total+=n;
        }
        if(total>int.MaxValue)throw new InvalidDataException("Guest inventory overflow");
        if(total!=(int)Prop(bag,"TotalAmount")){
            RepairTotal(bag);
            Logger.LogWarning("Rebuilt guest inventory total from validated stacks");
        }
        if(fresh)all.Add(key,bag);
        hostPack=owner;pouch=bag;
        splitBags=true;bagEpoch++;offer=null;nextState=0;
    }
    bool partnerCollecting;
    static bool PreserveHostTool(ref bool __result){
        if(!self || !self.partnerCollecting)return true;
        __result=false;
        return false;
    }
    void GuestCollect(Component c){
        // Remote pickups must not replace the local first-person tool.
        partnerCollecting=true;
        try{
            if(splitBags)CollectIntoPouch(c);
            else Call(c,"TryToCollect",player.gameObject);
        }catch{RepairTotal(PartnerBag);throw;}finally{partnerCollecting=false;}
    }
    void CollectIntoPouch(Component c){
        var carrier=player.GetComponent(inventoryType);
        var slot=AccessTools.Field(inventoryType,"inventory");
        var original=slot.GetValue(carrier);
        var listeners=AccessTools.Field(pouch.GetType(),"onAmountChanged");
        var existing=listeners==null?null:listeners.GetValue(pouch) as Delegate;
        var host=listeners==null?null:listeners.GetValue(hostPack) as Delegate;
        try{
            // Forward only current collection counters for a genuine pickup.
            // UI, equipment and other host-only inventory listeners stay local.
            var notify=existing;
            if(host!=null)foreach(var cb in host.GetInvocationList()){
                if(cb.Target!=null && cb.Target.GetType().FullName=="Service.Mission.MissionChecks.MissionCheck_Collect" &&
                   cb.Method.Name=="OnInventoryChanged")notify=Delegate.Combine(notify,cb);
            }
            if(listeners!=null)listeners.SetValue(pouch,notify);
            slot.SetValue(carrier,pouch);
            Call(c,"TryToCollect",player.gameObject);
        }finally{
            slot.SetValue(carrier,original);
            if(listeners!=null)listeners.SetValue(pouch,existing);
        }
    }
    static List<int> TradeKeys(object bag){
        var result=new List<int>();
        foreach(int id in ((IDictionary)Call(bag,"GetContent")).Keys)result.Add(id);
        result.Sort();
        return result;
    }
    // Ordinary storage and trades retain the native transfer. Its destination
    // callback can throw before the source has changed. A merge instead uses
    // one outer journal so a failure also rolls back earlier stacks.
    bool Handoff(object from,object to,int item,int count){
        var journal=NewJournal();
        try{
            journal.Watch(from,item);journal.Watch(to,item);
            if(NativeHandoff(from,to,item,count))return true;
            throw new InvalidOperationException("Transfer refused");
        }catch(Exception error){return StockFailure("Transfer",journal,error);}
    }
    bool NativeHandoff(object from,object to,int item,int count){
        int available=Amount(from,item),total=(int)Prop(to,"TotalAmount");
        if(count<1 || available<count || total<0 || total>int.MaxValue-count || from==to)return false;
        bool prior=movingItems;movingItems=true;
        try{return (bool)Call(from,"TryToTransferAmount",item,count,to);}
        finally{movingItems=prior;}
    }
    StockJournal NewJournal(){
        return new StockJournal(Amount,(bag,id,n)=>Call(bag,"ChangeAmount",id,n,false));
    }
    // ChangeAmount raises listeners after editing the stack and before
    // updating TotalAmount. Rebuild the aggregate after a thrown listener,
    // including on an irreversible site completion where stock stays spent.
    static void RepairTotal(object bag){
        int total=0;
        foreach(int id in TradeKeys(bag)){
            int n=Amount(bag,id);
            if(n<0)throw new InvalidDataException("Invalid inventory after callback");
            total=checked(total+n);
        }
        if((int)Prop(bag,"TotalAmount")!=total)Set(bag,"TotalAmount",total);
    }
    bool StockFailure(string operation,StockJournal journal,Exception error,bool reversible=true){
        bool prior=movingItems;movingItems=true;
        bool restored=false;
        try{
            restored=reversible && journal.Restore();
            journal.RepairTotals(RepairTotal);
        }catch(Exception repair){
            restored=false;Logger.LogWarning("Inventory repair failed: "+repair.GetBaseException().Message);
        }finally{movingItems=prior;fullAt=nextState=0;}
        CommerceNotice(operation+(restored?" stopped. Stock restored":" interrupted. Check stock"));
        Logger.LogWarning(note+" · "+error.GetBaseException().Message);
        return false;
    }
    bool MergePouch(){
        if(!Playing || !wire.Host || !splitBags || pouch==null || mergedThisSession || offer!=null || !HostBagCurrent)return false;
        var journal=NewJournal();
        try{
            int total=(int)Prop(pouch,"TotalAmount"),held=(int)Prop(hostPack,"TotalAmount");
            if(total<0 || held<0 || held>int.MaxValue-total)throw new InvalidDataException("Invalid merged inventory total");
            var lines=new Dictionary<int,int>();
            long sum=0;
            foreach(int id in TradeKeys(pouch)){
                int n=journal.Watch(pouch,id);
                journal.Watch(hostPack,id);
                sum+=n;
                if(n>0)lines.Add(id,n);
            }
            if(sum!=total)throw new InvalidDataException("Guest inventory total changed");
            foreach(var line in lines){
                int id=line.Key,amount=line.Value;
                int before=Amount(hostPack,id);
                if(!HostBagCurrent || Amount(pouch,id)!=amount || !NativeHandoff(pouch,hostPack,id,amount) ||
                   Amount(pouch,id)!=0 || Amount(hostPack,id)!=before+amount)
                    throw new InvalidOperationException("Merge transfer failed");
            }
            if((int)Prop(pouch,"TotalAmount")!=0 || (int)Prop(hostPack,"TotalAmount")!=held+total)
                throw new InvalidOperationException("Merged inventory total changed");
        }catch(Exception error){return StockFailure("Merge",journal,error);}
        mergedThisSession=true;
        splitBags=false;bagEpoch++;offer=null;nextState=0;fullAt=0;
        note="Merged. Separate bags resume next join";
        return true;
    }
    partial void ResetTradeInput();
    partial void TradeReply(Op result,bool ok);
    partial void TradeStateReceived();
    void TradeStop(){
        ResetTradeInput();ResetCommerce();ResetHelp();giftSeen=-1;
        // Pouch stays in ServiceData even on timeout, quit or disconnect.
        mergedThisSession=false;confirmMergeUntil=0;
        splitBags=false;bagEpoch++;offer=null;pouch=hostPack=null;nextState=0;
        fullAt=0;indexDirty=true;
    }
    // Spent stock shrinks the deal instead of ending it. The new terms need
    // both acceptances again. Picking up more changes nothing.
    void TrimOffer(){
        if(offer==null)return;
        if(!splitBags || pouch==null || !HostBagCurrent || Time.unscaledTime>=offer.until){offer=null;return;}
        if(TrimSide(offer.host,hostPack)|TrimSide(offer.guest,pouch))offer.Changed();
        if(offer.Empty)offer=null;
    }
    static bool TrimSide(SortedDictionary<int,int> side,object bag){
        bool changed=false;
        foreach(int id in new List<int>(side.Keys)){
            int left=Amount(bag,id);
            if(left>=side[id])continue;
            if(left>0)side[id]=left;else side.Remove(id);
            changed=true;
        }
        return changed;
    }
    bool ApplyTrade(bool host,TradeCmd cmd,int token,int rev,params TradeLine[] lines){
        if(!Live || !splitBags || pouch==null || !HostBagCurrent)return false;
        TrimOffer();
        if(cmd==TradeCmd.Give)return Give(host,lines);
        if(token!=(offer==null?0:offer.id))return false;
        if(cmd==TradeCmd.Offer)return PutLines(host,lines);
        if(offer==null || lines.Length!=0)return false;
        if(cmd==TradeCmd.Cancel){offer=null;return true;}
        if(cmd!=TradeCmd.Accept || rev!=offer.rev)return false;
        if(host)offer.hostReady=true;else offer.guestReady=true;
        if(!offer.hostReady || !offer.guestReady)return true;
        var deal=offer;offer=null;
        return Swap(deal,"Trade");
    }
    // The request decides what may be given without asking. Nobody can push
    // other items, or more than is missing, into the partner's bag.
    bool Give(bool host,TradeLine[] lines){
        if(lines.Length<1 || lines.Length>Offer.Lines)return false;
        var asked=host?HelpMissing():AskShort(Time.unscaledTime);
        if(asked==null)return false;
        object bag=host?hostPack:pouch;
        var gift=new Offer();
        var side=gift.Side(host);
        foreach(var line in lines){
            int need;
            if(side.ContainsKey(line.item) || line.count<1 || line.count>line.seen || Amount(bag,line.item)!=line.seen ||
               !asked.TryGetValue(line.item,out need) || line.count>need)return false;
            side.Add(line.item,line.count);
        }
        if(!Swap(gift,"Hand-over"))return false;
        TrimOffer();
        nextState=0;
        if(host)giftSeq++;
        else{askAt=0;CommerceNotice("Your partner gave you materials");}
        return true;
    }
    bool PutLines(bool host,TradeLine[] lines){
        if(lines.Length<1 || lines.Length>Offer.Lines)return false;
        object bag=host?hostPack:pouch;
        var next=offer==null?new SortedDictionary<int,int>():new SortedDictionary<int,int>(offer.Side(host));
        var seen=new HashSet<int>();
        foreach(var line in lines){
            if(!seen.Add(line.item) || line.count<0 || line.count>line.seen || Amount(bag,line.item)!=line.seen)return false;
            if(line.count>0)next[line.item]=line.count;
            else if(!next.Remove(line.item))return false;
        }
        if(next.Count>Offer.Lines)return false;
        if(offer==null)offer=new Offer{id=++offerSeq};
        var side=offer.Side(host);
        side.Clear();
        foreach(var line in next)side.Add(line.Key,line.Value);
        offer.Changed();offer.until=Time.unscaledTime+OfferLife;
        if(offer.Empty)offer=null;
        return true;
    }
    // Both directions share one journal. Either every line moves or none does.
    bool Swap(Offer deal,string name){
        var journal=NewJournal();
        try{
            var ids=new SortedSet<int>(deal.host.Keys);ids.UnionWith(deal.guest.Keys);
            var expected=new List<int[]>();
            foreach(int id in ids){
                int give,get;
                deal.host.TryGetValue(id,out give);deal.guest.TryGetValue(id,out get);
                int h=journal.Watch(hostPack,id),g=journal.Watch(pouch,id);
                if(h<give || g<get)throw new InvalidOperationException("Trade stock changed");
                expected.Add(new[]{id,checked(h-give+get),checked(g-get+give)});
            }
            foreach(var line in deal.host)
                if(!NativeHandoff(hostPack,pouch,line.Key,line.Value))throw new InvalidOperationException("Host side refused");
            foreach(var line in deal.guest)
                if(!NativeHandoff(pouch,hostPack,line.Key,line.Value))throw new InvalidOperationException("Guest side refused");
            foreach(var row in expected)
                if(!HostBagCurrent || Amount(hostPack,row[0])!=row[1] || Amount(pouch,row[0])!=row[2])
                    throw new InvalidOperationException("Trade totals changed");
            return true;
        }catch(Exception error){return StockFailure(name,journal,error);}
    }
    bool HostTrade(BinaryReader r){
        if(r.ReadInt32()!=bagEpoch)return false;
        var cmd=(TradeCmd)r.ReadByte();
        int token=r.ReadInt32(),rev=r.ReadInt32();
        var lines=new TradeLine[Rules.Count(r,Offer.Lines)];
        for(int i=0;i<lines.Length;i++)lines[i]=new TradeLine(r.ReadInt32(),r.ReadInt32(),r.ReadInt32());
        if(cmd==TradeCmd.Give && (!FreshPose || Vector3.Distance(player.transform.position,remote)>GiveReach))return false;
        return ApplyTrade(false,cmd,token,rev,lines);
    }
    void WriteTrade(BinaryWriter w){
        TrimOffer();
        w.Write(splitBags);w.Write(bagEpoch);
        // One byte. The lowest bit says whether a deal follows, the rest
        // counts hand-overs so the guest can be told about a new one.
        w.Write((byte)(giftSeq%128*2+(offer!=null?1:0)));
        if(offer==null)return;
        w.Write(offer.id);w.Write(offer.rev);w.Write(offer.hostReady);w.Write(offer.guestReady);
        // Float subtraction can round a brand-new offer above the wire limit.
        w.Write(Math.Min(OfferLife,Math.Max(0,offer.until-Time.unscaledTime)));
        foreach(var side in new[]{offer.host,offer.guest}){
            w.Write((byte)side.Count);
            foreach(var line in side){w.Write(line.Key);w.Write(line.Value);}
        }
    }
    // Also used to check a whole state frame before any of it is applied.
    static Offer ReadOffer(BinaryReader r){
        var next=new Offer{id=r.ReadInt32(),rev=r.ReadInt32(),hostReady=r.ReadBoolean(),guestReady=r.ReadBoolean()};
        float left=r.ReadSingle();
        foreach(var side in new[]{next.host,next.guest}){
            int n=r.ReadByte();
            if(n>Offer.Lines)throw new InvalidDataException("Invalid trade");
            for(int i=0;i<n;i++){
                int item=r.ReadInt32(),count=r.ReadInt32();
                if(count<1 || side.ContainsKey(item))throw new InvalidDataException("Invalid trade line");
                side.Add(item,count);
            }
        }
        if(next.id==0 || next.Empty || !(left>=0 && left<=OfferLife))throw new InvalidDataException("Invalid trade");
        next.until=Time.unscaledTime+left;
        return next;
    }
    void ReadTrade(BinaryReader r){
        bool split=r.ReadBoolean();
        int epoch=r.ReadInt32();
        // A new connection establishes its own first epoch. Within a reliable
        // session a mode change always advances it before the next full state.
        if(DeltaEnabled && stateEpoch.HasValue &&
           (epoch<stateEpoch.Value || (epoch==stateEpoch.Value && split!=splitBags)))
            throw new InvalidDataException("Invalid inventory epoch");
        splitBags=split;bagEpoch=epoch;offer=null;
        int flags=r.ReadByte(),gifts=flags/2;
        if(giftSeen>=0 && gifts!=giftSeen)CommerceNotice("Your partner gave you materials");
        giftSeen=gifts;
        if(flags%2!=0){
            var incoming=ReadOffer(r);
            if(splitBags && incoming.until>Time.unscaledTime)offer=incoming;
        }
        TradeStateReceived();
    }
#if !CT_TEST
    static string TradeName(int id){
        try{
            object assets=Field(self.player.GetComponent(self.inventoryType),"assetService");
            var item=(Component)Call(assets,"GetItemPrefab",id);
            if(item)return item.name.Replace("(Clone)","").Replace('_',' ').Replace("<","").Replace(">","").Trim();
        }catch(Exception){}
        return "Item #"+id;
    }
#endif
    void TradeCommand(TradeCmd cmd,params TradeLine[] lines){
        int token=offer==null?0:offer.id,rev=offer==null?0:offer.rev;
        if(wire.Host){
            bool ok=ApplyTrade(true,cmd,token,rev,lines);
            note=ok?"Trade updated":"Trade expired or stock changed";
            TradeReply(Op.Trade,ok);
            nextState=0;
        }else Request(Op.Trade,w=>{
            w.Write(bagEpoch);w.Write((byte)cmd);w.Write(token);w.Write(rev);w.Write(lines.Length);
            foreach(var line in lines){w.Write(line.item);w.Write(line.count);w.Write(line.seen);}
        });
    }
}
