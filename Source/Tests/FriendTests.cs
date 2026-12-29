// Joining any Steam friend, and the host's one answer per friend. The Steam
// stand-in holds a packet back until the receiver has sent to that sender.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Steamworks;
public partial class Plugin {
    const ulong thirdId=76561197960265731UL;
    void SetupFriend(string path,Type menu,ulong id=0){
        account=id;root=path;menuType=menu;pauseMenu=typeof(Pause);
        Directory.CreateDirectory(path);
        Frame();
    }
    static void ResetSteam(){
        SteamNetworking.ResetNetwork();SteamNetworking.ResetSessions(true);SteamNetworking.Clock=()=>Time.unscaledTime;
        SteamMatchmaking.other=0;SteamMatchmaking.owner=hostId;SteamMatchmaking.joining=0;
        SteamFriends.values.Clear();SteamFriends.personal=true;SteamFriends.ended.Clear();
        SteamFriends.names[hostId]="Host";SteamFriends.names[guestId]="Guest";SteamFriends.names[thirdId]="Third";
        SteamFriends.list=new[]{hostId,guestId,thirdId};SteamFriends.gameLobby=0;
        SteamApps.launch="";
    }
    static void RestoreSteam(string path,params Plugin[] all){
        foreach(var p in all)if(p!=null){
            p.Select();SteamUser.current=p.account!=0?p.account:p.isHost?hostId:guestId;
            p.Disconnect();if(p.invites!=null)p.invites.Dispose();if(p.door!=null)p.door.Dispose();
        }
        SteamNetworking.ResetNetwork();SteamFriends.personal=false;SteamFriends.names.Clear();
        SteamFriends.values.Clear();SteamFriends.ended.Clear();SteamFriends.list=new ulong[0];
        SteamFriends.connect=SteamFriends.room=SteamFriends.version="";
        if(Directory.Exists(path))Directory.Delete(path,true);
    }
    void Order(string command,ulong id){actionPeer=id;actionQueued=command;joinClicked=command=="friend";}
    void OpenLoaded(Action<int> run){
        string slot=null;
        Select();RouteSlot("save0",ref slot);
        player=new Player{extra=bag};Entered();run(30);
    }
    void QuitVisit(){
        Select();SteamUser.current=account!=0?account:guestId;Leaving();player=null;
        // A restarted game, so that the next visit starts clean.
        guestLock=false;
    }
    public static void RunFriends(){
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        ResetSteam();
        Plugin h=new Plugin(true),g=new Plugin(false),k=new Plugin(false);
        try{
            var menu=MenuStub();
            string home=Path.Combine(path,"host");
            h.SetupFriend(home,menu);g.SetupFriend(Path.Combine(path,"guest"),menu);k.SetupFriend(Path.Combine(path,"third"),menu,thirdId);
            Action<int> run=n=>{while(n-->0){Time.unscaledTime+=.1f;h.Guarded();g.Guarded();k.Guarded();}};
            Func<ulong,bool> silent=id=>!SteamNetworking.Accepted(hostId,id);
            run(40);
            Assert(h.doorOnly && h.wire==null && h.steam==null && h.KeepsOpen && SteamFriends.values[hostId+"/connect"]=="+ct_join "+hostId,
                "a loaded world opens to Steam friends without any ID");
            Assert(g.openWorlds.Count==1 && g.openWorlds[0].Id==hostId && g.openWorlds[0].Name=="Host" && PeerProfile.Gap("",g.openWorlds[0].Version)==null,
                "main menu lists the friend whose world is open");
            g.Order("friend",hostId);run(10);
            Assert(g.wire!=null && !g.wire.Paired && g.partnerId==hostId,"Join on a friend's row asks that friend's world");
            Assert(h.asking==guestId && h.askingName=="Guest" && h.AskNotice()=="Guest wants to join · pause to answer","host is asked about a new friend");
            run(300);
            Assert(h.asking==guestId && h.wire==null && h.saving==null && silent(guestId) && !g.wire.Paired,
                "nothing is opened or sent before the host answers");
            h.Order("allow",thirdId);run(5);
            Assert(h.asking==guestId && silent(guestId) && !h.Book.Allowed(thirdId),"an answer for another friend's row is ignored");
            h.Order("later",guestId);run(300);
            Assert(h.asking==0 && silent(guestId) && !h.Book.Blocked(guestId),"Not now stays quiet");
            run(350);Assert(h.asking==guestId,"Not now asks again later");
            h.Order("allow",guestId);run(60);
            Assert(h.asking==0 && h.partnerId==guestId && g.loadingGuest,"Let them join sends the world to the waiting friend");
            g.OpenLoaded(run);
            Assert(h.Playing && g.Playing,"approved friend reaches live play");
            k.Order("friend",hostId);run(50);
            Assert(h.Playing && h.asking==0 && silent(thirdId),"a second friend never disturbs a visit");
            k.Order("stop",0);k.Guarded(0x77);
            g.QuitVisit();run(60);
            Assert(h.wire!=null && !h.wire.Paired && h.partnerId==guestId,"world reopens after the visit");
            g.Order("friend",hostId);run(60);
            Assert(g.loadingGuest && h.asking==0,"approved friend gets straight back in");
            g.Select();SteamUser.current=guestId;g.Disconnect();Entered();Leaving();g.guestLock=false;run(60);
            // Both games restart.
            RestoreSteamKeep(h,g);
            h=new Plugin(true);g=new Plugin(false);
            h.SetupFriend(home,menu);g.SetupFriend(Path.Combine(path,"guest"),menu);run(40);
            Assert(h.wire!=null && h.partnerId==guestId && g.wire==null,"approval survives a restart");
            Assert(!g.Book.Allowed(hostId),"joining a friend does not let that friend into my world");
            // Someone new asks while the world waits for the approved friend.
            k.Order("friend",hostId);run(20);
            Assert(h.asking==thirdId && h.partnerId==guestId && !h.wire.Paired && silent(thirdId),"another friend is asked about separately");
            h.Order("block",thirdId);run(400);
            Assert(h.asking==0 && h.Book.Blocked(thirdId) && silent(thirdId) && !k.wire.Paired,"a blocked friend gets no answer and no more questions");
            g.Order("friend",hostId);run(60);
            Assert(g.loadingGuest && h.partnerId==guestId,"blocking one friend leaves the other alone");
            g.Select();SteamUser.current=guestId;g.Disconnect();Entered();Leaving();g.guestLock=false;run(60);
            h.Order("forget",thirdId);run(200);
            Assert(h.asking==thirdId,"a forgotten friend is asked about again");
            h.Order("allow",thirdId);run(60);
            Assert(h.partnerId==thirdId && k.loadingGuest,"host switches to the friend who is let in");
            k.OpenLoaded(run);
            Assert(h.Playing && k.Playing,"second approved friend reaches live play");
            g.Order("friend",hostId);run(50);
            Assert(h.Playing && h.partnerId==thirdId && !g.wire.Paired,"first friend waits while the world is taken");
            k.QuitVisit();run(300);
            Assert(h.partnerId==guestId && g.loadingGuest && h.asking==0,"waiting approved friend enters when the seat is free");
            g.Select();SteamUser.current=guestId;g.Disconnect();Entered();Leaving();g.guestLock=false;run(60);
            // The approval goes away between admission and the save.
            g.Order("friend",hostId);h.nextPartnerCheck=Time.unscaledTime+1000;h.Book.Forget(guestId);
            for(int i=0;i<40;i++){run(1);if(h.saving!=null)throw new Exception("Saved without an approval");}
            Assert(!g.GuestSaveReady && !g.loadingGuest,"no world is saved or sent once the approval is gone");
            g.Select();SteamUser.current=guestId;g.Disconnect();h.Book.Set(guestId,true);h.nextPartnerCheck=0;h.asking=0;run(400);
            Assert(h.wire!=null && h.partnerId==guestId,"world opens again for the approved friend");
            h.Order("forget",guestId);run(30);
            Assert(h.wire==null && h.doorOnly,"taking an approval back withdraws the waiting session");
            g.Order("friend",hostId);
            for(int i=0;i<60;i++){run(1);if(h.saving!=null)throw new Exception("Saved for a forgotten friend");}
            Assert(h.asking==guestId && !g.wire.Paired,"forgotten friend waits for a new answer");
            h.Guarded(0x77);run(20);
            Assert(h.asking==0 && h.hostClosed && !h.doorOnly && SteamFriends.values[hostId+"/connect"]=="","F8 closes the world and the question");
            h.Order("host",h.invites.Id);run(20);
            Assert(h.doorOnly,"hosting by hand opens the world again");
            run(200);Assert(h.asking==guestId,"and a friend who is still waiting is asked about");
            g.Order("stop",0);g.Guarded(0x77);run(950);
            Assert(h.asking==0,"question ends when the friend gives up");
            // Both friends play in their own worlds. Neither wants to join.
            h.Book.Set(guestId,true);File.WriteAllText(Path.Combine(home,"ChopPartner.txt"),guestId.ToString());run(80);
            g.player=new Player{extra=g.bag};g.Select();Entered();
            for(int i=0;i<400;i++){run(1);if(h.asking!=0 || g.asking!=0)throw new Exception("A friend's open world was taken for a request");}
            Assert(h.wire!=null && h.partnerId==guestId && g.KeepsOpen && silent(guestId),"two hosts never ask each other in");
            g.Select();SteamUser.current=guestId;Leaving();g.player=null;run(60);
            g.Order("friend",hostId);run(60);
            Assert(g.loadingGuest && h.asking==0,"and one of them can still join the other later");
            // The friendship or the approval ends during a visit.
            g.OpenLoaded(run);Assert(h.Playing && g.Playing,"visit before the friendship ends");
            h.noPause=true;run(10);SteamFriends.ended.Add(guestId);run(150);
            Assert(!h.Playing && (h.wire==null || !h.wire.Paired) && !g.Playing,"a visit ends when the friendship does");
            // The host keeps playing without opening a menu.
            g.QuitVisit();h.Book.Set(thirdId,true);k.Order("friend",hostId);run(200);
            Assert(h.partnerId==thirdId && k.loadingGuest,"other friends can still join after that");
            k.Select();SteamUser.current=thirdId;k.Disconnect();Entered();Leaving();k.guestLock=false;h.noPause=false;
            SteamFriends.ended.Clear();run(60);
            g.Order("friend",hostId);run(60);g.OpenLoaded(run);Assert(h.Playing && g.Playing,"visit before the block");
            h.Book.Set(guestId,false);run(150);
            Assert(!h.Playing && h.asking==0,"a visit ends when the host blocks that friend");
            g.QuitVisit();h.Book.Forget(guestId);h.Book.Forget(thirdId);run(60);
            // Not now counts for each friend separately.
            g.Order("friend",hostId);run(30);h.Order("later",guestId);k.Order("friend",hostId);run(30);
            Assert(h.asking==thirdId,"second friend is asked about next");
            h.Order("later",thirdId);run(250);
            Assert(h.asking==0,"Not now for one friend does not bring the other back");
            g.Order("stop",0);g.Guarded(0x77);k.Order("stop",0);k.Guarded(0x77);h.later.Clear();run(950);h.asking=0;
            // Steam still has a session open from an earlier visit, so it delivers
            // the packet instead of reporting a request.
            h.Guarded(0x77);run(5);h.Book.Forget(thirdId);h.Order("host",h.invites.Id);run(20);
            SteamNetworking.Accept(hostId,thirdId);
            k.Order("friend",hostId);run(20);
            Assert(h.doorOnly && h.asking==thirdId && h.saving==null && !k.wire.Paired,"a friend with an old Steam session is asked about while nobody is chosen");
            h.asking=0;h.Book.Set(guestId,true);run(20);
            Assert(h.wire!=null && h.partnerId==guestId,"an approved chosen friend opens the session");
            SteamNetworking.Accept(hostId,thirdId);run(30);
            Assert(h.asking==thirdId && h.partnerId==guestId && !h.wire.Paired && !k.wire.Paired,"and is asked about while the world waits for another friend");
            k.Order("stop",0);k.Guarded(0x77);h.Book.Forget(guestId);h.asking=0;run(80);
            SteamNetworking.ResetSessions(true);
            // Friendship ended, or never existed. Even an old approval does not count.
            h.Book.Set(thirdId,true);
            SteamFriends.ended.Add(thirdId);
            k.Order("friend",hostId);run(60);
            Assert(k.wire!=null && h.asking==0 && silent(thirdId) && h.wire==null,"someone who is not a Steam friend is ignored, even if approved before");
            h.Book.Forget(thirdId);run(150);
            Assert(h.asking==0 && silent(thirdId),"the host is never asked about someone who is not a Steam friend");
        }finally{RestoreSteam(path,h,g,k);}
        TestBook();
    }
    static void RestoreSteamKeep(params Plugin[] all){
        foreach(var p in all){
            p.Select();SteamUser.current=p.isHost?hostId:guestId;
            p.Disconnect();if(p.invites!=null)p.invites.Dispose();if(p.door!=null)p.door.Dispose();
        }
    }
    static void TestBook(){
        string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        try{
            Assert(!new FriendBook(file,1).Allowed(7) && new FriendBook(file,1).All().Count==0,"nobody is approved without an answer from the host");
            File.WriteAllLines(file,new[]{"block 5 1","allow 5 1","allow 6 1","","allow","allow x 1","allow 0 1","ALLOW 9 1","allow 4 extra","allow 4 1 1","allow 11 2","allow 12","block 13"});
            var book=new FriendBook(file,1);
            Assert(book.Blocked(5) && !book.Allowed(5) && book.Allowed(6) && book.All().Count==3,"damaged friend list never approves by accident");
            Assert(!book.Allowed(11) && !book.Allowed(12) && book.Blocked(13) && new FriendBook(file,2).Allowed(11) && !new FriendBook(file,2).Allowed(6),
                "an answer counts only for the Steam account that gave it");
            book.Set(5,true);book.Forget(6);book=new FriendBook(file,1);
            Assert(book.Allowed(5) && !book.Allowed(6) && !book.Blocked(6) && new FriendBook(file,2).Allowed(11),"friend answers are saved, the other account keeps its own");
            book.Saw(21);book=new FriendBook(file,1);
            Assert(book.Seen.Contains(21UL) && book.Seen.Contains(6UL) && !book.Allowed(21) && !book.Blocked(21) && !book.All().Contains(21),"an earlier friend is remembered for their bag, not approved");
            // A folder in the way fails on every system. Linux can replace an open file.
            File.Delete(file+".new");Directory.CreateDirectory(file+".new");
            bool failed=false;try{book.Set(6,true);}catch(IOException){failed=true;}catch(UnauthorizedAccessException){failed=true;}
            Assert(failed && !book.Allowed(6),"an answer that could not be saved does not count");
            Directory.Delete(file+".new");
            Assert(PeerProfile.Gap("Sam",PeerProfile.ModVersion)==null && PeerProfile.Gap("Sam",PeerProfile.ModVersion+(PeerProfile.ModVersion.Split('.').Length<4?".0":""))==null && PeerProfile.Gap("Sam","0.4.256")!=null && PeerProfile.Gap("Sam","")=="Sam needs to update Chop Together to "+PeerProfile.ModVersion &&
                PeerProfile.Gap("Sam","0.4.10.5").StartsWith("Sam needs") && PeerProfile.Gap("Sam","99.0.0.0")=="Update your Chop Together to 99.0.0.0 to join Sam",
                "version message names who must update");
        }finally{File.Delete(file);File.Delete(file+".bak");File.Delete(file+".new");}
    }
    // Steam tells the other side late, or the lobby changed in the meantime.
    public static void RunLateNews(){
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        ResetSteam();
        Plugin h=new Plugin(true),g=new Plugin(false),k=new Plugin(false);
        try{
            var menu=MenuStub();
            string home=Path.Combine(path,"host");Directory.CreateDirectory(home);
            File.WriteAllText(Path.Combine(home,"ChopPartner.txt"),guestId.ToString());
            h.SetupFriend(home,menu);g.SetupFriend(Path.Combine(path,"guest"),menu);k.SetupFriend(Path.Combine(path,"third"),menu,thirdId);
            h.Book.Set(guestId,true);h.Book.Set(thirdId,true);
            Action<int> run=n=>{while(n-->0){Time.unscaledTime+=.1f;h.Guarded();g.Guarded();k.Guarded();}};
            run(60);
            Assert(h.wire!=null && h.partnerId==guestId,"host waits for the friend who came last");
            // Steam still shows the world that the other friend has just left.
            Action<bool> shown=on=>SteamFriends.values[thirdId+"/connect"]=on?"+ct_join "+thirdId:"";
            k.Order("friend",hostId);
            for(int i=0;i<20;i++){shown(true);run(1);}
            Assert(h.partnerId==guestId && h.asking==0,"a friend whose own world is shown as open is not let in yet");
            shown(false);run(30);
            Assert(h.partnerId==thirdId && k.loadingGuest,"their one request still counts when Steam catches up");
            k.Select();SteamUser.current=thirdId;k.Disconnect();Entered();Leaving();k.guestLock=false;run(60);
            // A world that stays open keeps no request alive.
            h.Select();h.door.Clear();h.stillOpen.Clear();shown(true);h.door.Knock(thirdId);
            for(int i=0;i<90;i++){shown(true);run(1);}
            Assert(h.door.Take().Count==0,"a request from a friend who keeps hosting is dropped");
            shown(false);
            Action<ulong,ulong> lobby=(from,room)=>Callback<GameLobbyJoinRequested_t>.Notify(guestId,
                new GameLobbyJoinRequested_t{m_steamIDFriend=new CSteamID(from),m_steamIDLobby=new CSteamID(room)});
            Action<ulong> direct=from=>Callback<GameRichPresenceJoinRequested_t>.Notify(guestId,
                new GameRichPresenceJoinRequested_t{m_steamIDFriend=new CSteamID(from),m_rgchConnect="+ct_join "+from});
            Action gone=()=>{CallResult<LobbyEnter_t>.handler(new LobbyEnter_t{m_ulSteamIDLobby=88,m_EChatRoomEnterResponse=2},false);};
            // One join waits at the menu, then the player clicks another friend.
            direct(thirdId);run(20);
            Assert(g.wire!=null && !g.wire.Paired && g.partnerId==thirdId,"guest waits for a friend who does not answer");
            direct(hostId);run(80);
            Assert(g.partnerId==hostId && g.loadingGuest,"Join Game on another friend replaces the waiting join");
            // F8 in the same moment as a click cancels both.
            g.Select();SteamUser.current=guestId;g.Disconnect();Entered();Leaving();g.guestLock=false;run(60);
            direct(thirdId);run(20);direct(hostId);SteamUser.current=guestId;g.Guarded(0x77);run(80);
            Assert(g.wire==null && g.wanted==0 && !g.loadingGuest,"F8 also drops a click from the same moment");
            direct(hostId);run(80);
            direct(thirdId);run(10);
            Assert(g.partnerId==hostId && g.loadingGuest,"a click cannot interrupt a world that is loading");
            g.Select();SteamUser.current=guestId;g.Disconnect();Entered();Leaving();g.guestLock=false;run(60);
            SteamMatchmaking.protocol="choptogether-world-5";SteamFriends.values[hostId+"/ct_lobby"]="88";
            SteamMatchmaking.joining=0;lobby(hostId,88);run(3);gone();run(60);
            Assert(SteamMatchmaking.joining==88 && g.wire==null,"a lobby that refuses a fresh click starts nothing");
            g.player=new Player{extra=g.bag};g.Select();Entered();run(40);lobby(hostId,88);run(5);
            Assert(g.missedPeer==hostId && g.missedRoom==88,"lobby click in an own world is remembered");
            SteamMatchmaking.joining=0;g.Select();SteamUser.current=guestId;Leaving();g.player=null;run(20);
            Assert(SteamMatchmaking.joining==88 && g.wire==null,"the remembered lobby is tried first");
            gone();run(80);
            Assert(g.partnerId==hostId && g.loadingGuest,"when that lobby is gone, the friend's world is joined directly");
        }finally{RestoreSteam(path,h,g,k);}
    }
    // Everything the guest can click in Steam, for a friend who is not the last one.
    public static void RunSteamClicks(){
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        ResetSteam();
        Plugin h=new Plugin(true),g=new Plugin(false);
        try{
            var menu=MenuStub();
            Directory.CreateDirectory(Path.Combine(path,"host"));Directory.CreateDirectory(Path.Combine(path,"guest"));
            File.WriteAllText(Path.Combine(path,"host","ChopPartner.txt"),guestId.ToString());
            string chosen=Path.Combine(path,"guest","ChopPartner.txt");
            File.WriteAllText(chosen,thirdId.ToString());
            h.SetupFriend(Path.Combine(path,"host"),menu);g.SetupFriend(Path.Combine(path,"guest"),menu);
            Action<int> run=n=>{while(n-->0){Time.unscaledTime+=.1f;h.Guarded();g.Guarded();}};
            Action<ulong,string> direct=(from,line)=>Callback<GameRichPresenceJoinRequested_t>.Notify(guestId,
                new GameRichPresenceJoinRequested_t{m_steamIDFriend=new CSteamID(from),m_rgchConnect=line});
            Action<ulong,ulong> lobby=(from,room)=>Callback<GameLobbyJoinRequested_t>.Notify(guestId,
                new GameLobbyJoinRequested_t{m_steamIDFriend=new CSteamID(from),m_steamIDLobby=new CSteamID(room)});
            Action back=()=>{
                g.Select();SteamUser.current=guestId;g.Disconnect();
                if(g.abandonedLoad){Entered();Leaving();}
                g.guestLock=false;File.WriteAllText(chosen,thirdId.ToString());run(60);
                Assert(g.invites.Id==thirdId && g.wire==null,"guest is back at the menu with another friend chosen");
            };
            run(40);
            Assert(h.wire==null && h.doorOnly && !h.Book.Allowed(guestId),"the last chosen friend is not approved without an answer");
            h.Book.Set(guestId,true);
            direct(thirdId,"+ct_join "+hostId);run(30);direct(hostId,"+ct_join "+thirdId);run(30);direct(9,"+ct_join 9");run(30);
            Assert(g.lobbyInfo=="You can only join Steam friends" && g.wire==null && g.invites.Id==thirdId && h.partnerId==guestId,"invitation to somebody else's world, or from a stranger, does nothing");
            direct(hostId,"+ct_join "+hostId);run(60);
            Assert(g.partnerId==hostId && g.loadingGuest,"Join Game in Steam joins a friend who was not chosen before");
            back();
            g.player=new Player{extra=g.bag};g.Select();Entered();run(40);
            var own=g.steam;
            direct(hostId,"+ct_join "+hostId);run(20);
            Assert(ReferenceEquals(own,g.steam) && g.inWorld && g.MissedJoin(Time.unscaledTime,15)=="Return to the main menu to join Host","own world keeps running and names the right friend");
            g.Select();SteamUser.current=guestId;Leaving();g.player=null;run(80);
            Assert(g.partnerId==hostId && g.loadingGuest,"the remembered friend is joined at the main menu");
            back();
            SteamFriends.values[hostId+"/ct_lobby"]="88";
            g.player=new Player{extra=g.bag};g.Select();Entered();run(40);lobby(0,88);run(5);
            Assert(g.missedPeer==hostId && g.missedName=="Host","a lobby click without a name is remembered for the room's owner");
            // The friend chosen last only visits that room.
            g.missedPeer=0;SteamFriends.gameLobby=88;lobby(0,88);run(5);
            Assert(g.missedPeer==hostId,"a friend who is only in the lobby is not taken for its owner");
            SteamFriends.gameLobby=0;
            g.Guarded(0x77);g.Select();SteamUser.current=guestId;Leaving();g.player=null;g.hostClosed=false;run(60);
            Assert(g.wire==null,"F8 forgets that friend too");
            // Steam lobby, first with and then without the inviting friend's name.
            SteamMatchmaking.protocol="choptogether-world-5";SteamFriends.values[hostId+"/ct_lobby"]="88";
            foreach(ulong from in new[]{hostId,0UL}){
                SteamMatchmaking.joining=0;lobby(from,88);run(2);
                Assert(SteamMatchmaking.joining==88 && g.invites.Id==hostId && g.wire==null,"lobby click "+from.ToString().Length+" enters the friend's own room");
                CallResult<LobbyEnter_t>.handler(new LobbyEnter_t{m_ulSteamIDLobby=88,m_EChatRoomEnterResponse=1},false);run(60);
                Assert(g.partnerId==hostId && g.loadingGuest,"lobby click joins that friend");
                back();
            }
            SteamMatchmaking.joining=0;lobby(9,88);run(5);
            Assert(SteamMatchmaking.joining==0 && g.invites.Id==thirdId,"lobby invitation from a stranger does nothing");
            SteamFriends.list=new[]{hostId,guestId,thirdId,2UL};SteamFriends.values["2/ct_lobby"]="88";
            SteamMatchmaking.joining=0;lobby(0,88);run(30);
            Assert(g.invites.Id==thirdId && SteamMatchmaking.joining==0,"a room that two friends claim is not guessed");
            g.Select();g.invites.Stop();SteamFriends.values.Remove("2/ct_lobby");
            // Steam starts the game with the join, before any friend was chosen.
            foreach(string line in new[]{"+ct_join "+hostId,"+connect_lobby 88"}){
                g.Select();SteamUser.current=guestId;g.invites.Dispose();g.door.Dispose();
                typeof(Invites).GetField("launchChecked",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,false);
                SteamApps.launch=line;SteamMatchmaking.joining=0;
                g=new Plugin(false);g.SetupFriend(Path.Combine(path,"fresh"),menu);run(20);
                if(SteamMatchmaking.joining==88){
                    CallResult<LobbyEnter_t>.handler(new LobbyEnter_t{m_ulSteamIDLobby=88,m_EChatRoomEnterResponse=1},false);run(5);
                }
                run(40);
                Assert(g.partnerId==hostId && g.loadingGuest,"game started by Steam with "+line.Split(' ')[0]+" joins that friend");
                g.Select();SteamUser.current=guestId;g.Disconnect();Entered();Leaving();g.guestLock=false;
                File.Delete(Path.Combine(path,"fresh","ChopPartner.txt"));SteamApps.launch="";run(60);
            }
            g.Select();SteamUser.current=guestId;g.invites.Dispose();g.door.Dispose();
            g=new Plugin(false);g.SetupFriend(Path.Combine(path,"guest"),menu);run(60);
            // Versions are compared before anything is opened.
            foreach(string version in new[]{"0.4.10.5","","99.0.0.0"}){
                SteamFriends.values[hostId+"/ct_version"]=version;
                g.Order("friend",hostId);run(3);
                Assert(g.wire==null && g.steam==null && !h.wire.Paired &&
                    g.lobbyInfo==(version=="99.0.0.0"?"Update your Chop Together to 99.0.0.0 to join Host":"Host needs to update Chop Together to "+PeerProfile.ModVersion),
                    "version "+(version==""?"unknown":version)+" stops the join and says who must update");
            }
            SteamFriends.values[hostId+"/ct_version"]=PeerProfile.ModVersion;
            g.Order("friend",hostId);g.soloChosen=true;run(60);
            Assert(g.wire==null,"solo action cancels a friend's row pressed in the same moment");
            g.Order("friend",hostId);g.Guarded(0x77);run(60);
            Assert(g.wire==null,"F8 cancels a friend's row pressed in the same moment");
            back();
            direct(hostId,"+ct_join "+hostId);g.Guarded(0x77);run(60);
            Assert(g.wire==null,"F8 cancels a Steam join of another friend in the same moment");
            h.door.Clear();h.door.Now=100;h.door.Knock(thirdId);h.door.Now=125;h.door.Knock(guestId);h.door.Now=161;
            Assert(h.door.Take().SequenceEqual(new[]{guestId}) && h.door.Take().Count==0,"an old request is not brought up later");
            // A stranger cannot fill the host's lobby, a friend may wait in it.
            h.Select();SteamUser.current=hostId;
            Assert(h.invites.Welcome(thirdId) && !h.invites.Welcome(9),"only Steam friends may wait in the lobby");
            h.Book.Set(thirdId,false);
            Assert(!h.invites.Welcome(thirdId),"a blocked friend may not wait in the lobby");
            for(int i=0;i<600 && CallResult<LobbyCreated_t>.handler==null;i++)run(1);
            CallResult<LobbyCreated_t>.handler(new LobbyCreated_t{m_ulSteamIDLobby=88,m_eResult=1},false);
            SteamMatchmaking.other=thirdId;SteamMatchmaking.left=0;CallResult<LobbyCreated_t>.handler=null;run(100);
            Assert(SteamMatchmaking.left==88 && !h.invites.Ready && CallResult<LobbyCreated_t>.handler==null &&
                SteamFriends.values[hostId+"/connect"]=="+ct_join "+hostId,"an unwelcome visitor closes the lobby for a while, not the world");
            SteamMatchmaking.other=0;g.Order("friend",hostId);run(60);
            g.Select();SteamUser.current=guestId;g.Disconnect();Entered();Leaving();run(60);
            Assert(h.wire!=null && CallResult<LobbyCreated_t>.handler==null,"a short visit does not end that pause");
            h.Select();SteamUser.current=hostId;h.invites.Dispose();h.invites=null;h.refreshFriend=0;run(20);
            Assert(h.invites!=null && CallResult<LobbyCreated_t>.handler==null,"and neither does choosing another friend");
            for(int i=0;i<700 && CallResult<LobbyCreated_t>.handler==null;i++)run(1);
            Assert(CallResult<LobbyCreated_t>.handler!=null,"lobby comes back later");
        }finally{RestoreSteam(path,h,g);}
    }
}
