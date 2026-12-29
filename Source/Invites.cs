using System;
using System.Reflection;

// Steam owns the callback pump. Each instance serves one chosen friend and never
// uses a network-provided path or endpoint. A Steam join of another friend is
// handed to the plugin, which checks the friendship and switches first. The
// gameplay handshake checks the peer again.
internal sealed partial class Invites:IDisposable {
    readonly Assembly api;
    readonly Type friends;
    readonly object partner;
    readonly string connect,expected;
    IDisposable subscription;
    bool publishing;
    public readonly ulong Id;
    public string Name {get;private set;}
    public bool Accepted;
    // The paired friend's world was picked in Steam while CanJoin was off.
    public bool Missed;
    // Another Steam friend's world was picked in Steam, with its lobby or zero.
    public Action<ulong,ulong> Other;
    // The friend who owns a lobby, or zero. Steam can leave the sender out.
    public Func<ulong,ulong> Owner;
    // Whether someone other than the chosen friend may wait in this lobby.
    public Func<ulong,bool> Welcome;
    // The lobby of an invitation that came while a world was open.
    public ulong MissedRoom;
    public string Version;
    public Invites(ulong id,string me){
        Id=id;
        api=Assembly.Load("com.rlabrecque.steamworks.net");
        friends=api.GetType("Steamworks.SteamFriends",true);
        partner=Activator.CreateInstance(api.GetType("Steamworks.CSteamID",true),new object[]{id});
        connect="+ct_join "+me;
        expected="+ct_join "+id;
        Name=id==0?"a friend":Clean((string)Friend("GetFriendPersonaName",partner),"Friend");
    }
    internal static string Clean(string name,string missing){
        if(string.IsNullOrEmpty(name))return missing;
        name=name.Replace("<","").Replace(">","").Replace("\n"," ").Replace("\r"," ");
        return name.Length>22?name.Substring(0,22):name;
    }
    object Friend(string method,params object[] args){return friends.GetMethod(method).Invoke(null,args);}
    public void Listen(){
        if(!launchChecked){
            launchChecked=true;
            ReadLaunch(Environment.CommandLine);
            ReadLaunch(SteamLaunch());
        }
        ListenLobby();
        subscription=Bind("GameRichPresenceJoinRequested_t","OnJoin");
    }
    string SteamLaunch(){
        try{
            object[] args={null,4096};
            api.GetType("Steamworks.SteamApps",true).GetMethod("GetLaunchCommandLine").Invoke(null,args);
            return (string)args[0];
        }catch(Exception){return null; /* Some bindings only pass the process command line. */ }
    }
    void OnRelaunch<T>(T data){
        if(!CanJoin){
            try{
                string line=SteamLaunch();ulong wanted=LaunchRoom(line);
                if(wanted!=0?OtherRoom(wanted):OtherFriend(LaunchFriend(line)))return;
                if(wanted!=0?PartnerRoomMatches(wanted):Matches(line,Id)){Missed=true;MissedRoom=wanted;}
            }catch(Exception e){Error=e.GetBaseException().Message;}
        }else if(!hosting && !Joining && !Accepted && room==null)ReadLaunch(SteamLaunch());
    }
    bool OtherFriend(ulong id,ulong lobby=0){
        if(id==0 || id==Id || Other==null)return false;
        Other(id,lobby);
        return true;
    }
    bool OtherRoom(ulong lobby){return Owner!=null && OtherFriend(Owner(lobby),lobby);}
    static ulong LaunchFriend(string args){
        if(string.IsNullOrEmpty(args))return 0;
        var parts=args.Replace('"',' ').Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
        ulong id;
        for(int i=0;i+1<parts.Length;i++)
            if(parts[i]=="+ct_join" && ulong.TryParse(parts[i+1],out id))return id;
        return 0;
    }
    public static bool Matches(string args,ulong id){
        if(string.IsNullOrEmpty(args) || id==0)return false;
        var parts=args.Replace('"',' ').Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
        for(int i=0;i+1<parts.Length;i++)
            if(parts[i]=="+ct_join" && parts[i+1]==id.ToString())return true;
        return false;
    }
    void OnJoin<T>(T data){
        try{
            var t=typeof(T);
            object sender=t.GetField("m_steamIDFriend").GetValue(data);
            var prop=t.GetProperty("m_rgchConnect");
            var line=(string)(prop!=null?prop.GetValue(data,null):t.GetField("m_rgchConnect").GetValue(data));
            ulong from,host=LaunchFriend(line);
            // The friend must be inviting to their own world.
            if(ulong.TryParse(sender.ToString(),out from) && (from==0 || from==host) &&
               line=="+ct_join "+host && OtherFriend(host))return;
            if(line!=expected || !(partner.Equals(sender) || (sender.ToString()=="0" && Online())))return;
            if(CanJoin)DirectJoin();else{Missed=true;MissedRoom=0;}
        }catch(Exception){ /* Manual Join remains available with older Steamworks bindings. */ }
    }
    public bool Online(){return (string)Friend("GetFriendRichPresence",partner,"connect")==expected;}
    public void Publish(bool host){
        if(!host && !publishing)return;
        // Friends compare versions before they try to join.
        if(Version!=null)Friend("SetRichPresence","ct_version",host?Version:"");
        if((bool)Friend("SetRichPresence","connect",host?connect:""))publishing=host;
        else Error="Steam rejected connect presence";
    }
    bool DirectInvite(){return Id!=0 && (bool)Friend("InviteUserToGame",partner,connect);}
    public void Dispose(){
        Stop();
        if(subscription!=null)subscription.Dispose();
        if(lobbySubscription!=null)lobbySubscription.Dispose();
        subscription=lobbySubscription=null;
        if(dataSubscription!=null)dataSubscription.Dispose();
        if(launchSubscription!=null)launchSubscription.Dispose();
        dataSubscription=launchSubscription=null;
        ClearRetired(true);
    }
}
