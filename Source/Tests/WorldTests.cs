using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using Steamworks;
class WorldTests {
    static int n;
    static void Check(bool b,string label){
        if(!b)throw new Exception(label);n++;Console.WriteLine("PASS "+label);
    }
    static void Reject(Action a,string label){
        try{a();}catch(InvalidDataException){Check(true,label);return;}
        throw new Exception(label);
    }
    static void Deliver(Wire from,Wire to,byte[] data,Action<Op,BinaryReader> handle){
        SteamUser.current=from.Host?1UL:2UL;
        new Steam(to.Host?1UL:2UL).WorldSend(data);
        SteamUser.current=to.Host?1UL:2UL;
        new Steam(from.Host?1UL:2UL).WorldRead(to,handle);
    }
    static BinaryReader Page(ulong revision,int length,int offset,int bytes){
        var stream=new MemoryStream();var w=new BinaryWriter(stream);
        w.Write(revision);w.Write(length);w.Write(offset);w.Write(new byte[bytes]);
        stream.Position=0;return new BinaryReader(stream);
    }
    static void PageTests(Wire h,Wire g){
        const int block=StatePages.Page,limit=StatePages.InlineLimit;
        var inline=new StatePages(1);
        inline.Capture(w=>w.Write(new byte[limit]));
        var packet=h.Write(Op.BuildFrame,w=>{w.Write(1UL);w.Write((byte)Op.State);inline.WriteInline(w);});
        Check(packet.Length==512*1024,"largest inline state still fits the original revision envelope");
        Reject(()=>new StatePages(2).Capture(w=>{
            var bytes=new byte[block];
            for(int i=0;i<StatePages.Limit/block;i++)w.Write(bytes);
            w.Write((byte)0);
        }),"oversize state rejected while serializing");
        foreach(int length in new[]{limit+1,8*block,8*block+1,12*block+313}){
            var source=new byte[length];new Random(length).NextBytes(source);
            var send=new StatePages(9);send.Capture(w=>w.Write(source));
            var receive=new StatePages(9);
            bool blocked=false;
            while(!send.Complete){
                int start=send.Offset;
                Check(!send.TryQueue(h,bytes=>false) && send.Offset==start,"queue refusal keeps unsent offset");
                while(send.CanSend){
                    send.TryQueue(h,bytes=>{
                        g.Read(bytes,bytes.Length,(op,r)=>{
                            if(op!=Op.StatePage)throw new Exception("wrong page opcode");
                            receive.Receive(r);
                        });
                        if(send.Offset+block<length && receive.Complete)throw new Exception("early completion");
                        return true;
                    });
                }
                if(!send.Complete){
                    blocked|=send.Offset-send.Confirmed==StatePages.Window;
                    int confirmed=send.Confirmed;
                    Reject(()=>send.Confirm(9,confirmed+1),"partial page acknowledgement rejected");
                    Reject(()=>send.Confirm(9,send.Offset+block),"unsent acknowledgement rejected");
                    Check(!send.Confirm(8,send.Offset) && send.Confirmed==confirmed,"wrong state ACK cannot advance window");
                    var ack=g.Write(Op.StatePageAck,w=>{w.Write(9UL);w.Write(receive.Offset);});
                    h.Read(ack,ack.Length,(op,r)=>{
                        if(op!=Op.StatePageAck || !send.Confirm(r.ReadUInt64(),r.ReadInt32()))throw new Exception("bad ACK");
                    });
                    if(!send.CanSend)throw new Exception("window did not reopen");
                }
            }
            using(var reader=receive.Open())Check(receive.Complete && blocked && reader.ReadBytes(length).SequenceEqual(source),
                length+" state bytes survive bounded window and page retries");
        }
        var broken=new StatePages(17);
        Reject(()=>broken.Receive(Page(17,StatePages.Limit+1,0,block)),"oversize declaration refused before staging");
        Reject(()=>broken.Receive(Page(17,limit,0,block)),"inline frame cannot start a paged transfer");
        Reject(()=>broken.Receive(Page(17,8*block,block,block)),"missing initial page");
        Reject(()=>broken.Receive(Page(17,8*block,0,block-1)),"short non-final page");
        broken.Receive(Page(17,8*block,0,block));
        bool unopened=false;
        try{broken.Open();}catch(InvalidOperationException){unopened=true;}
        Check(unopened,"partial assembly unavailable to state parser");
        Reject(()=>broken.Receive(Page(17,8*block,0,block)),"duplicate page");
        Reject(()=>broken.Receive(Page(17,8*block,2*block,block)),"skipped page");
        Reject(()=>broken.Receive(Page(17,8*block+1,block,block)),"inconsistent total");
        Reject(()=>broken.Receive(Page(18,8*block,block,block)),"different revision during assembly");
        Check(broken.Offset==block && !broken.Complete,"invalid pages never advance assembly");
        Action<Op,BinaryReader> never=(op,r)=>{throw new Exception("invalid page reached handler");};
        Deliver(g,h,g.Write(Op.StatePage,w=>w.Write(new byte[17])),never);
        Deliver(h,g,h.Write(Op.StatePageAck,w=>w.Write(new byte[12])),never);
        Deliver(h,g,h.Write(Op.StatePage,w=>w.Write(new byte[16])),never);
        Deliver(h,g,h.Write(Op.StatePage,w=>w.Write(new byte[17+block])),never);
        Deliver(g,h,g.Write(Op.StatePageAck,w=>w.Write(new byte[11])),never);
        Check(true,"wire rejects wrong page roles and malformed message sizes");
    }
    static void Main(){
        Check(BenchRules.Valid(2565,64) && !BenchRules.Valid(2605,65) && !BenchRules.Valid(44,1),"bounded workbench mesh packets");
        Check(BenchRules.Near(49,3) && !BenchRules.Near(float.NaN,1) && !BenchRules.Near(256,2) && !BenchRules.Near(4,9999),"workbench preview proximity and scale");
        var h=new Wire(true,17);var g=new Wire(false,99);
        Action<Op,BinaryReader> never=(op,r)=>{throw new Exception("unexpected "+op);};
        Action<Op,BinaryReader> hello=(op,r)=>{if(op!=Op.Hello)throw new Exception();};
        Deliver(h,g,h.Write(Op.State),never);
        var wrong=h.Write(Op.Hello);new Wire(true,5).Read(wrong,wrong.Length,never);
        Check(!g.Paired,"unpaired and wrong-role packets ignored");
        Deliver(g,h,g.Write(Op.Hello),hello);
        Deliver(h,g,h.Write(Op.Hello),hello);
        Deliver(g,h,g.Write(Op.Hello),hello);
        Check(g.Paired && h.Paired,"role handshake over mock Steam");
        Check(h.Write(Op.Hello).Length==26 && g.Write(Op.Joined).Length==26,"legacy handshake and Joined framing preserved");
        var extension=g.Write(Op.Capabilities,w=>w.Write((byte)1));
        var invalid=(byte[])extension.Clone();invalid[26]=0;
        Deliver(g,h,invalid,never);
        Deliver(g,h,g.Write(Op.Story,w=>w.Write(1)),never);
        bool negotiated=false;
        Deliver(g,h,extension,(op,r)=>negotiated=op==Op.Capabilities && r.ReadByte()==1);
        Check(negotiated,"reject invalid capabilities and guest-authored story without consuming a valid sequence");
        var optIn=g.Write(Op.StackDelta,w=>w.Write((byte)1));
        Deliver(g,h,g.Write(Op.StackDelta),never);
        Deliver(g,h,g.Write(Op.StackDelta,w=>w.Write((byte)2)),never);
        int opts=0;
        Deliver(g,h,optIn,(op,r)=>{if(op==Op.StackDelta && r.ReadByte()==1)opts++;});
        Deliver(g,h,optIn,never);
        Check(opts==1,"malformed or duplicate stack negotiation cannot consume a valid request");
        var ledger=new BuildingLedger();var other=new BuildingLedger();
        ledger.Add(10,9,-1,23);ledger.Add(7,6,0,42);
        other.Add(7,6,0,42);other.Add(10,9,-1,23);
        Check(ledger.Digest()==other.Digest(),"hash independent of Unity enumeration order");
        other.Add(10,9,-1,23);
        Check(ledger.Digest()!=other.Digest() && ledger.Buckets[10]!=other.Buckets[10] &&
            ledger.Buckets[7]==other.Buckets[7],"extra object changes only its own bucket");
        Check(BuildingLedger.Pose(0,0,0,0,0,0)==BuildingLedger.Pose(.0001f,0,0,0,360,0) &&
            BuildingLedger.Pose(.002f,0,0,0,0,0)!=BuildingLedger.Pose(0,0,0,0,0,0),"pose quantization and full-turn canonicalization");
        var digest=h.Write(Op.BuildDigest,w=>{w.Write(5u);w.Write(9UL);w.Write(2);w.Write(ledger.Digest());});
        Check(digest.Length==50,"state comparison costs 24 bytes plus the world header");
        Deliver(g,h,g.Write(Op.BuildDigest,w=>w.Write(new byte[24])),never);
        Deliver(h,g,h.Write(Op.BuildReply,w=>w.Write(new byte[13])),never);
        Deliver(g,h,g.Write(Op.BuildReply,w=>{w.Write(new byte[12]);w.Write((byte)1);}),never);
        Deliver(h,g,h.Write(Op.BuildFrame,w=>{w.Write(3UL);w.Write((byte)Op.Place);w.Write(0);}),never);
        bool delivered=false;
        Deliver(h,g,digest,(op,r)=>delivered=op==Op.BuildDigest);
        Check(delivered,"role and framing failures do not consume a valid digest");
        Func<int,byte[]> siteFrame=length=>h.Write(Op.BuildFrame,w=>{
            w.Write(10UL);w.Write((byte)Op.BuildSite);
            w.Write(25u);w.Write(2);w.Write(length==44?256:1);
            if(length>=40)w.Write(41);
            if(length==44)w.Write(1u);
            w.Write(new byte[24]);
        });
        var site=siteFrame(40);
        Deliver(h,g,h.Write(Op.BuildSite,w=>w.Write(new byte[40])),never);
        Deliver(h,g,siteFrame(36),never);
        Deliver(h,g,h.Write(Op.BuildFrame,w=>{w.Write(10UL);w.Write((byte)Op.BuildSite);w.Write(new byte[41]);}),never);
        int siteFrames=0;
        Action<Op,BinaryReader> readSite=(op,r)=>{
            if(op!=Op.BuildFrame || r.ReadUInt64()!=10 || (Op)r.ReadByte()!=Op.BuildSite ||
               r.ReadUInt32()!=25 || r.ReadInt32()!=2 || r.ReadInt32()!=(siteFrames==0?1:256) ||
               r.ReadInt32()!=41 || (siteFrames!=0 && r.ReadUInt32()!=1))throw new Exception("bad site identity");
            siteFrames++;
        };
        Deliver(h,g,site,readSite);
        Deliver(h,g,siteFrame(44),readSite);
        Check(siteFrames==2,"wire accepts revisioned site and generated product identities after bare and recipe-less rejections");
        var cue=new ActionCue();
        cue.Update(0,1);cue.Update(0,2);cue.Update(1,3);
        Check(cue.State==0 && cue.Until==7,"earlier reply preserves latest pending action");
        cue.Update(2,4);cue.Update(1,5);
        Check(cue.State==2 && cue.Until>5 && cue.Until<6,"rejection expires and ignores unmatched success");
        cue.Update(0,7);cue.Update(1,8);
        Check(cue.State==1 && cue.Until==8.75f,"new action confirms after prior rejection");
        Action<int,int> ask=(size,expected)=>{
            int seen=0;
            Deliver(g,h,g.Write(Op.Use,w=>w.Write(new byte[size])),(op,r)=>{if(op==Op.Use)seen++;});
            if(seen!=expected)throw new Exception("item use framing "+size);
        };
        ask(19,0);ask(21,0);ask(20,1);
        Deliver(h,g,h.Write(Op.Use,w=>w.Write(new byte[20])),never);
        Check(true,"item use travels only from guest to host and only at its exact size");
        int stories=0;
        var progress=h.Write(Op.Story,w=>w.Write(121));
        Deliver(h,g,progress,(op,r)=>{if(op==Op.Story && r.ReadInt32()==121)stories++;});
        Deliver(h,g,progress,never);
        Check(stories==1,"only one host story packet accepted across a duplicate");
        var city=h.Write(Op.City,w=>{w.Write(-4);w.Write(45);});
        Deliver(g,h,g.Write(Op.City,w=>w.Write(0L)),never);
        Deliver(h,g,h.Write(Op.City,w=>w.Write(1)),never);
        Deliver(h,g,h.Write(Op.City,w=>w.Write(new byte[4097*8])),never);
        bool cityApplied=false;
        Deliver(h,g,city,(op,r)=>cityApplied=op==Op.City && r.ReadInt32()==-4 && r.ReadInt32()==45);
        Deliver(h,g,city,never);
        Check(cityApplied,"city frames reject guest authorship, malformed lengths, oversized tables and duplicates");
        var medal=h.Write(Op.Achievement,w=>w.Write(7));
        Deliver(g,h,g.Write(Op.Achievement,w=>w.Write(7)),never);
        Deliver(h,g,h.Write(Op.Achievement),never);
        Deliver(h,g,h.Write(Op.Achievement,w=>w.Write(0L)),never);
        int medals=0;
        Deliver(h,g,medal,(op,r)=>{if(op==Op.Achievement && r.ReadInt32()==7)medals++;});
        Deliver(h,g,medal,never);
        Check(medals==1,"achievement frames reject guest authorship, other lengths and duplicates");
        const Op dialogue=Op.Dialogue;
        Action<BinaryWriter> line=w=>{w.Write(-17);w.Write(2);w.Write((ushort)3);w.Write((ushort)2);w.Write(true);};
        var frame=h.Write(dialogue,line);
        Deliver(g,h,g.Write(dialogue,line),never);
        Deliver(h,g,h.Write(dialogue,w=>w.Write(0)),never);
        foreach(int offset in new[]{30,36,38}){
            var brokenLine=(byte[])frame.Clone();brokenLine[offset]=(byte)(offset==38?2:0);
            Deliver(h,g,brokenLine,never);
        }
        int shown=0;
        Action<Op,BinaryReader> show=(op,r)=>{if(op==dialogue && r.ReadInt32()==-17 && r.ReadInt32()==2 &&
            r.ReadUInt16()==3 && r.ReadUInt16()==2 && r.ReadBoolean())shown++;};
        Deliver(h,g,frame,show);Deliver(h,g,frame,never);
        Check(shown==1,"host dialogue line, page and choices delivered once after malformed frames");
        bool closed=false;
        Deliver(h,g,h.Write(dialogue,w=>w.Write(new byte[13])),(op,r)=>closed=op==dialogue && r.ReadInt32()==0);
        Check(closed,"host dialogue close reached guest");
        Func<int,int,Action<BinaryWriter>> trade=(count,encodedLines)=>w=>{w.Write(new byte[13]);w.Write(count);w.Write(new byte[encodedLines*12]);};
        Deliver(h,g,h.Write(Op.Trade,trade(1,1)),never);
        foreach(var broken in new[]{trade(2,1),trade(9,9),trade(-1,0),trade(0,1)})Deliver(g,h,g.Write(Op.Trade,broken),never);
        int deals=0;
        var deal=g.Write(Op.Trade,trade(8,8));
        Deliver(g,h,deal,(op,r)=>{if(op==Op.Trade)deals++;});
        Deliver(g,h,deal,never);
        Check(deals==1,"trade frames reject host authorship, wrong line counts, more than eight lines and duplicates");
        Func<int,int,Action<BinaryWriter>> plea=(count,encodedLines)=>w=>{w.Write(42u);w.Write(7);w.Write(count);w.Write(new byte[encodedLines*8]);};
        foreach(var broken in new[]{plea(2,1),plea(9,9),plea(-1,0)}){Deliver(g,h,g.Write(Op.BuildHelp,broken),never);Deliver(h,g,h.Write(Op.BuildHelp,broken),never);}
        int pleas=0;
        Deliver(g,h,g.Write(Op.BuildHelp,plea(2,2)),(op,r)=>{if(op==Op.BuildHelp)pleas++;});
        Deliver(h,g,h.Write(Op.BuildHelp,plea(0,0)),(op,r)=>{if(op==Op.BuildHelp)pleas++;});
        Check(pleas==2,"build help travels both ways and rejects wrong or oversized lists");
        Action<BinaryWriter> touch=w=>{w.Write(9u);w.Write(-17);w.Write((byte)2);};
        var request=g.Write(Op.Trigger,touch);
        Deliver(h,g,h.Write(Op.Trigger,touch),never);
        Deliver(g,h,g.Write(Op.Trigger),never);
        var corrupt=(byte[])request.Clone();corrupt[34]=4;Deliver(g,h,corrupt,never);
        int touches=0;
        Deliver(g,h,request,(op,r)=>{if(op==Op.Trigger && r.ReadUInt32()==9 && r.ReadInt32()==-17 && r.ReadByte()==2)touches++;});
        Deliver(g,h,request,never);
        Check(touches==1,"only well-framed guest trigger requests reach the host, once");
        int talks=0;
        var visitDialogue=g.Write(Op.Trigger,w=>{w.Write(9u);w.Write(-17);w.Write((byte)3);});
        Deliver(g,h,visitDialogue,(op,r)=>{if(op==Op.Trigger && r.ReadUInt32()==9 && r.ReadInt32()==-17 && r.ReadByte()==3)talks++;});
        Check(talks==1,"dialogue trigger uses the same validated guest visit frame");
        var h2=new Wire(true,47);var g2=new Wire(false,77);
        Deliver(g,h2,new Wire(false,191).Write(Op.Hello),hello);
        Deliver(h,g2,new Wire(true,192).Write(Op.Hello),hello);
        for(int i=0;i<5;i++){
            Deliver(h2,g2,h2.Write(Op.Hello),hello);
            Deliver(g2,h2,g2.Write(Op.Hello),hello);
        }
        Check(h2.Paired && g2.Paired && h2.Remote==77 && g2.Remote==47,"recover two stale reconnect candidates");
        var valid=h.Write(Op.Hello);
        var bad=(byte[])valid.Clone();bad[4]=2;
        Deliver(h,g,bad,never);
        bad=(byte[])valid.Clone();bad[25]=255;
        Deliver(h,g,bad,never);
        bad=(byte[])valid.Clone();bad[25]=(byte)Op.Ack;
        Deliver(h,g,bad,never);
        bool accepted=false;
        Deliver(h,g,valid,(op,r)=>accepted=true);
        Check(accepted,"invalid role, opcode and truncated ACK cannot consume a sequence");
        var partial=new Checkpoint();
        partial.Start(new byte[Checkpoint.Block+1]);
        partial.Send(new BinaryWriter(Stream.Null));
        Reject(()=>partial.Ack(1),"partial block cannot reopen checkpoint window");
        var sender=new Checkpoint();var receiver=new Checkpoint();
        var small=new byte[Checkpoint.Block+33];new Random(34).NextBytes(small);sender.Start(small);
        Func<byte[],bool> transmit=bytes=>{
            Deliver(h,g,bytes,(op,r)=>receiver.Receive(r));return true;
        };
        Check(!sender.TryQueue(h,bytes=>false) && sender.Offset==0 && sender.CanSend,
            "Steam queue refusal preserves initial checkpoint offset");
        Check(sender.TryQueue(h,transmit) && receiver.Offset==Checkpoint.Block && !sender.Done,
            "retry delivers first block once despite wire sequence gap");
        sender.Ack(receiver.Offset);
        Check(!sender.TryQueue(h,bytes=>false) && sender.Offset==sender.Confirmed && !sender.Done,
            "Steam queue refusal preserves short final block");
        Check(sender.TryQueue(h,transmit) && receiver.Done && receiver.Data.SequenceEqual(small),
            "retried checkpoint matches original exactly");
        sender.Ack(receiver.Offset);sender.Release();sender.Ack(receiver.Offset);
        Check(sender.Done && !sender.CanSend && sender.Data==null && sender.Length==small.Length,
            "final acknowledgement stays idempotent after buffer release");
        var a=new Checkpoint();var b=new Checkpoint();
        var data=new byte[7*1024*1024+111];new Random(17).NextBytes(data);a.Start(data);
        bool limited=false;
        while(!a.Done){
            while(a.CanSend){
                var chunk=h.Write(Op.Chunk,a.Send);
                Deliver(h,g,chunk,(op,r)=>b.Receive(r));
                Deliver(h,g,chunk,never);
            }
            if(!a.Done)limited|=a.Offset-a.Confirmed==262144;
            Deliver(g,h,g.Write(Op.Ack,w=>w.Write(b.Offset)),(op,r)=>a.Ack(r.ReadInt32()));
        }
        Check(limited && a.Confirmed==data.Length,"bounded in-flight window and final ACK");
        Check(b.Done && b.Data.SequenceEqual(data),"7 MiB checkpoint, short last block, duplicates ignored");
        Reject(()=>a.Ack(data.Length+1),"acknowledgement past end");
        Reject(()=>new Checkpoint().Start(new byte[0]),"empty save");
        Reject(()=>new Checkpoint().Receive(new BinaryReader(new MemoryStream(new byte[]{1,0,0,0,0,0,0,0}))),"truncated block");
        Reject(()=>new Checkpoint().Receive(new BinaryReader(new MemoryStream(new byte[]{1,0,0,0,1,0,0,0,1}))),"wrong offset");
        Reject(()=>new Checkpoint().Receive(new BinaryReader(new MemoryStream(new byte[]{1,0,0,8,0,0,0,0,1}))),"oversized save");
        PageTests(h,g);
        int balance=200;
        var buy=g.Write(Op.Buy,w=>{w.Write(1);w.Write(1);w.Write(2);w.Write(1);w.Write(3);w.Write(2);w.Write(4);});
        Deliver(g,h,buy,(op,r)=>{
            int total;
            if(r.ReadInt32()!=1 || r.ReadInt32()!=1)throw new Exception("buy identity");
            if(Rules.Price(Rules.Items(r),id=>id*10,balance,out total))balance-=total;
        });
        Deliver(g,h,buy,never);
        Check(balance==90,"multi-line shop price and exactly one debit");
        var stale=new Wire(false,101);
        Deliver(stale,h,stale.Write(Op.Hello),never);
        Deliver(stale,h,stale.Write(Op.Buy),never);
        Check(h.Remote==99,"stale peer rejected");
        var lines=new Dictionary<int,int>{{1,2}};int cost;
        Check(!Rules.Price(lines,k=>50,balance,out cost),"simultaneous overspend rejected");
        Check(!Rules.Price(lines,k=>-1,balance,out cost),"locked item rejected");
        Check(!Rules.Price(lines,k=>int.MaxValue,int.MaxValue,out cost),"price overflow rejected");
        Check(Rules.Transfer(-2,12,2,2,0)&&Rules.Transfer(12,-2,2,2,0),"deposit and withdrawal");
        Check(!Rules.Transfer(-2,12,2,1,0),"insufficient stock");
        Check(!Rules.Transfer(-2,12,-1,2,0),"negative transfer");
        Check(!Rules.Transfer(-2,12,2,2,int.MaxValue),"full destination");
        Check(!Rules.Transfer(-1,12,1,1,1),"no direct global money transfers");
        Check(Rules.Transfer(-2,-5,1,1,0) && !Rules.Transfer(-2,-4,1,1,0),"workhall allowed and equipment isolated");
        Console.WriteLine(n+" world checks passed");
    }
}
