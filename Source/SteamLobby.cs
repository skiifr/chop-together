using System;
using System.Reflection;
using System.Collections.Generic;

// The Steam lobby provides discovery and invites. Only the one friend this
// session was opened for is ever used for the world and gameplay channels.
internal sealed partial class Invites {
    const string Protocol="choptogether-world-5";
    Type matchmaking;
    IDisposable lobbySubscription,dataSubscription,launchSubscription;
    LobbyCall creating,joining;
    readonly List<LobbyCall> retired=new List<LobbyCall>();
    bool verifying;
    float metadataDeadline,nextMetadata;
    object room;
    ulong requested,entering;
    float time,deadline,nextCheck,nextCreate,nextPresence,joinTimeout,createTimeout;
    bool hosting,waiting,sendInvite,owner,advertised;
    static bool launchChecked;
    // Outlives one session and one chosen friend.
    static float rest;
    public bool CanJoin=true;
    public string Info {get;private set;}
    public string Error {get;private set;}
    public bool Ready {get{return room!=null && owner && advertised;}}
    public bool Joining {get{return requested!=0 || joining!=null || verifying;}}
    public string TakeError(){string e=Error;Error=null;return e;}
    object SteamID(ulong id){return Activator.CreateInstance(partner.GetType(),new object[]{id});}
    object Match(string method,params object[] args){return matchmaking.GetMethod(method).Invoke(null,args);}
    static object FieldOf(object value,string field){return value.GetType().GetField(field).GetValue(value);}
    // Bind each call to its own receiver. Abandoned Steam operations can
    // complete after a retry, even for the same lobby. A late completion
    // must never consume or dispose a newer call result.
    sealed class LobbyCall {
        internal Invites session;
        internal bool host;
        internal IDisposable result;
        internal float expires;
        internal void Dispatch<T>(T data,bool failed){session.Complete(this,data,failed);}
    }
    LobbyCall NewCall(bool host){
        var call=new LobbyCall{host=host,session=this};
        call.result=Bind(host?"LobbyCreated_t":"LobbyEnter_t","Dispatch",call);
        return call;
    }
    void Retire(ref LobbyCall call){
        if(call==null)return;
        call.expires=time+60;
        retired.Add(call);
        call=null;
    }
    void ClearRetired(bool all){
        for(int i=retired.Count-1;i>=0;i--){
            if(!all && time<retired[i].expires)continue;
            retired[i].result.Dispose();retired.RemoveAt(i);
        }
    }
    void Complete(LobbyCall call,object data,bool failed){
        call.result.Dispose();
        if(call==creating){creating=null;OnCreated(data,failed);return;}
        if(call==joining){joining=null;OnEntered(data,failed);return;}
        retired.Remove(call);
        if(failed)return;
        try{
            ulong id=(ulong)FieldOf(data,"m_ulSteamIDLobby");
            int code=Convert.ToInt32(FieldOf(data,call.host?"m_eResult":"m_EChatRoomEnterResponse"));
            if(code!=1 || id==0 || (room!=null && room.ToString()==id.ToString()))return;
            if(joining!=null && entering==id)return;
            Leave(SteamID(id));
        }catch(Exception ex){Error=ex.GetBaseException().Message;}
    }
    IDisposable Bind(string type,string method,LobbyCall call=null){
        return Attach(api,call==null?(object)this:call,type,method,call!=null);
    }
    internal static IDisposable Attach(Assembly api,object receiver,string type,string method,bool result){
        var param=api.GetType("Steamworks."+type,true);
        var wrapper=api.GetType(result?"Steamworks.CallResult`1":"Steamworks.Callback`1",true).MakeGenericType(param);
        var factory=wrapper.GetMethod("Create");
        var handler=receiver.GetType().GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance).MakeGenericMethod(param);
        var fn=Delegate.CreateDelegate(factory.GetParameters()[0].ParameterType,receiver,handler);
        return (IDisposable)factory.Invoke(null,new object[]{fn});
    }
    static void Watch(IDisposable result,object call){
        var t=result.GetType();
        var set=t.GetMethod("Set");
        set.Invoke(result,set.GetParameters().Length==1?new[]{call}:new object[]{call,null});
        var active=t.GetMethod("IsActive");
        if(active!=null && !(bool)active.Invoke(result,null))throw new InvalidOperationException("Inactive Steam call");
    }
    void ListenLobby(){
        try{
            matchmaking=api.GetType("Steamworks.SteamMatchmaking",true);
            lobbySubscription=Bind("GameLobbyJoinRequested_t","OnInvitation");
        }catch(Exception ex){matchmaking=null;Problem(ex);}
        // Older bindings may lack the optional launch callback. A bounded
        // metadata poll also covers a missed LobbyDataUpdate notification.
        try{dataSubscription=Bind("LobbyDataUpdate_t","OnMetadata");}catch(Exception){}
        try{launchSubscription=Bind("NewUrlLaunchParameters_t","OnRelaunch");}catch(Exception){}
    }
    void Problem(Exception e){Error=e.GetBaseException().Message;Info="Steam lobby unavailable · use Join";}
    static ulong LaunchRoom(string line){
        if(string.IsNullOrEmpty(line))return 0;
        var parts=line.Replace('"',' ').Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
        ulong id;
        for(int i=0;i+1<parts.Length;i++)
            if(parts[i]=="+connect_lobby" && ulong.TryParse(parts[i+1],out id) && id!=0)return id;
        return 0;
    }
    void ReadLaunch(string line){
        ulong id=LaunchRoom(line);
        if(id!=0){requested=id;Accepted=false;deadline=nextCheck=0;return;}
        if(requested!=0)return;
        if(Matches(line,Id))Accepted=true;
        else OtherFriend(LaunchFriend(line));
    }
    bool PartnerRoomMatches(ulong wanted){
        if(InRoom(friends,partner,wanted))return true;
        ulong id;
        return ulong.TryParse((string)Friend("GetFriendRichPresence",partner,"ct_lobby"),out id) && id==wanted;
    }
    internal static bool InRoom(Type friends,object friend,ulong wanted){
        object[] args={friend,null};
        var get=friends.GetMethod("GetFriendGamePlayed");
        if(get!=null && (bool)get.Invoke(null,args)){
            ulong n;
            if(ulong.TryParse(FieldOf(args[1],"m_steamIDLobby").ToString(),out n) && n==wanted)return true;
        }
        return false;
    }
    // The player clicked this friend's lobby and the plugin has switched to them.
    // A room remembered for a while can be gone. The friend's world may still
    // be open, and a direct join needs no lobby.
    bool remembered;
    public void JoinRoom(ulong id,float now,bool old=false){
        remembered=old;time=now;requested=id;Accepted=false;deadline=nextCheck=0;
        if(matchmaking!=null)Enter();
    }
    // The caller has checked both the Steam sender and the exact connect
    // string. A direct invite must still work when the lobby has failed.
    void DirectJoin(){
        if(!CanJoin || hosting || (room!=null && !verifying))return;
        if(verifying)Drop();
        requested=0;Retire(ref joining);deadline=0;
        Accepted=true;Info="Direct Steam invite accepted";
    }
    void OnInvitation<T>(T data){
        if(CanJoin && (hosting || Accepted || room!=null || joining!=null))return;
        try{
            var sender=FieldOf(data,"m_steamIDFriend");
            ulong id,from;
            if(!ulong.TryParse(FieldOf(data,"m_steamIDLobby").ToString(),out id) || id==0 ||
               !ulong.TryParse(sender.ToString(),out from))return;
            bool chosen=Id!=0 && from==Id;
            if(!chosen && from!=0){OtherFriend(from,id);return;}
            // Being in a room is not owning it, so look for its owner first.
            if(!chosen && OtherRoom(id))return;
            if(!CanJoin){
                if(chosen || PartnerRoomMatches(id)){Missed=true;MissedRoom=id;}
                return;
            }
            requested=id;remembered=false;deadline=nextCheck=0;
            // Steam reports the inviter on a direct invitation. Anonymous clicks
            // and cold launches must match the partner's advertised room first.
            if(chosen && matchmaking!=null)Enter();
        }catch(Exception e){requested=0;Problem(e);}
    }
    void Create(){
        nextCreate=time+30;createTimeout=time+15;
        Info="Opening Steam lobby";
        try{
            creating=NewCall(true);
            var kind=Enum.Parse(api.GetType("Steamworks.ELobbyType",true),"k_ELobbyTypeFriendsOnly");
            Watch(creating.result,Match("CreateLobby",kind,2));
        }catch(Exception e){
            if(creating!=null)creating.result.Dispose();
            creating=null;Problem(e);Fallback();
        }
    }
    void Enter(){
        joinTimeout=time+15;entering=requested;requested=0;deadline=0;
        Info="Joining Steam lobby";
        try{
            joining=NewCall(false);
            Watch(joining.result,Match("JoinLobby",SteamID(entering)));
        }catch(Exception e){
            if(joining!=null)joining.result.Dispose();
            joining=null;RoomGone(e);
        }
    }
    void RoomGone(Exception e){
        Problem(e);
        if(!remembered)return;
        remembered=false;
        if(CanJoin && !hosting){Accepted=true;Info="Lobby closed · joining directly";}
    }
    void Leave(object id){try{Match("LeaveLobby",id);}catch(Exception e){Problem(e);}}
    void Drop(){
        if(room!=null)Leave(room);
        if(owner)try{Friend("SetRichPresence","ct_lobby","");}catch(Exception e){Problem(e);}
        room=null;owner=advertised=verifying=false;
    }
    void OnCreated(object data,bool failed){
        try{
            int result=Convert.ToInt32(FieldOf(data,"m_eResult"));
            ulong id=(ulong)FieldOf(data,"m_ulSteamIDLobby");
            if(failed || result!=1 || id==0){
                throw new InvalidOperationException("CreateLobby result "+result+", IO failure "+failed);
            }
            var created=SteamID(id);
            if(!waiting){Leave(created);return;}
            room=created;owner=true;
            if(!(bool)Match("SetLobbyData",room,"ct_protocol",Protocol) ||
               !(bool)Match("SetLobbyJoinable",room,true))throw new InvalidOperationException("Cannot publish Steam lobby");
            advertised=true;
            try{
                Friend("SetRichPresence","ct_lobby",room.ToString());
                Publish(true);
            }catch(Exception e){Error="Lobby open, presence unavailable · "+e.GetBaseException().Message;}
            Info="Steam lobby open";
            if(sendInvite)Invite();
        }catch(Exception e){Drop();Problem(e);Fallback();}
    }
    void OnEntered(object data,bool failed){
        try{
            uint result=Convert.ToUInt32(FieldOf(data,"m_EChatRoomEnterResponse"));
            ulong id=(ulong)FieldOf(data,"m_ulSteamIDLobby");
            if(failed || result!=1 || id==0){
                Drop();RoomGone(new InvalidOperationException("JoinLobby result "+result+", IO failure "+failed));return;
            }
            var entered=SteamID(id);
            if(!CanJoin || hosting || id!=entering){Leave(entered);return;}
            room=entered;owner=false;verifying=true;metadataDeadline=time+6;
            VerifyRoom();
            if(verifying){
                Info="Checking Steam lobby";
                var request=matchmaking.GetMethod("RequestLobbyData");
                if(request!=null)request.Invoke(null,new[]{room});
            }
        }catch(Exception e){Drop();Problem(e);}
    }
    void OnMetadata<T>(T data){
        if(!verifying)return;
        try{
            ulong id=(ulong)FieldOf(data,"m_ulSteamIDLobby");
            if(id!=entering || (ulong)FieldOf(data,"m_ulSteamIDMember")!=id)return;
            if(!Convert.ToBoolean(FieldOf(data,"m_bSuccess"))){
                Drop();Problem(new InvalidOperationException("Lobby no longer available"));
            }else nextMetadata=0;
        }catch(Exception e){Error=e.GetBaseException().Message;}
    }
    void VerifyRoom(){
        // Steam batches lobby data writes. A guest can enter before the
        // marker arrives. Only an absent marker can retry. Wrong owners
        // and incompatible protocols are rejected immediately.
        if(!partner.Equals(Match("GetLobbyOwner",room)))
            throw new InvalidOperationException("Steam lobby owner mismatch");
        var protocol=(string)Match("GetLobbyData",room,"ct_protocol");
        if(string.IsNullOrEmpty(protocol) && time<metadataDeadline){
            nextMetadata=time+.5f;
            return;
        }
        if(protocol!=Protocol)throw new InvalidOperationException("Steam lobby protocol mismatch");
        verifying=false;Accepted=true;Info="Steam lobby joined";
    }
    void Fallback(){if(sendInvite && waiting)SendDirect();}
    public bool Invite(){
        if(!waiting || Id==0)return false;
        if(Ready){
            sendInvite=false;
            try{
                if((bool)Match("InviteUserToLobby",room,partner)){
                    Info="Lobby invite requested · "+Name;return true;
                }
                Error="InviteUserToLobby declined · trying direct";
            }catch(Exception e){Problem(e);}
        }
        if(creating!=null){sendInvite=true;Info="Steam invite queued";return true;}
        return SendDirect();
    }
    bool ValidRoom(){
        var current=Match("GetLobbyOwner",room);
        if(!owner)return partner.Equals(current);
        if(connect!="+ct_join "+current.ToString())return false;
        int count=(int)Match("GetNumLobbyMembers",room);
        for(int i=0;i<count;i++){
            var member=Match("GetLobbyMemberByIndex",room,i);
            ulong id;
            if(current.Equals(member))continue;
            if(Welcome==null?!partner.Equals(member):!ulong.TryParse(member.ToString(),out id) || !Welcome(id))return false;
        }
        return count>0 && count<=2;
    }
    public void Tick(float now,bool host,bool open,bool canJoin){
        bool change=waiting!=(host && open);
        time=now;CanJoin=canJoin;hosting=host;waiting=host && open;
        ClearRetired(false);
        // A lost callback cannot strand the menu. Retain the subscription so
        // Steam can still report a late successful join that needs cleanup.
        if(joining!=null && canJoin && now>=joinTimeout){
            Retire(ref joining);RoomGone(new TimeoutException("JoinLobby timed out"));
        }
        if(creating!=null && waiting && now>=createTimeout){
            Retire(ref creating);Problem(new TimeoutException("CreateLobby timed out"));Fallback();
        }
        if(!canJoin){
            if((Accepted || verifying) && room!=null && !owner)Drop();
            requested=0;Retire(ref joining);Accepted=false;
        }
        if(!waiting){Retire(ref creating);sendInvite=false;}
        if(change || now>=nextPresence){
            nextPresence=now+12;
            try{
                Publish(waiting);
                if(Ready && waiting)Friend("SetRichPresence","ct_lobby",room.ToString());
            }catch(Exception e){Problem(e);}
        }
        PickerTick();
        if(matchmaking==null){requested=0;return;}
        try{
            if(verifying){
                if(time>=nextMetadata)VerifyRoom();
                return;
            }
            if(room!=null && owner && advertised!=waiting){
                if(!(bool)Match("SetLobbyJoinable",room,waiting)){Drop();return;}
                advertised=waiting;
                Friend("SetRichPresence","ct_lobby",waiting?room.ToString():"");
                Info=waiting?"Steam lobby open":"Steam lobby full";
            }
            if(room!=null && now>=nextCheck){
                nextCheck=now+2;
                if(!ValidRoom()){
                    // Somebody unwelcome can come back at once. Friends still see
                    // the world and can join without the lobby.
                    if(owner && Welcome!=null)rest=now+60;
                    Drop();Accepted=false;Info="Steam lobby closed";nextCreate=now+2;
                }
            }
            if(waiting && room==null && creating==null && now>=nextCreate && now>=rest)Create();
            if(requested!=0 && canJoin && joining==null && now>=nextCheck){
                nextCheck=now+1;
                if(deadline==0){
                    deadline=now+15;
                    var refresh=friends.GetMethod("RequestFriendRichPresence");
                    if(refresh!=null)refresh.Invoke(null,new[]{partner});
                }
                ulong clicked=requested;
                if(OtherRoom(clicked)){requested=0;deadline=0;}
                else if(PartnerRoomMatches(requested))Enter();
                else if(now>deadline){requested=0;deadline=0;Info="That world was not found · ask your friend to invite you";}
            }
        }catch(Exception e){Drop();requested=0;nextCreate=now+30;Problem(e);}
    }
    public void Stop(){
        hosting=waiting=CanJoin=Accepted=sendInvite=pickerPending=false;
        Retire(ref creating);Retire(ref joining);requested=0;deadline=nextCheck=nextCreate=nextPresence=0;
        Drop();
        try{Publish(false);}catch(Exception e){Problem(e);}
        Info=null;
    }
}
