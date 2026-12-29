using System;
using System.IO;
using System.Collections.Generic;

internal enum Op:byte {Hello,Chunk,Ack,Joined,State,Move,Buy,Craft,Pickup,Removed,Output,Result,Bye,StateAck,Scene,Tool,Place,Drag,Drop,Ping,Objectives,Trade,Bench,BuildSite,Capabilities,Story,Trigger,StackDelta,BuildHello,BuildFrame,BuildDigest,BuildReply,City,StatePage,StatePageAck,BuyReceipt,BuildDeposit,Install,ByeAck,Achievement,BuildHelp,Dialogue,Use}
// One counter per action type. World replies are reliable and ordered.
internal struct ActionCue {
    int outstanding;
    public int State {get;private set;}
    public float Until {get;private set;}
    public float Started {get;private set;}
    public void Update(int state,float now){
        if(state==0)outstanding++;
        else if(outstanding==0 || --outstanding>0)return;
        State=state;Started=now;
        Until=now+(state==0?5f:state==1?.75f:1.6f);
    }
}
// Room for sustained 20 Hz motion over two 500 ms round trips plus
// scheduling jitter. The byte limit separately bounds large spawn bursts.
internal struct SceneWindow {
    const int MaxPackets=32,MaxBytes=64*1024;
    int bytes,packets,coveredBytes,coveredPackets;
    public bool Full {get{return packets>=MaxPackets || bytes>=MaxBytes;}}
    public bool TrySend(byte[] payload,Func<byte[],bool> send){
        if(Full || payload.Length>MaxBytes-bytes || !send(payload))return false;
        bytes+=payload.Length;packets++;
        return true;
    }
    // Full 64-pose frames that still fit, with room for each frame header.
    public int Frames {get{return Math.Max(0,Math.Min(MaxPackets-packets,(MaxBytes-bytes)/2304));}}
    public void MarkState(){coveredBytes=bytes;coveredPackets=packets;}
    public void Acknowledge(){
        bytes-=coveredBytes;packets-=coveredPackets;
        coveredBytes=coveredPackets=0;
    }
}
internal class Wire {
    public readonly bool Host;
    public readonly long Local;
    public long Remote {get;private set;}
    public bool LegacyPeer {get;private set;}
    public bool Paired {get;private set;}
    // A discovery packet can hint at a restart, never authorize one.
    public bool ReplacementProbe {get;private set;}
    public bool PeerEnded {get;private set;}
    public void StartPoll(){ReplacementProbe=false;}
    int sent,received,probes;
    const int Version=0x43545705;
    public Wire(bool host,long id){Host=host; Local=id;}
    public byte[] Write(Op op,Action<BinaryWriter> body=null){
        return Encode(op,body,null);
    }
    internal byte[] WriteChunk(int count,Action<BinaryWriter> body){
        if(count<1 || count>Checkpoint.Block)throw new ArgumentOutOfRangeException("count");
        // A fresh packet belongs to the transport. Avoid copying its 64 KiB payload again.
        return Encode(Op.Chunk,body,new byte[26+8+count]);
    }
    byte[] Encode(Op op,Action<BinaryWriter> body,byte[] packet){
        using(var stream=packet==null?new MemoryStream():new MemoryStream(packet))
        using(var w=new BinaryWriter(stream)){
            // Both PCs can have a previous session's greeting queued at reconnect.
            // Periodically rediscover while waiting for a reply to our own nonce.
            bool discover=op==Op.Hello && !Paired && Remote!=0 && ++probes%3==0;
            w.Write(Version);w.Write(Host);w.Write(Local);w.Write(discover?0L:Remote);
            w.Write(++sent);w.Write((byte)op);
            if(body!=null)body(w);
            if(stream.Length>512*1024)throw new InvalidDataException("World message too large");
            if(packet!=null && stream.Position!=packet.Length)throw new InvalidDataException("Chunk size changed");
            return packet??stream.ToArray();
        }
    }
    public void Read(byte[] bytes,int size,Action<Op,BinaryReader> consume){
        if(bytes==null || size<26 || size>512*1024 || size>bytes.Length || bytes[4]>1)return;
        using(var r=new BinaryReader(new MemoryStream(bytes,0,size,false))){
            int version=r.ReadInt32();
            if(r.ReadBoolean()==Host)return;
            if(version!=Version){
                if(!Paired && version==0x43545704 && size==26 && bytes[25]==(byte)Op.Hello)LegacyPeer=true;
                return;
            }
            long from=r.ReadInt64(),to=r.ReadInt64();
            int seq=r.ReadInt32(); Op op=(Op)r.ReadByte();
            if(Paired && Host && from!=0 && from!=Remote && to==0 && seq>0 && op==Op.Hello && size==26)
                ReplacementProbe=true;
            if(from==0 || seq<=0 || (to!=Local && !(op==Op.Hello && !Paired && to==0)))return;
            // Check framing before advancing the sequence or changing session state.
            if(op>Op.Use)return;
            switch(op){
                case Op.Hello:case Op.Joined:case Op.StateAck:case Op.ByeAck:case Op.Bye:if(size!=26)return;break;
                case Op.Install:
                    if(size<58 || size>58+512*4 || size!=58L+4L*BitConverter.ToInt32(bytes,54))return;
                    break;
                case Op.StatePage:if(Host || size<43 || size>42+65536)return;break;
                case Op.StatePageAck:if(!Host || size!=38)return;break;
                case Op.BuyReceipt:if(Host || size!=35 || bytes[30]>2 || BitConverter.ToInt32(bytes,31)<(bytes[30]==2?-1:0) || (bytes[30]==0 && BitConverter.ToInt32(bytes,31)!=0))return;break;
                case Op.Buy:
                    if(!Host || size<46 || size>38+64*8 || size!=38L+8L*BitConverter.ToInt32(bytes,34))return;
                    break;
                case Op.BuildDeposit:
                    if(!Host || size<82 || size>66+64*16 || size!=66L+16L*BitConverter.ToInt32(bytes,62))return;
                    break;
                case Op.Trade:
                    if(!Host || size<43 || size>43+8*12 || size!=43L+12L*BitConverter.ToInt32(bytes,39))return;
                    break;
                case Op.BuildHelp:
                    if(size<38 || size>38+8*8 || size!=38L+8L*BitConverter.ToInt32(bytes,34))return;
                    break;
                case Op.BuildSite:return; // v5 only accepts revisioned, identity-checked sites
                case Op.BuildFrame:
                    if(Host || size<36 || !BuildingLedger.Frame((Op)bytes[34]))return;
                    if((Op)bytes[34]==Op.BuildSite && size!=75 && size!=79)return;
                    break;
                case Op.BuildDigest:if(Host || size!=50)return;break;
                case Op.BuildReply:
                    if(!Host || (size!=39 && size!=551) || bytes[38]>2 || (bytes[38]==1)!=(size==551))return;
                    break;
                case Op.BuildHello:case Op.StackDelta:case Op.Capabilities:if(size!=27 || bytes[26]!=1)return;break;
                case Op.Trigger:if(!Host || size!=35 || bytes[34]>3)return;break;
                case Op.Dialogue:
                    if(Host || size!=39 || bytes[38]>1)return;
                    if(BitConverter.ToInt32(bytes,26)==0){
                        if(BitConverter.ToInt64(bytes,30)!=0 || bytes[38]!=0)return;
                    }else if(BitConverter.ToInt32(bytes,30)<=0 || BitConverter.ToUInt16(bytes,36)==0)return;
                    break;
                case Op.Use:if(!Host || size!=46)return;break;
                case Op.Story:if(Host || size<=26)return;break;
                case Op.City:if(Host || size<34 || size>26+4096*8 || (size-26)%8!=0)return;break;
                case Op.Achievement:if(Host || size!=30)return;break;
                case Op.Result:if(size!=28 || bytes[27]>1)return;break;
                case Op.Ack:if(size!=30)return;break;
                case Op.Chunk:if(size<35 || size>34+Checkpoint.Block)return;break;
            }
            if(!Paired && op==Op.Hello && Remote!=from){Remote=from;received=probes=0;}
            if(Remote!=from || seq<=received)return;
            if(op==Op.Hello && to==Local)Paired=true;
            if(op!=Op.Hello && (!Paired || to!=Local))return;
            received=seq;
            if(op==Op.Bye)PeerEnded=true;
            consume(op,r);
        }
    }
}

