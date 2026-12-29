using System;
using System.Reflection;

// Use the game's own Steamworks.NET wrapper and callback pump.
internal interface IPeerTransport {
    string Me {get;}
    bool Enqueue(int channel,byte[] payload,bool ordered);
    bool Poll(int channel,out byte[] payload,out uint count);
    void Close(int channel);
}

// All deprecated ISteamNetworking calls for gameplay live in this adapter.
// Poll returns a borrowed buffer valid only until the next poll.
internal sealed class LegacyPeerTransport:IPeerTransport {
    readonly MethodInfo available,read,send,close;
    readonly object peer, reliable, quick;
    // The lobby also uses Steam just for friend validation. Allocate the receive
    // buffer only when a packet arrives. All channel reads run on the main thread.
    byte[] buffer;
    readonly object[] query=new object[2],incoming=new object[5];
    public const int World=43692;
    // Someone else sent a world packet. Its content is dropped unread.
    ulong stranger;
    public ulong TakeStranger(){ulong id=stranger;stranger=0;return id;}
    public string Me {get;private set;}
    public LegacyPeerTransport(ulong partner) {
        Assembly a=Assembly.Load("com.rlabrecque.steamworks.net");
        var network=a.GetType("Steamworks.SteamNetworking",true);
        available=network.GetMethod("IsP2PPacketAvailable");
        read=network.GetMethod("ReadP2PPacket");
        send=network.GetMethod("SendP2PPacket");
        close=network.GetMethod("CloseP2PChannelWithUser");
        var id=a.GetType("Steamworks.CSteamID",true);
        var mode=a.GetType("Steamworks.EP2PSend",true);
        peer=Activator.CreateInstance(id,new object[]{partner});
        reliable=Enum.ToObject(mode,2); quick=Enum.ToObject(mode,0);
        Me=a.GetType("Steamworks.SteamUser",true).GetMethod("GetSteamID").Invoke(null,null).ToString();
        if(Me=="0" || Me==partner.ToString()) throw new Exception("Invalid or identical Steam IDs");
        if(partner!=0) {
            var friends=a.GetType("Steamworks.SteamFriends",true);
            if(Convert.ToInt32(friends.GetMethod("GetFriendRelationship").Invoke(null,new[]{peer}))!=3)
                throw new Exception("Partner must be a Steam friend");
        }
    }
    bool Call(MethodInfo method,params object[] args) {
        return (bool)method.Invoke(null,args);
    }
    public bool Poll(int channel,out byte[] payload,out uint count) {
        payload=null;
        count=0;
        query[1]=channel;
        if(!Call(available,query))return false;
        if(buffer==null){
            buffer=new byte[1024*1024];
            incoming[0]=buffer;incoming[1]=(uint)buffer.Length;
        }
        incoming[4]=query[1];
        if(!Call(read,incoming))return false;
        if(peer.Equals(incoming[3]) && (uint)incoming[2]<=buffer.Length){
            payload=buffer;count=(uint)incoming[2];
        }else if(channel==World)ulong.TryParse(incoming[3].ToString(),out stranger);
        return true;
    }
    public bool Enqueue(int channel,byte[] payload,bool ordered){
        return Call(send,peer,payload,(uint)payload.Length,ordered?reliable:quick,channel);
    }
    public void Close(int channel){Call(close,peer,channel);}
}

internal sealed class Steam {
    const int Channel=43691;
    readonly IPeerTransport transport;
    public string Me {get{return transport.Me;}}
    public Steam(ulong partner):this(new LegacyPeerTransport(partner)){}
    internal Steam(IPeerTransport pipe){transport=pipe;}
    internal long worldIn,worldOut;
    internal int peakPacket,refused;
    public bool Send(Packet p) {
        var bytes=p.Encode();
        // Sending to each other implicitly accepts this peer's Steam session.
        return transport.Enqueue(Channel,bytes,p.Hit);
    }
    public void Read(Action<Packet> receive) {
        uint count;byte[] buffer;
        for(int i=0;i<32 && transport.Poll(Channel,out buffer,out count);i++) {
            if(count!=52)continue;
            var p=Packet.Parse(buffer,count);
            if(p!=null)receive(p);
        }
    }
    const int MotionChannel=43694;
    public bool MotionSend(byte[] bytes){
        return transport.Enqueue(MotionChannel,bytes,false);
    }
    public void MotionRead(Action<byte[],uint> receive){
        uint count;byte[] buffer;
        for(int i=0;i<16 && transport.Poll(MotionChannel,out buffer,out count);i++)
            if(count>0)receive(buffer,count);
    }
    const int WorldChannel=LegacyPeerTransport.World;
    public ulong TakeStranger(){
        var legacy=transport as LegacyPeerTransport;
        return legacy==null?0:legacy.TakeStranger();
    }
    public bool TryWorldSend(byte[] bytes){
        if(!transport.Enqueue(WorldChannel,bytes,true)){refused++;return false;}
        peakPacket=Math.Max(peakPacket,bytes.Length);worldOut+=bytes.Length;
        return true;
    }
    public void WorldSend(byte[] bytes){
        if(!TryWorldSend(bytes))throw new Exception("Steam world channel send failed");
    }
    public void WorldRead(Wire wire,Action<Op,System.IO.BinaryReader> receive){
        uint count;byte[] buffer;
        int remainingChanges=192;
        for(int i=0;i<24 && transport.Poll(WorldChannel,out buffer,out count);i++)
            if(count>0){
                worldIn+=count;peakPacket=Math.Max(peakPacket,(int)count);
                wire.Read(buffer,(int)count,receive);
                // Bound actual scene work, not packets. A low-FPS guest can
                // drain many small updates and still reach the ordered state barrier.
                if(!wire.Host && count>=30){
                    int at=buffer[25]==(byte)Op.Scene?26:
                        count>=39 && buffer[25]==(byte)Op.BuildFrame && buffer[34]==(byte)Op.Scene?35:0;
                    if(at!=0){
                        remainingChanges-=Math.Max(1,BitConverter.ToInt32(buffer,at));
                        if(remainingChanges<=0)break;
                    }
                }
            }
    }
    // Keep the old transport exclusively owned by the disconnect handshake.
    // No world callbacks or gameplay sends are allowed after local teardown.
    Wire closing;
    float deadline,retry,linger;
    bool requested,answered;
    public bool ConfirmedClose {get;private set;}
    public void BeginClose(Wire session,float now){
        closing=session;
        requested=!session.PeerEnded;
        deadline=now+3f;
        retry=now;
        SendClose(now);
    }
    void SendClose(float now){
        if(closing.PeerEnded && !answered){
            answered=TryWorldSend(closing.Write(Op.ByeAck));
            if(answered)linger=now+.75f;
        }
        if(requested && !ConfirmedClose && now>=retry){
            TryWorldSend(closing.Write(Op.Bye));
            retry=now+.4f;
        }
    }
    void ClosingMessage(Op op,System.IO.BinaryReader unused){
        if(op==Op.ByeAck && requested)ConfirmedClose=true;
        if(op==Op.Bye)answered=false;
    }
    public bool CloseReady(float now){
        WorldRead(closing,ClosingMessage);
        SendClose(now);
        if(!requested)ConfirmedClose=answered;
        return now>=deadline || (ConfirmedClose && (!closing.PeerEnded || (answered && now>=linger)));
    }
    public void Close(){
        try{ transport.Close(WorldChannel); }
        finally{
            try{ transport.Close(Channel); }
            finally{ transport.Close(MotionChannel); }
        }
    }
}
