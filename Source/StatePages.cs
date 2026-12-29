using System;
using System.IO;

// Exactly one logical State per revision. Steam already guarantees ordering
// and retransmission. A refused enqueue is the only page we retry ourselves.
internal sealed class StatePages {
    public const int InlineLimit=512*1024-35; // Wire + BuildFrame headers
    public const int Limit=8*1024*1024, Page=64*1024, Window=4*Page;
    public readonly ulong Revision;
    readonly Body data=new Body();
    public int Length {get;private set;}
    public int Offset {get;private set;}
    public int Confirmed {get;private set;}
    public bool Complete {get{return Length!=0 && Offset==Length;}}
    public bool CanSend {get{return Offset<Length && Offset-Confirmed<Window;}}

    // WriteState backpatches record counts. Enforce the cap *during*
    // serialization, before MemoryStream can grow to a huge invalid size.
    sealed class Body:MemoryStream {
        void Check(long end){
            if(end>Limit)throw new InvalidDataException("Live state exceeds 8 MiB");
        }
        public override void Write(byte[] bytes,int at,int count){
            Check(Position+count);base.Write(bytes,at,count);
        }
        public override void WriteByte(byte value){Check(Position+1);base.WriteByte(value);}
        public override void SetLength(long size){Check(size);base.SetLength(size);}
    }
    public StatePages(ulong revision){
        if(revision==0)throw new InvalidDataException("Missing state revision");
        Revision=revision;
    }
    public void Capture(Action<BinaryWriter> write){
        if(Length!=0)throw new InvalidOperationException();
        using(var w=new BinaryWriter(data,System.Text.Encoding.UTF8,true))write(w);
        Length=(int)data.Length;
        if(Length==0)throw new InvalidDataException("Empty live state");
    }
    public void WriteInline(BinaryWriter w){
        if(Length==0 || Length>InlineLimit)throw new InvalidOperationException();
        w.Write(data.GetBuffer(),0,Length);
    }
    public bool TryQueue(Wire wire,Func<byte[],bool> enqueue){
        if(!CanSend || Length<=InlineLimit)throw new InvalidOperationException();
        int n=Math.Min(Page,Length-Offset);
        if(!enqueue(wire.Write(Op.StatePage,w=>{
            w.Write(Revision);w.Write(Length);w.Write(Offset);
            w.Write(data.GetBuffer(),Offset,n);
        })))return false;
        Offset+=n;
        return true;
    }
    public bool Confirm(ulong revision,int at){
        if(revision!=Revision || at<=Confirmed)return false;
        // Only intermediate pages use page ACKs. The last page is covered
        // by StateAck after validation and application, just like inline State.
        if(at>Offset || at>=Length || at%Page!=0)throw new InvalidDataException("Invalid state page acknowledgement");
        Confirmed=at;
        return true;
    }
    public void Receive(BinaryReader r){
        ulong revision=r.ReadUInt64();
        int total=r.ReadInt32(),at=r.ReadInt32();
        if(revision!=Revision || total<=InlineLimit || total>Limit || at!=Offset ||
           Complete || (Length!=0 && total!=Length))
            throw new InvalidDataException("Invalid or unordered state page");
        int n=Math.Min(Page,total-at);
        if(n<=0 || r.BaseStream.Length-r.BaseStream.Position!=n)
            throw new InvalidDataException("Incomplete state page");
        // Grow only with received bytes, never from a claimed total.
        Length=total;
        data.SetLength(Offset+n);
        if(r.Read(data.GetBuffer(),Offset,n)!=n)throw new EndOfStreamException();
        Offset+=n;
    }
    public BinaryReader Open(){
        if(!Complete)throw new InvalidOperationException("Incomplete live state");
        return new BinaryReader(new MemoryStream(data.GetBuffer(),0,Length,false));
    }
}