// Steam reliable packets arrive in order. Limit outstanding data to 256 KiB.
internal class Checkpoint {
    public const int Limit=128*1024*1024, Block=65536;
    public byte[] Data;
    public int Offset,Confirmed;
    public int Length {get;private set;}
    public bool Done {get{return Length!=0 && Offset==Length;}}
    public bool CanSend {get{return Data!=null && !Done && Offset-Confirmed<4*Block;}}
    public void Start(byte[] data){
        if(data.Length<1 || data.Length>Limit)throw new InvalidDataException("Checkpoint outside 1 B - 128 MiB");
        if(Length!=0)throw new InvalidOperationException("Checkpoint already started");
        Data=data;Length=data.Length;
    }
    public void Send(BinaryWriter w){
        if(!CanSend)throw new InvalidOperationException();
        int n=Math.Min(Block,Data.Length-Offset);
        w.Write(Data.Length);w.Write(Offset);w.Write(Data,Offset,n);Offset+=n;
    }
    // An unsuccessful Steam send did not enqueue the message. Retry that
    // block only, using a fresh wire sequence. Never replay a queued block.
    public bool TryQueue(Wire wire,Func<byte[],bool> enqueue){
        int before=Offset;
        if(!CanSend)throw new InvalidOperationException();
        if(enqueue(wire.WriteChunk(Math.Min(Block,Length-before),Send)))return true;
        Offset=before;
        return false;
    }
    public void Release(){
        if(!Done)throw new InvalidOperationException("Incomplete checkpoint");
        Data=null;
    }
    public void Ack(int offset){
        if(Length==0 || offset<Confirmed || offset>Offset || (offset!=Length && offset%Block!=0))
            throw new InvalidDataException("Invalid checkpoint acknowledgement");
        Confirmed=offset;
    }
    public void Receive(BinaryReader r){
        int total=r.ReadInt32(),at=r.ReadInt32();
        int n=Math.Min(Block,total-Offset);
        if(total<=0 || total>Limit || at!=Offset || Done || n<=0 ||
           (Data!=null && Data.Length!=total) || r.BaseStream.Length-r.BaseStream.Position!=n)
            throw new InvalidDataException("Incomplete or unordered checkpoint");
        if(Data==null){Data=new byte[total];Length=total;}
        if(r.Read(Data,Offset,n)!=n)throw new EndOfStreamException();
        Offset+=n;
    }
}
internal static class Rules {
    public static int Count(BinaryReader r,int max=4096){
        int n=r.ReadInt32();
        if(n<0 || n>max)throw new InvalidDataException("Invalid count");
        return n;
    }
    public static bool Storage(long key){
        // Standard world objects, drone landing pad and factory storage. Never money or equipment.
        return key>0 || key==-3 || (key<=-5 && key>=-9);
    }
    public static bool Transfer(long from,long to,int amount,int available,int target){
        return ((from==-2 && Storage(to)) || (to==-2 && Storage(from))) &&
               amount>0 && amount<=available && target>=0 && target<=int.MaxValue-amount;
    }
    public static bool Price(Dictionary<int,int> lines,Func<int,int> price,int balance,out int total){
        total=0;
        if(lines.Count==0 || lines.Count>64)return false;
        foreach(var line in lines){
            if(line.Value<=0 || line.Value>9999)return false;
            int unit=price(line.Key);
            if(unit<0 || (long)unit*line.Value+total>balance)return false;
            total+=unit*line.Value;
        }
        return true;
    }
    public static Dictionary<int,int> Items(BinaryReader r,int max=4096){
        int n=Count(r,max);
        var items=new Dictionary<int,int>();
        long total=0;
        for(int i=0;i<n;i++){
            int id=r.ReadInt32(),amount=r.ReadInt32();
            total+=amount;
            if(amount<0 || total>int.MaxValue || items.ContainsKey(id))throw new InvalidDataException("Invalid inventory");
            items.Add(id,amount);
        }
        return items;
    }
}

