using System;
using Steamworks;
using MM=Steamworks.SteamMatchmaking;
class LobbyTests {
 static void Check(bool ok,string test){if(!ok)throw new Exception(test);Console.WriteLine("PASS "+test);}
 static void Invite(ulong from,ulong room){
    Callback<GameLobbyJoinRequested_t>.handler(new GameLobbyJoinRequested_t{m_steamIDFriend=new CSteamID(from),m_steamIDLobby=new CSteamID(room)});
 }
 static void Created(int code){
    CallResult<LobbyCreated_t>.handler(new LobbyCreated_t{m_eResult=code,m_ulSteamIDLobby=88},false);
 }
 static void Joined(ulong id){
    CallResult<LobbyEnter_t>.handler(new LobbyEnter_t{m_EChatRoomEnterResponse=1,m_ulSteamIDLobby=id},false);
 }
 static void VerifyInvites(ulong sender,ulong recipient){
    MM.owner=sender;MM.invited=SteamFriends.dialogRoom=SteamFriends.invitee=0;
    SteamFriends.invite=SteamFriends.dialogConnect="";
    var host=new Invites(recipient,sender.ToString());
    host.Listen();host.Tick(0,false,false,true);
    Check(!host.OpenPicker() && !host.SendDirect(),"solo play never opens the invite window");
    host.Tick(1,true,true,false);host.OpenPicker();
    Check(SteamFriends.dialogRoom==0 && SteamFriends.dialogConnect=="","wait for Steam lobby before showing picker");
    Created(1);host.Tick(2,true,true,false);
    Check(SteamFriends.dialogRoom==88 && MM.invited==0 && SteamFriends.invitee==0,"host "+sender+" opens Steam lobby picker without messaging friends");
    SteamUtils.enabled=false;SteamFriends.dialogRoom=0;
    Check(!host.OpenPicker() && host.Info.Contains("overlay off") && SteamFriends.dialogRoom==0,"overlay disabled yields direct invite guidance");
    Check(host.SendDirect() && SteamFriends.invitee==recipient && SteamFriends.invite=="+ct_join "+sender,"direct Steam invite to paired friend "+recipient);
    SteamUtils.enabled=true;
    MM.permitLobby=false;SteamFriends.invitee=0;
    Check(host.Invite() && SteamFriends.invitee==recipient,"failed lobby delivery falls back to direct request");
    MM.permitLobby=true;
    SteamFriends.permitDirect=false;
    Check(!host.SendDirect() && host.Info.Contains("declined"),"Steam refusal visible");
    SteamFriends.permitDirect=true;
    host.Tick(3,true,false,false);
    Check(!host.OpenPicker() && !host.SendDirect(),"no invitation into an occupied world");
    host.Dispose();
    var guest=new Invites(sender,recipient.ToString());guest.Listen();guest.Tick(4,false,false,true);
    SteamFriends.gameLobby=999;MM.joining=0;
    Callback<GameRichPresenceJoinRequested_t>.handler(new GameRichPresenceJoinRequested_t{
        m_steamIDFriend=new CSteamID(sender),m_rgchConnect=SteamFriends.invite});
    Check(guest.Accepted && !guest.Joining && MM.joining==0,"paired direct join skips stale lobby for guest "+recipient);
    guest.Dispose();
 }
 static void Metadata(ulong lobby,byte success){
    Callback<LobbyDataUpdate_t>.handler(new LobbyDataUpdate_t{m_ulSteamIDLobby=lobby,m_ulSteamIDMember=lobby,m_bSuccess=success});
 }
 static void VerifyLifecycle(){
    MM.owner=1;MM.protocol="";MM.left=MM.metadataRequest=0;
    var guest=new Invites(1,"2");guest.Listen();guest.Tick(1,false,false,true);
    Invite(1,88);Joined(88);
    Check(!guest.Accepted && guest.Joining && MM.metadataRequest==88,"absent protocol waits for Steam metadata");
    Metadata(77,0);MM.protocol="choptogether-world-5";guest.Tick(1.1f,false,false,true);
    Check(!guest.Accepted && guest.Joining,"ignore unrelated lobby data");
    Metadata(88,1);guest.Tick(1.2f,false,false,true);
    Check(guest.Accepted && !guest.Joining,"paired lobby accepted after metadata propagation");
    guest.Stop();guest.Tick(2,false,false,true);
    MM.protocol="";Invite(1,88);Joined(88);MM.left=0;MM.owner=3;MM.protocol="choptogether-world-5";guest.Tick(3,false,false,true);
    Check(!guest.Accepted && !guest.Joining && MM.left==88,"ownership rechecked after metadata delay");
    MM.owner=1;MM.protocol="";MM.left=0;
    Invite(1,88);Joined(88);guest.Tick(10,false,false,true);
    Check(!guest.Accepted && !guest.Joining && MM.left==88,"metadata timeout leaves room without accepting");
    MM.left=0;Invite(1,88);Joined(88);Metadata(88,0);
    Check(!guest.Accepted && !guest.Joining && MM.left==88,"removed lobby fails validation");
    MM.protocol="choptogether-world-5";MM.left=0;
    Invite(1,88);var lateJoin=CallResult<LobbyEnter_t>.handler;
    guest.Tick(26,false,false,true);Invite(1,99);
    lateJoin(new LobbyEnter_t{m_EChatRoomEnterResponse=1,m_ulSteamIDLobby=88},false);
    Check(!guest.Accepted && guest.Joining && MM.joining==99 && MM.left==88,"late result releases old room without consuming new join");
    Joined(99);Check(guest.Accepted,"retry succeeds after a lost JoinLobby result");
    guest.Stop();guest.Tick(27,false,false,true);
    Invite(1,88);lateJoin=CallResult<LobbyEnter_t>.handler;
    guest.Stop();guest.Tick(28,false,false,true);Invite(1,88);Joined(88);
    MM.left=0;lateJoin(new LobbyEnter_t{m_EChatRoomEnterResponse=1,m_ulSteamIDLobby=88},false);
    Check(guest.Accepted && MM.left==0,"same-room retry survives delayed success");
    guest.Stop();guest.Tick(29,false,false,false);
    SteamApps.launch="+connect_lobby 66";SteamFriends.gameLobby=99;SteamFriends.room="66";
    Callback<NewUrlLaunchParameters_t>.handler(new NewUrlLaunchParameters_t());
    Check(!guest.Joining && !guest.Accepted,"launch callback ignored during gameplay");
    guest.Tick(30,false,false,true);Callback<NewUrlLaunchParameters_t>.handler(new NewUrlLaunchParameters_t());
    guest.Tick(31,false,false,true);Joined(66);
    Check(guest.Accepted,"warm Steam launch accepts verified presence despite stale friend game cache");
    guest.Dispose();
    Check(Callback<LobbyDataUpdate_t>.handler==null && Callback<NewUrlLaunchParameters_t>.handler==null,"optional Steam callbacks released");
    SteamApps.launch=SteamFriends.room="";SteamFriends.gameLobby=0;MM.left=0;
    var host=new Invites(2,"1");host.Listen();host.Tick(1,true,true,false);
    var lateCreate=CallResult<LobbyCreated_t>.handler;
    host.Tick(17,true,true,false);host.Tick(32,true,true,false);
    lateCreate(new LobbyCreated_t{m_eResult=1,m_ulSteamIDLobby=77},false);
    Check(MM.left==77 && !host.Ready,"delayed create leaves abandoned room");
    Created(1);Check(host.Ready && SteamFriends.room=="88","host retries after a lost CreateLobby result");
    host.Dispose();
 }
 static void VerifyMissed(){
    SteamApps.launch=SteamFriends.room="";SteamFriends.gameLobby=0;MM.owner=1;SteamFriends.connect="";
    var guest=new Invites(1,"2");guest.Listen();guest.Tick(1,false,false,false);
    Func<bool> missed=()=>{bool value=guest.Missed;guest.Missed=false;return value && !guest.Accepted && !guest.Joining;};
    Action<ulong,string> direct=(from,line)=>Callback<GameRichPresenceJoinRequested_t>.handler(
        new GameRichPresenceJoinRequested_t{m_steamIDFriend=new CSteamID(from),m_rgchConnect=line});
    Action launch=()=>Callback<NewUrlLaunchParameters_t>.handler(new NewUrlLaunchParameters_t());
    MM.joining=0;
    Invite(1,88);Check(missed() && MM.joining==0,"lobby join inside a world is reported, never entered");
    direct(1,"+ct_join 1");Check(missed(),"direct join inside a world is reported");
    Invite(3,88);direct(3,"+ct_join 1");direct(1,"+ct_join 3");Invite(0,88);direct(0,"+ct_join 1");launch();
    Check(!guest.Missed,"unpaired or unverified joins inside a world stay silent");
    SteamFriends.room="88";SteamFriends.connect="+ct_join 1";
    Invite(0,88);Check(missed(),"friends list join without a sender is reported for the verified friend room");
    SteamApps.launch="+connect_lobby 88";launch();Check(missed(),"launch request for the friend room is reported");
    SteamApps.launch="+connect_lobby 77";launch();Check(!guest.Missed,"launch request for another room stays silent");
    SteamApps.launch="+ct_join 1";launch();Check(missed(),"direct launch request is reported");
    SteamApps.launch="";guest.Tick(2,false,false,true);
    direct(1,"+ct_join 1");Check(guest.Accepted && !guest.Missed,"main menu join is accepted directly");
    guest.Dispose();SteamFriends.room=SteamFriends.connect="";
 }
 static void Main(){
    SteamApps.launch="+connect_lobby 88";
    var guest=new Invites(1,"2");guest.Listen();guest.Tick(0,false,false,true);
    Check(MM.joining==0,"cold launch waits for verified friend lobby");
    SteamFriends.gameLobby=88;MM.protocol="choptogether-world-5";
    guest.Tick(1,false,false,true);Joined(88);
    Check(guest.Accepted,"Steam cold launch after discovery and validation");
    guest.Dispose();Check(MM.left==88,"guest leaves on shutdown");
    var host=new Invites(2,"1");host.Listen();host.Tick(0,true,true,false);host.Invite();
    Check(MM.capacity==2 && MM.invited==0 && SteamFriends.connect=="+ct_join 1","two seats, friends only, direct presence, queued invite");
    Created(1);
    Check(host.Ready && MM.joinable && MM.invited==2 && SteamFriends.room=="88","lobby callback publishes room and invites paired partner");
    SteamFriends.connect="";host.Tick(15,true,true,false);
    Check(SteamFriends.connect=="+ct_join 1","refresh cleared presence");
    host.Tick(16,true,false,false);
    Check(!MM.joinable && SteamFriends.room=="" && SteamFriends.connect=="","full session closes joining and presence");
    host.Tick(17,true,true,false);MM.other=3;MM.left=0;host.Tick(20,true,true,false);
    Check(!host.Ready && MM.left==88,"abandon room with unpaired member");
    MM.other=0;MM.left=0;host.Tick(23,true,true,false);host.Stop();Created(1);
    Check(!host.Ready && MM.left==88 && SteamFriends.connect=="","late create after stop leaves lobby");
    host.Tick(24,true,true,false);host.Invite();Created(15);
    Check(SteamFriends.invite=="+ct_join 1" && host.TakeError()!=null,"Steam lobby refusal uses direct fallback");
    host.Tick(55,true,true,false);SteamFriends.invite="";host.Invite();host.Tick(71,true,true,false);
    Check(SteamFriends.invite=="+ct_join 1","slow creation releases queued direct invite");
    MM.left=0;Created(1);Check(MM.left==88,"leave delayed creation after timeout");
    host.Dispose();
    guest=new Invites(1,"2");guest.Listen();MM.joining=0;
    Invite(3,88);Check(!guest.Joining && MM.joining==0,"unpaired Steam invite ignored");
    Invite(1,88);MM.owner=3;MM.left=0;Joined(88);
    Check(MM.left==88 && !guest.Accepted,"reject changed lobby owner");
    Invite(1,88);MM.owner=1;MM.protocol="other";Joined(88);
    Check(!guest.Accepted,"reject incompatible lobby protocol");
    MM.protocol="choptogether-world-5";
    Invite(1,88);Joined(88);Check(guest.Accepted,"in-game invite with paired owner");
    guest.Stop();guest.Tick(1,false,false,true);
    Invite(0,88);guest.Tick(2,false,false,true);Joined(88);
    Check(guest.Accepted,"Shift+Tab join with no sender and verified friend room");
    guest.Stop();guest.Tick(3,false,false,true);
    Invite(1,88);MM.left=0;guest.Stop();Joined(88);
    Check(!guest.Accepted && MM.left==88,"cancel while joining leaves late lobby");
    guest.Tick(4,false,false,false);Invite(1,88);
    Check(!guest.Accepted && !guest.Joining,"active world ignores lobby invite");
    guest.Tick(5,false,false,true);Invite(1,88);guest.Tick(21,false,false,true);
    Check(!guest.Joining && !guest.Accepted,"lost enter callback releases menu");
    MM.left=0;Joined(88);Check(MM.left==88 && !guest.Accepted,"late join after timeout ignored");
    guest.Dispose();
    VerifyInvites(1,2);VerifyInvites(2,1);
    MM.owner=1;
    host=new Invites(2,"1");host.Listen();host.Tick(1,true,true,false);host.OpenPicker();
    SteamFriends.dialogConnect="";
    host.Tick(6,true,true,false);
    Check(SteamFriends.dialogConnect=="+ct_join 1","slow lobby opens Steam connect-string picker");
    host.Stop();Created(1);host.Tick(7,true,true,false);host.OpenPicker();host.CancelPicker();
    SteamFriends.dialogRoom=0;Created(1);host.Tick(8,true,true,false);
    Check(SteamFriends.dialogRoom==0,"closing co-op cancels delayed picker");
    host.Dispose();
    VerifyLifecycle();
    VerifyMissed();
 }
}
