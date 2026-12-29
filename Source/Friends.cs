using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;

// The host's own answers to "Let them join?". Stored on this PC only and
// changed only by the player, never by a message from Steam or a friend.
internal sealed class FriendBook {
    readonly string path;
    readonly ulong me;
    SortedDictionary<ulong,bool> known=new SortedDictionary<ulong,bool>();
    // Answers of other Steam accounts on this PC. Kept, never used for this one.
    readonly List<string> others=new List<string>();
    readonly SortedSet<ulong> seen=new SortedSet<ulong>();
    public FriendBook(string file,ulong account){
        path=file;me=account;
        if(!File.Exists(file))return;
        foreach(string line in File.ReadAllLines(file)){
            var parts=line.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
            ulong id,by=0;
            if(parts.Length==2 && parts[0]=="past" && ulong.TryParse(parts[1],out id)){if(id!=0)seen.Add(id);continue;}
            if(parts.Length<2 || parts.Length>3 || !ulong.TryParse(parts[1],out id) || id==0 ||
               (parts.Length==3 && (!ulong.TryParse(parts[2],out by) || by==0)))continue;
            bool block=parts[0]=="block";
            if(!block && parts[0]!="allow")continue;
            seen.Add(id);
            // Early test versions did not note who answered. Their blocks
            // still count, but the host is asked again before anyone enters.
            if(by!=me && !(block && by==0)){others.Add(line);continue;}
            // A damaged or edited file can name somebody twice. Block wins.
            if(block)known[id]=false;
            else if(!known.ContainsKey(id))known[id]=true;
        }
    }
    // The answer counts only once it is stored.
    void Save(SortedDictionary<ulong,bool> next){
        var lines=new List<string>{"# Chop Together · friends who may join your world, and friends you blocked"};
        foreach(var row in next)lines.Add((row.Value?"allow ":"block ")+row.Key+" "+me);
        lines.AddRange(others);
        foreach(ulong id in seen)if(!next.ContainsKey(id))lines.Add("past "+id);
        SafeFile.Write(path,lines);
        known=next;
    }
    public bool Allowed(ulong id){bool yes;return known.TryGetValue(id,out yes) && yes;}
    public bool Blocked(ulong id){bool yes;return known.TryGetValue(id,out yes) && !yes;}
    public void Set(ulong id,bool allow){
        var next=new SortedDictionary<ulong,bool>(known);next[id]=allow;
        Save(next);seen.Add(id);
    }
    public void Forget(ulong id){
        var next=new SortedDictionary<ulong,bool>(known);
        if(next.Remove(id))Save(next);
    }
    // Somebody who may have a bag here. This permits nothing.
    public void Saw(ulong id){if(id!=0 && seen.Add(id))Save(known);}
    // Everyone ever answered or chosen on this PC.
    public IEnumerable<ulong> Seen {get{return seen;}}
    public List<ulong> All(){return new List<ulong>(known.Keys);}
}

internal sealed class OpenWorld {
    public ulong Id;
    public string Name,Version;
}

// Finds friends who are in a world, and hears a friend who wants to enter this
// one. Hearing a knock accepts nothing. Steam opens a session only when the mod
// sends to that friend, and that needs the host's approval first.
internal sealed class SteamDoor:IDisposable {
    readonly Assembly api;
    readonly Type friends,account;
    readonly object immediate;
    readonly Dictionary<ulong,float> knocks=new Dictionary<ulong,float>();
    // Set by the plugin every frame. Steam reports a request between frames.
    public float Now;
    IDisposable requests;
    LegacyPeerTransport ear;
    public SteamDoor(){
        api=Assembly.Load("com.rlabrecque.steamworks.net");
        friends=api.GetType("Steamworks.SteamFriends",true);
        account=api.GetType("Steamworks.CSteamID",true);
        immediate=Enum.Parse(api.GetType("Steamworks.EFriendFlags",true),"k_EFriendFlagImmediate");
        requests=Invites.Attach(api,this,"P2PSessionRequest_t","OnRequest",false);
    }
    object Friend(string method,params object[] args){return friends.GetMethod(method).Invoke(null,args);}
    object Account(ulong id){return Activator.CreateInstance(account,new object[]{id});}
    void OnRequest<T>(T data){
        ulong id;
        if(ulong.TryParse(typeof(T).GetField("m_steamIDRemote").GetValue(data).ToString(),out id))Knock(id);
    }
    // Anyone on Steam can cause this, so the number of waiting IDs is limited
    // and nothing is trusted before IsFriend.
    public void Knock(ulong id){if(id!=0 && (knocks.Count<64 || knocks.ContainsKey(id)))knocks[id]=Now;}
    public void Clear(){knocks.Clear();}
    // A friend who played earlier can still have an open Steam session. Steam
    // then delivers their greeting without asking again.
    public void Listen(){
        if(ear==null)ear=new LegacyPeerTransport(0);
        byte[] unused;uint count;
        for(int i=0;i<24 && ear.Poll(LegacyPeerTransport.World,out unused,out count);i++)Knock(ear.TakeStranger());
    }
    // Steam does not repeat a request often, so one that comes at a bad moment
    // is kept, longer than the pause after a failed session.
    public List<ulong> Take(){
        var all=new List<ulong>();
        foreach(var row in knocks)if(Now-row.Value<60)all.Add(row.Key);
        knocks.Clear();
        return all;
    }
    public bool IsFriend(ulong id){
        return id!=0 && Convert.ToInt32(Friend("GetFriendRelationship",Account(id)))==3;
    }
    public string Name(ulong id){return Invites.Clean((string)Friend("GetFriendPersonaName",Account(id)),"Friend");}
    string Presence(ulong id,string key){return (string)Friend("GetFriendRichPresence",Account(id),key);}
    // Null unless that friend's world is open right now.
    public OpenWorld World(ulong id){
        if(id==0 || Presence(id,"connect")!="+ct_join "+id)return null;
        return new OpenWorld{Id=id,Name=Name(id),Version=Presence(id,"ct_version")??""};
    }
    IEnumerable<ulong> Everyone(){
        int count=(int)Friend("GetFriendCount",immediate);
        for(int i=0;i<count;i++){
            ulong id;
            if(ulong.TryParse(Friend("GetFriendByIndex",i,immediate).ToString(),out id) && id!=0)yield return id;
        }
    }
    public List<OpenWorld> Worlds(){
        var open=new List<OpenWorld>();
        foreach(ulong id in Everyone()){
            var world=World(id);
            if(world!=null)open.Add(world);
        }
        open.Sort((a,b)=>{
            int order=string.Compare(a.Name,b.Name,StringComparison.OrdinalIgnoreCase);
            return order!=0?order:a.Id.CompareTo(b.Id);
        });
        return open;
    }
    // Steam does not always say whose lobby was clicked. Only its owner
    // publishes the room, so prefer that over a friend who is just in it. When
    // two friends claim the same room, guess neither.
    public ulong Owner(ulong room){
        ulong owner=0,member=0;
        foreach(ulong id in Everyone()){
            if(Presence(id,"ct_lobby")==room.ToString()){
                if(owner!=0)return 0;
                owner=id;
            }else if(member==0 && Invites.InRoom(friends,Account(id),room))member=id;
        }
        return owner!=0?owner:member;
    }
    public void Dispose(){
        if(requests!=null)requests.Dispose();
        requests=null;knocks.Clear();
    }
}
