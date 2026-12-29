#if CT_PAGE_TESTS
using System;
using System.IO;
using UnityEngine;

public partial class Plugin {
    static void PageSessionTests(Plugin h,Plugin g,Action step){
        h.nextState=Time.unscaledTime+10;step();
        using(var stream=new MemoryStream())using(var w=new BinaryWriter(stream)){
            int beforeCount=g.snapshots;
            ulong beforeRevision=g.buildRevision;
            h.Select();h.fullAt=0;
            w.Write(beforeRevision+1);w.Write((byte)Op.State);h.WriteState(w);w.Write((byte)99);
            stream.Position=0;g.Select();
            bool failed=false;
            try{g.WorldMessage(Op.BuildFrame,new BinaryReader(stream));}catch(InvalidDataException){failed=true;}
            Assert(failed && g.snapshots==beforeCount && g.buildRevision==beforeRevision,
                   "malformed inline frame rejected before applying or acknowledging state");
        }
        // Real WriteState, including count backpatches and the factory tail.
        for(int key=100;key<116;key++){
            var stock=new Bag();
            for(int id=1;id<=4096;id++)stock.ChangeAmount(id,key,false);
            h.bag.specialInventories[key]=stock;
            g.bag.specialInventories[key]=new Bag();
        }
        h.indexDirty=g.indexDirty=true;
        h.fullAt=h.nextState=h.stateFloor=h.nextDigest=0;
        int before=g.snapshots;
        ulong revision=g.buildRevision;
        step();
        var first=g.bag.specialInventories[100];
        var last=g.bag.specialInventories[115];
        Assert(h.pages!=null && h.pages.Length>512*1024 && h.pages.Offset==2*StatePages.Page &&
            g.pages!=null && g.pages.Offset==h.pages.Offset && g.buildRevision==revision &&
            g.snapshots==before && first.TotalAmount==0 && last.TotalAmount==0,
            "large live state starts with bounded sends, no early ACK, revision or bag changes");
        h.WorldMessage(Op.StateAck,null);
        Assert(h.statePending,"early state ACK cannot start a second snapshot");
        bool interrupted=false;
        try{g.WorldMessage(Op.BuildFrame,null);}catch(InvalidDataException){interrupted=true;}
        Assert(interrupted && g.buildRevision==revision,"scene frame cannot overtake an interrupted state");
        // A change after capture must not leak into this revision's digest.
        h.box.inventory.ChangeAmount(888,1,false);
        h.nextState=Time.unscaledTime+10;
        for(int i=0;i<16 && g.pages!=null;i++)step();
        Assert(g.pages==null && h.pages==null && g.buildRevision==revision+1 &&
            g.verifiedRevision==revision+1 && g.snapshots==before+1 &&
            first.GetAmount(1)==100 && last.GetAmount(4096)==115 &&
            g.box.inventory.GetAmount(888)==0,"all pages apply once followed by the original capture digest");
        step();
        Assert(!h.statePending && h.verifiedRevision==g.verifiedRevision && h.verifiedAt>0,
            "final state ACK and verified revision advance only after complete application");
        h.box.inventory.ChangeAmount(888,-1,false);
        // Simulate a damaged last record after the prior pages were staged.
        // Bypass intermediate ACK traffic here to isolate receiver validation.
        h.Select();h.fullAt=0;
        byte[] malformed;
        using(var data=new MemoryStream())using(var w=new BinaryWriter(data)){
            h.bag.specialInventories[100].ChangeAmount(1,1,false);
            h.WriteState(w);w.Write((byte)99);
            malformed=data.ToArray();
        }
        g.Select();revision=g.buildRevision;
        g.pages=new StatePages(revision+1);
        bool rejected=false;
        for(int at=0;at<malformed.Length;at+=StatePages.Page){
            int n=Math.Min(StatePages.Page,malformed.Length-at);
            using(var data=new MemoryStream())using(var w=new BinaryWriter(data)){
                w.Write(revision+1);w.Write(malformed.Length);w.Write(at);w.Write(malformed,at,n);
                data.Position=0;
                using(var r=new BinaryReader(data)){
                    if(at+n<malformed.Length)g.pages.Receive(r);
                    else try{g.WorldMessage(Op.StatePage,r);}catch(InvalidDataException){rejected=true;}
                }
            }
        }
        Assert(rejected && first.GetAmount(1)==100 && g.buildRevision==revision && g.snapshots==before+1,
            "trailing data on final page cannot mutate the first inventory or advance revision");
        g.pages=null;
        for(int key=100;key<116;key++){
            h.bag.specialInventories.Remove(key);
            g.bag.specialInventories.Remove(key);
        }
        h.indexDirty=g.indexDirty=true;
        h.nextState=h.fullAt=0;
        var interruptedPeer=new Plugin(false);
        interruptedPeer.pages=new StatePages(1);
        interruptedPeer.deferredDigest=17;
        interruptedPeer.verifiedAt=10;
        interruptedPeer.Disconnect();
        Assert(interruptedPeer.pages==null && interruptedPeer.deferredDigest==null && interruptedPeer.verifiedAt==0,
            "disconnect releases interrupted pages, deferred digest and verification time");
        g.Select();
    }
}
#endif
