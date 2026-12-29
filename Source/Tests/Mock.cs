using System;
using System.Collections.Generic;
namespace Steamworks {
public struct CSteamID {
 public ulong id;
 public CSteamID(ulong n){id=n;}
 public override string ToString(){return id.ToString();}
}
public enum EP2PSend { Quick=0,Reliable=2 }
public static class SteamUser {
 public static ulong current;
 public static CSteamID GetSteamID(){return new CSteamID(current);}
}
public enum EFriendFlags { k_EFriendFlagNone=0,k_EFriendFlagImmediate=4 }
public struct P2PSessionRequest_t { public CSteamID m_steamIDRemote; }
public static partial class SteamFriends { public static int GetFriendRelationship(CSteamID id){return ended.Contains(id.id)?0:id.id<4 || id.id==76561197960265729UL || id.id==76561197960265730UL || id.id==76561197960265731UL?3:0;} }
public static class SteamNetworking {
 // NetworkLab supplies a virtual clock. Other fixtures retain immediate delivery.
 // The FIFO head holds later reliable messages during retransmission.
 public static Func<EP2PSend,byte[],int> Schedule;
 public static int Now,Queued,QueuedBytes,Peak,PeakBytes;
 public static void ResetNetwork(){
    packets.Clear();ResetSessions(false);Schedule=null;Now=Queued=QueuedBytes=Peak=PeakBytes=0;
 }
 // Steam's own rule: a packet waits until the receiver has sent to, or
 // accepted, that sender. The receiver only hears that someone asks.
 public static bool Strict;
 static readonly HashSet<string> accepted=new HashSet<string>();
 // The request is not repeated for every packet. Fifteen seconds is a guess,
 // Steam only says that it repeats from time to time.
 public static Func<float> Clock=()=>0;
 static readonly Dictionary<string,float> asked=new Dictionary<string,float>();
 static bool AskAgain(string who){
    float last,now=Clock();
    if(asked.TryGetValue(who,out last) && now<last+15)return false;
    asked[who]=now;return true;
 }
 public static void ResetSessions(bool strict){Strict=strict;accepted.Clear();asked.Clear();}
 public static bool Accepted(ulong by,ulong peer){return accepted.Contains(by+">"+peer);}
 public static void Accept(ulong by,ulong peer){accepted.Add(by+">"+peer);}
 class Message { public byte[] data;public CSteamID from;public int due; }
 static Dictionary<string,Queue<Message>> packets=new Dictionary<string,Queue<Message>>();
 static Queue<Message> Box(ulong id,int channel){
    string key=id+"/"+channel;
    if(!packets.ContainsKey(key))packets[key]=new Queue<Message>();
    return packets[key];
 }
 public static bool SendP2PPacket(CSteamID dest,byte[] data,uint len,EP2PSend mode,int channel){
 if(channel==43694){if(mode!=EP2PSend.Quick || len!=22)throw new Exception();}else
 if(channel==43692 || channel==43693){if(mode!=EP2PSend.Reliable)throw new Exception();}
 else if(channel!=43691 || len!=52 || ((BitConverter.ToInt32(data,28)>0)!=(mode==EP2PSend.Reliable)))throw new Exception();
 if(Strict){
    ulong me=SteamUser.current;
    accepted.Add(me+">"+dest.id);
    if(!accepted.Contains(dest.id+">"+me)){
        Box(dest.id,channel).Enqueue(new Message{data=data,from=new CSteamID(me)});
        if(!AskAgain(me+">"+dest.id))return true;
        SteamUser.current=dest.id;
        try{Callback<P2PSessionRequest_t>.Notify(dest.id,new P2PSessionRequest_t{m_steamIDRemote=new CSteamID(me)});}
        finally{SteamUser.current=me;}
        return true;
    }
 }
 int due=Schedule==null?0:Schedule(mode,data);
 if(due<0)return true; // lost after local enqueue
 Box(dest.id,channel).Enqueue(new Message{data=data,from=SteamUser.GetSteamID(),due=due});
 if(Schedule!=null){
    Peak=Math.Max(Peak,++Queued);
    QueuedBytes+=data.Length;PeakBytes=Math.Max(PeakBytes,QueuedBytes);
 }
 return true;
 }
 public static bool IsP2PPacketAvailable(out uint size,int channel){
 var box=Box(SteamUser.current,channel);
 if(Strict){
    // Steam keeps a separate queue per session, so one friend who is still
    // waiting for an answer never holds back another.
    var waiting=new List<Message>(box);
    int next=waiting.FindIndex(m=>Accepted(SteamUser.current,m.from.id));
    if(next<0){size=0;return false;}
    if(next>0){
        var first=waiting[next];waiting.RemoveAt(next);
        box.Clear();box.Enqueue(first);
        foreach(var m in waiting)box.Enqueue(m);
    }
 }
 size=box.Count==0 || box.Peek().due>Now?0u:(uint)box.Peek().data.Length;return size>0;
 }
 public static bool ReadP2PPacket(byte[] data,uint len,out uint size,out CSteamID sender,int channel){
 var m=Box(SteamUser.current,channel).Dequeue();
 if(Schedule!=null){Queued--;QueuedBytes-=m.data.Length;}
 size=(uint)m.data.Length;sender=m.from;m.data.CopyTo(data,0);return true;
 }
 public static bool CloseP2PChannelWithUser(CSteamID id,int channel){
    if(Strict && channel==43694){
        accepted.Remove(SteamUser.current+">"+id.id);
        asked.Remove(SteamUser.current+">"+id.id);asked.Remove(id.id+">"+SteamUser.current);
    }
    return true;
 }
}
}
namespace Steamworks {
 public static class SteamUtils {
    public static bool enabled=true;
    public static bool IsOverlayEnabled(){return enabled;}
 }
 public struct AppId_t {public uint m_AppId;}
 public static class SteamApps{
    public static int build=1234;
    public static uint[] dlc=new uint[0],installed=new uint[0];
    public static int GetAppBuildId(){return build;}
    public static int GetDLCCount(){return dlc.Length;}
    public static bool BIsDlcInstalled(AppId_t id){return Array.IndexOf(installed,id.m_AppId)>=0;}
    public static bool BGetDLCDataByIndex(int index,out AppId_t app,out bool available,out string name,int size){
        app=new AppId_t{m_AppId=dlc[index]};available=true;name="Fixture";return true;
    }
    public static string launch=""; public static int GetLaunchCommandLine(out string s,int len){s=launch;return s.Length;}
 }
 public struct GameRichPresenceJoinRequested_t{
    public CSteamID m_steamIDFriend;
    public string m_rgchConnect {get;set;}
 }
 public class Callback<T>:System.IDisposable{
    public delegate void DispatchDelegate(T arg);
    public static DispatchDelegate handler;
    static readonly List<Callback<T>> all=new List<Callback<T>>();
    DispatchDelegate mine;ulong user;
    public static Callback<T> Create(DispatchDelegate d){
        handler=d;var made=new Callback<T>{mine=d,user=SteamUser.current};all.Add(made);return made;
    }
    // Only the instances that registered on that player's PC.
    public static void Notify(ulong user,T data){foreach(var c in all.ToArray())if(c.user==user)c.mine(data);}
    public void Dispose(){handler=null;all.Remove(this);}
 }
 public static partial class SteamFriends {
    public static string connect="",invite="",dialogConnect="";
    public static ulong dialogRoom,invitee;
    public static bool permitDirect=true;
    public static void ActivateGameOverlayInviteDialog(CSteamID room){dialogRoom=room.id;}
    public static void ActivateGameOverlayInviteDialogConnectString(string line){dialogConnect=line;}
    public static readonly HashSet<ulong> ended=new HashSet<ulong>(); // no longer friends
    public static readonly Dictionary<ulong,string> names=new Dictionary<ulong,string>();
    public static string GetFriendPersonaName(CSteamID id){string name;return names.TryGetValue(id.id,out name)?name:"Partner";}
    public static ulong[] list=new ulong[0];
    public static int GetFriendCount(EFriendFlags kind){return kind==EFriendFlags.k_EFriendFlagImmediate?list.Length:0;}
    public static CSteamID GetFriendByIndex(int i,EFriendFlags kind){return new CSteamID(list[i]);}
    // One shared set of values serves two players. Personal keeps them apart.
    public static bool personal;
    public static string version="";
    public static readonly Dictionary<string,string> values=new Dictionary<string,string>();
    public static bool SetRichPresence(string k,string value){
        values[SteamUser.current+"/"+k]=value;
        if(k=="connect")connect=value;else if(k=="ct_version")version=value;else room=value;
        return true;
    }
    public static string GetFriendRichPresence(CSteamID id,string k){
        string value;
        if(personal)return values.TryGetValue(id.id+"/"+k,out value)?value:"";
        return k=="connect"?connect:k=="ct_version"?version:room;
    }
    public static bool InviteUserToGame(CSteamID id,string value){invitee=id.id;invite=value;return permitDirect;}
 }
}
namespace Steamworks {
 public struct NewUrlLaunchParameters_t {}
 public struct LobbyDataUpdate_t {public ulong m_ulSteamIDLobby,m_ulSteamIDMember;public byte m_bSuccess;}
 public struct GameLobbyJoinRequested_t { public CSteamID m_steamIDFriend,m_steamIDLobby; }
 public struct LobbyCreated_t { public ulong m_ulSteamIDLobby;public int m_eResult; }
 public struct LobbyEnter_t { public ulong m_ulSteamIDLobby;public uint m_EChatRoomEnterResponse; }
 public enum ELobbyType { k_ELobbyTypePrivate,k_ELobbyTypeFriendsOnly }
 public struct SteamAPICall_t {public int id;}
 public sealed class CallResult<T>:IDisposable {
    public delegate void APIDispatchDelegate(T data,bool failed);
    public static APIDispatchDelegate handler;
    APIDispatchDelegate action;
    public static CallResult<T> Create(APIDispatchDelegate d=null){return new CallResult<T>{action=d};}
    public void Set(SteamAPICall_t id,APIDispatchDelegate d=null){handler=id.id!=0?action:null;}
    public bool IsActive(){return handler==action;}
    public void Dispose(){if(handler==action)handler=null;}
 }
 public struct FriendGameInfo_t {public CSteamID m_steamIDLobby;}
 public static partial class SteamFriends {
    public static string room="";
    public static ulong gameLobby;
    public static bool GetFriendGamePlayed(CSteamID friend,out FriendGameInfo_t info){
        info=new FriendGameInfo_t{m_steamIDLobby=new CSteamID(gameLobby)};return gameLobby!=0;
    }
 }
 public static class SteamMatchmaking {
    public static bool joinable,permitLobby=true;
    public static ulong owner=1,other,invited,joining,left;
    public static int capacity;
    public static string protocol;
    public static ulong metadataRequest;
    public static bool RequestLobbyData(CSteamID room){metadataRequest=room.id;return true;}
    public static SteamAPICall_t CreateLobby(ELobbyType kind,int max){
        if(kind!=ELobbyType.k_ELobbyTypeFriendsOnly)throw new Exception();
        capacity=max;return new SteamAPICall_t{id=1};
    }
    public static SteamAPICall_t JoinLobby(CSteamID id){joining=id.id;return new SteamAPICall_t{id=2};}
    public static void LeaveLobby(CSteamID id){left=id.id;}
    public static bool InviteUserToLobby(CSteamID room,CSteamID peer){invited=peer.id;return permitLobby;}
    public static bool SetLobbyJoinable(CSteamID room,bool open){joinable=open;return true;}
    public static bool SetLobbyData(CSteamID room,string key,string value){protocol=value;return key=="ct_protocol";}
    public static string GetLobbyData(CSteamID room,string key){return protocol;}
    public static CSteamID GetLobbyOwner(CSteamID room){return new CSteamID(owner);}
    public static int GetNumLobbyMembers(CSteamID room){return other==0?1:2;}
    public static CSteamID GetLobbyMemberByIndex(CSteamID room,int index){return new CSteamID(index==0?owner:other);}
 }
}
