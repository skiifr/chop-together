// Deterministic mock transport around the session fixture. Virtual time only.
// No Steam client, game physics, wall-clock performance or bandwidth model.
using System;
using System.IO;
using UnityEngine;
using Steamworks;

class NetworkLab {
    public static void Main(){
        foreach(int latency in new[]{100,200})foreach(int loss in new[]{1,3})
            Plugin.NetworkScenario(latency,loss,false);
        Plugin.NetworkScenario(200,3,true);
    }
}

public partial class Plugin {
    sealed class NetworkConditions {
        public int rtt,loss,reliable,retried,quick,dropped,poses;
        uint seed=7331;
        uint Next(){
            seed^=seed<<13;seed^=seed>>17;seed^=seed<<5;
            return seed;
        }
        public int Schedule(EP2PSend mode,byte[] packet){
            bool fault=Next()%100<loss;
            int due=SteamNetworking.Now+rtt/2+(int)(Next()%21)-10;
            if(mode==EP2PSend.Quick){
                quick++;
                if(fault){dropped++;return -1;}
            }else{
                reliable++;
                if(fault){retried++;due+=250;}
            }
            return due;
        }
    }
    static void LabPose(Plugin p,NetworkConditions net,int seq){
        p.Select();
        p.steam.Read(packet=>{if(p.link.Accept(packet,8))net.poses++;});
        if(seq!=0)p.steam.Send(new Packet{session=p.link.Local,echo=p.link.Peer,sequence=seq,asset=8,x=seq%100});
    }
    internal static void NetworkScenario(int rtt,int percent,bool soak){
        SteamNetworking.ResetNetwork();Time.unscaledTime=0;
        var net=new NetworkConditions{rtt=rtt,loss=percent};
        SteamNetworking.Schedule=net.Schedule;
        var h=new Plugin(true);var g=new Plugin(false);
        int tick=10;
        Action advance=()=>{
            SteamNetworking.Now+=tick;
            Time.unscaledTime=SteamNetworking.Now/1000f;
            h.Tick();g.Tick();
            if(h.checkpoint!=null && h.checkpoint.Offset-h.checkpoint.Confirmed>4*Checkpoint.Block)
                throw new Exception("Checkpoint exceeded its send window");
        };
        Action<Func<bool>> until=ready=>{
            int limit=SteamNetworking.Now+15000;
            while(!ready()){
                if(SteamNetworking.Now>=limit)throw new Exception("Virtual deadline exceeded: "+h.status+" / "+g.status);
                advance();
            }
        };
        string label=rtt+" ms, "+percent+"%"+(soak?" soak":"");
        try{
            if(!soak){
                until(()=>g.checkpoint.Offset>0);
                string partial=g.tempPath;
                var retired=g.wire.Local;
                Assert(!g.checkpoint.Done && !g.Playing && !File.Exists(partial),label+" partial checkpoint cannot load");
                h.Select();h.Disconnect();g.Select();g.Disconnect();
                // Preserve in-flight chunks, ACKs and Bye across the new handshake.
                Assert(SteamNetworking.Queued>0 && !File.Exists(partial),label+" abort leaves only in-flight packets");
                h.Select();h.BeginWorld(true);g.Select();g.BeginWorld(false);
                Assert(g.wire.Local!=retired && g.checkpoint.Offset==0,label+" fresh session starts from byte zero");
            }
            until(()=>g.checkpoint.Done && h.checkpoint.Confirmed==h.checkpoint.Length);
            string path=null;
            g.Select();g.guestLock=g.loadingGuest=true;
            Assert(!RouteSlot("save0",ref path) && new FileInfo(path).Length==550123 &&
                g.checkpoint.Data==null && h.checkpoint.Data==null,label+" complete checkpoint released before load");
            g.player=new Player{extra=g.bag};Entered();
            h.bag.inventory.ChangeAmount(600,7,false);
            ((Bag)h.pouch).ChangeAmount(600,12,false);
            until(()=>g.receivedState && h.verifiedRevision>0 && g.bag.inventory.GetAmount(600)==12);
            var service=new TestShop();h.shop=service;
            g.Select();bool success=true;
            var cart=new TestShop();Purchase(cart,ref success);
            Assert(!success && g.pendingBuy==1,label+" receipt required despite delay");
            // Fresh transport sequence, same logical transaction.
            g.Send(Op.Buy,w=>{
                w.Write(1);w.Write(g.bagEpoch);w.Write(3);
                for(int i=1;i<=3;i++){w.Write(i);w.Write(1);}
            });
            g.AskMove(g.bag.inventory,g.box.inventory,600,3);
            g.AskMove(g.bag.inventory,g.box.inventory,600,3);
            until(()=>cart.clears==1 && g.box.inventory.GetAmount(600)==3);
            g.Select();
            Assert(!success && g.pendingBuy==0 && service.balance==65 && service.orders==3,label+" duplicate order billed once");
            // Poses run at 20 Hz. Poll at 100 Hz for the short profiles,
            // 40 Hz for the soak. Delivery rounds up to the next poll.
            tick=soak?25:10;
            int duration=soak?7200000:60000;
            int seq=0,updates=0;
            ulong initial=h.verifiedRevision;
            for(int ms=0;ms<duration;ms+=tick){
                advance();
                int pose=ms%50==0?++seq:0;
                LabPose(h,net,pose);LabPose(g,net,pose);
                if(ms%5000==0){
                    // Every operation must settle within the next five virtual
                    // seconds. Alternate direction and resend each stale intent.
                    int expected=3+updates%2;
                    if(h.box.inventory.GetAmount(600)!=expected || g.box.inventory.GetAmount(600)!=expected ||
                       ((Bag)h.pouch).GetAmount(600)!=12-expected || g.bag.inventory.GetAmount(600)!=12-expected ||
                       g.box.inventory.GetAmount(601)!=updates)
                        throw new Exception("Stock did not settle at virtual ms "+ms);
                    var source=expected==3?g.bag.inventory:g.box.inventory;
                    var target=expected==3?g.box.inventory:g.bag.inventory;
                    g.Select();g.AskMove(source,target,600,1);g.AskMove(source,target,600,1);
                    h.Select();CaptureDelta(h.box.inventory,601,1);
                    h.box.inventory.ChangeAmount(601,1,false);updates++;
                }
            }
            var final=h.buildRevision;
            h.nextDigest=0;h.nextState=0;
            until(()=>g.box.inventory.GetAmount(601)==updates && h.verifiedRevision>final && !h.buildMismatch);
            Assert(h.verifiedRevision>initial && g.box.inventory.GetAmount(600)==3 && h.box.inventory.GetAmount(600)==3 &&
                g.bag.inventory.GetAmount(600)==9 && ((Bag)h.pouch).GetAmount(600)==9 &&
                h.bag.inventory.GetAmount(600)==7 && service.balance==65 && service.orders==3,
                label+" state converges without replay, overdraw or private bag drift");
            Assert(h.link.Ready && g.link.Ready && net.poses>net.quick*9/10 &&
                net.retried>0 && net.dropped>0,label+" unreliable loss and ordered retransmit delays exercised");
            Assert(SteamNetworking.Peak<=64 && SteamNetworking.PeakBytes<=512*1024,
                label+" mock queues stay within 64 packets and 512 KiB");
            Console.WriteLine("LAB {0}, {1}s, {2} inventory writes, {3} snapshots, delayed {4}/{5}, dropped {6}/{7}, peak {8} packets / {9} bytes",
                label,duration/1000,updates,g.snapshots,net.retried,net.reliable,net.dropped,net.quick,
                SteamNetworking.Peak,SteamNetworking.PeakBytes);
        }finally{
            h.Select();h.Disconnect();g.Select();g.Disconnect();
            SteamNetworking.ResetNetwork();
        }
    }
}