// Deterministic diagnostics, never used for authorization. One pass over actual
// components at each checkpoint catches changes made outside the Harmony hooks.
internal sealed class BuildingLedger {
    struct Record:IComparable<Record>{
        public uint id; public int asset,index; public ulong value;
        public int CompareTo(Record b){
            int n=id.CompareTo(b.id);
            if(n==0)n=asset.CompareTo(b.asset);
            if(n==0)n=index.CompareTo(b.index);
            return n!=0?n:value.CompareTo(b.value);
        }
    }
    readonly List<Record> records=new List<Record>();
    public readonly ulong[] Buckets=new ulong[64];
    readonly int[] sizes=new int[64];
    public int Count {get{return records.Count;}}
    public static bool Frame(Op op){return op==Op.Scene || op==Op.BuildSite || op==Op.State;}
    public void Clear(){records.Clear();}
    public void Add(uint id,int asset,int index,ulong hash){
        records.Add(new Record{id=id,asset=asset,index=index,value=hash});
    }
    // xxHash64 short-input path, using fixed integer lanes (little endian).
    const ulong P1=11400714785074694791UL,P2=14029467366897019727UL,
        P3=1609587929392839161UL,P4=9650029242287828579UL,P5=2870177450012600261UL;
    static ulong Rol(ulong x,int n){return (x<<n)|(x>>(64-n));}
    public static ulong Mix(ulong hash,int value){
        unchecked{return Rol(hash^((uint)value*P1),23)*P2+P3;}
    }
    static ulong Lane(ulong h,ulong v){
        unchecked{return Rol(h^(Rol(v*P2,31)*P1),27)*P1+P4;}
    }
    static ulong Finish(ulong h){
        unchecked{h=(h^(h>>33))*P2;h=(h^(h>>29))*P3;return h^(h>>32);}
    }
    public static int Quantize(double x){
        if(double.IsNaN(x)||double.IsInfinity(x)||Math.Abs(x)>2147483646)return int.MinValue;
        return (int)Math.Round(x,MidpointRounding.AwayFromZero);
    }
    public static ulong Pose(float px,float py,float pz,float ax,float ay,float az){
        // Unity applies Euler rotations in Z, X, Y order. Canonicalize q and -q.
        const double r=Math.PI/360;
        double sx=Math.Sin(ax*r),cx=Math.Cos(ax*r),sy=Math.Sin(ay*r),cy=Math.Cos(ay*r),
               sz=Math.Sin(az*r),cz=Math.Cos(az*r);
        int x=Quantize((cy*sx*cz+sy*cx*sz)*32767),y=Quantize((sy*cx*cz-cy*sx*sz)*32767),
            z=Quantize((cy*cx*sz-sy*sx*cz)*32767),w=Quantize((cy*cx*cz+sy*sx*sz)*32767);
        if((w!=0?w:x!=0?x:y!=0?y:z)<0){x=-x;y=-y;z=-z;w=-w;}
        ulong h=Mix(Mix(Mix(P5+28,Quantize(px*1000d)),Quantize(py*1000d)),Quantize(pz*1000d));
        return Finish(Mix(Mix(Mix(Mix(h,x),y),z),w));
    }
    public ulong Digest(){
        Array.Clear(sizes,0,64);
        records.Sort();
        for(int i=0;i<64;i++)Buckets[i]=P5;
        foreach(var row in records){
            int b=(int)(row.id%64);
            ulong key=unchecked(((ulong)(uint)row.asset<<32)|row.id);
            ulong value=Finish(Mix(Lane(Lane(P5+20,key),row.value),row.index));
            Buckets[b]=Lane(Buckets[b],value);sizes[b]++;
        }
        ulong root=Mix(P5,Count);
        for(int i=0;i<64;i++){
            Buckets[i]=Finish(Mix(Buckets[i],sizes[i]));
            root=Lane(root,Buckets[i]);
        }
        return Finish(root);
    }
}
