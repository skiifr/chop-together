// Run the real lobby dispatch, handshake, checkpoint and consent logic together.
// The Steam client and both Unity scenes are in-memory fixtures.
using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading.Tasks;
using UnityEngine;
using Steamworks;
namespace BepInEx { static class Paths { public static string GameRootPath; } }
class FlowTests { public static void Main(){Plugin.RunFlow();Plugin.RunDropIn();Plugin.RunJoin();Plugin.RunMissed();Plugin.RunStuck();Plugin.RunSolo();Plugin.RunFriends();Plugin.RunSteamClicks();Plugin.RunLateNews();} }
public partial class Plugin {
    class Pause:Component {}
    enum MenuPage { Game,Lobby }
    MenuPage page=MenuPage.Lobby;
    bool openLobby,hidden,f8,offMenu;
    int key;
    string root;
    bool noPause;
    ulong account; // a third player, or zero
    static readonly ulong hostId=76561197960265729UL,guestId=hostId+1;
    public static bool IsInitialized(){return true;}
    MethodInfo initialized=typeof(Plugin).GetMethod("IsInitialized");
    bool Press(int code,ref bool prior){return code==key;}
    // Give the fixture the exact generated name used by the game's load button.
    static Type MenuStub(){
        var a=AppDomain.CurrentDomain.DefineDynamicAssembly(new AssemblyName("MockMenu"),AssemblyBuilderAccess.Run);
        var t=a.DefineDynamicModule("Mock").DefineType("MockMenu",TypeAttributes.Public,typeof(Component));
        var il=t.DefineMethod("<Awake>b__16_3",MethodAttributes.Public,typeof(void),Type.EmptyTypes).GetILGenerator();
        il.Emit(OpCodes.Ret);
        return t.CreateType();
    }
    void Frame(int press=0){
        Select();BepInEx.Paths.GameRootPath=root;SteamUser.current=account!=0?account:isHost?hostId:guestId;
        UnityEngine.Object.scene=new Component[]{bag,box,machine,inWorld?(Component)new Pause():(Component)Activator.CreateInstance(menuType)};
        if(offMenu || (noPause && inWorld))UnityEngine.Object.scene=new Component[]{bag,box,machine};
        key=press;
        SessionKeys(Time.unscaledTime);LobbyTick(Time.unscaledTime);
        if(wire!=null)WorldTick(Time.unscaledTime);
    }
    void SetupFlow(string path,Type menu){
        root=path;menuType=menu;pauseMenu=typeof(Pause);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path,"ChopPartner.txt"),(isHost?guestId:hostId).ToString());
        SteamUser.current=account!=0?account:isHost?hostId:guestId;
        if(!File.Exists(Path.Combine(path,"ChopFriends.txt")))File.WriteAllText(Path.Combine(path,"ChopFriends.txt"),"allow "+(isHost?guestId:hostId)+" "+SteamUser.current);
        Frame();
    }
    bool hooksMissing;
    partial void MissingHooks(ref bool missing){missing=hooksMissing;}
    // Same recovery the plugin's Update applies around a frame.
    void Guarded(int press=0){
        try{Frame(press);}
        catch(Exception e){
            // Only a guest leaving or a refused partner is part of this scenario.
            if(e.Message!="Partner disconnected" && e.Message!="Steam partner changed")throw;
            bool hosting=wire!=null && wire.Host;
            Disconnect();
            if(hosting)HostFailed(e,Time.unscaledTime);
        }
    }
    public static void RunDropIn(){
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        SteamNetworking.ResetNetwork();
        SteamMatchmaking.other=0;SteamMatchmaking.owner=hostId;
        var h=new Plugin(true);var g=new Plugin(false);
        try{
            var menu=MenuStub();
            h.SetupFlow(Path.Combine(path,"host"),menu);g.SetupFlow(Path.Combine(path,"guest"),menu);
            Action<int> run=n=>{while(n-->0){Time.unscaledTime+=.1f;h.Guarded();g.Guarded();}};
            run(10);
            Assert(h.wire==null,"a freshly loaded world settles before opening");
            run(20);
            Assert(h.wire!=null && h.wire.Host && !h.wire.Paired && !h.openLobby && SteamFriends.connect=="+ct_join "+hostId,
                "loaded world opens to the paired friend without a click");
            Assert(g.wire==null && !g.guestLock,"main menu never hosts or joins by itself");
            h.Guarded(0x77);run(100);
            Assert(h.wire==null && h.hostClosed && !h.KeepsOpen,"F8 closes an idle open world");
            h.actionPeer=guestId;h.actionQueued="host";run(5);
            Assert(h.wire!=null && h.KeepsOpen,"manual hosting opens a closed world again");
            string pairing=Path.Combine(h.root,"ChopPartner.txt");
            File.WriteAllText(pairing,"3");run(45);
            Assert(h.wire==null || h.partnerId==3,"changing partner withdraws the waiting world");
            File.WriteAllText(pairing,guestId.ToString());run(200);
            Assert(h.wire!=null && h.partnerId==guestId,"restored partner reopens");
            var first=h.wire;
            run(3000);
            Assert(ReferenceEquals(first,h.wire),"open world waits indefinitely in one session");
            for(int visit=1;visit<=3;visit++){
                g.actionPeer=hostId;g.actionQueued="join";run(40);
                Assert(g.GuestSaveReady,"guest joins without host input, visit "+visit);
                g.Guarded(0x76);
                string slot=null;RouteSlot("save0",ref slot);
                g.player=new Player{extra=g.bag};Entered();run(30);
                Assert(h.Playing && g.Playing,"visit "+visit+" reaches live play");
                g.Select();SteamUser.current=guestId;Leaving();g.player=null;run(10);
                Assert(h.wire==null && h.KeepsOpen && !h.openLobby,"guest leaving does not open the host menu");
                run(30);
                Assert(h.wire!=null && !h.wire.Paired,"world reopens after visit "+visit);
            }
            h.Guarded(0x77);run(200);
            Assert(h.wire==null && SteamFriends.connect=="","stopping by hand keeps the world closed");
            h.Select();h.inWorld=false;h.player=null;run(5);
            h.player=new Player{extra=h.bag};h.inWorld=true;run(30);
            Assert(h.wire!=null,"loading a world opens it again");
            h.Select();h.inWorld=false;h.player=null;run(5);
            h.player=new Player{extra=h.bag};h.inWorld=true;run(5);h.Guarded(0x77);run(100);
            Assert(h.wire==null && h.hostClosed,"F8 before the world opens keeps it closed");
            h.Select();h.inWorld=false;run(5);h.inWorld=true;SteamApps.build=0;run(30);
            Assert(h.wire==null && h.KeepsOpen && !h.openLobby,"Steam metadata failure retries without opening a menu");
            SteamApps.build=1234;run(320);
            Assert(h.wire!=null,"world opens once Steam recovers");
            h.Select();h.Disconnect();h.hooksMissing=true;SteamApps.build=0;run(40);
            Assert(h.wire==null && h.hostClosed && !h.KeepsOpen,"missing game hooks stop background retries");
            h.hooksMissing=false;SteamApps.build=1234;h.hostClosed=false;h.openAt=0;run(30);
            // The pairing changes between admission and the save.
            g.actionPeer=hostId;g.actionQueued="join";
            h.nextPartnerCheck=Time.unscaledTime+1000;File.WriteAllText(pairing,"3");
            for(int i=0;i<40;i++){run(1);if(h.saving!=null)throw new Exception("Saved for a removed partner");}
            Assert(!g.GuestSaveReady,"removed partner never receives a world");
            File.WriteAllText(pairing,guestId.ToString());h.nextPartnerCheck=0;
            g.Select();SteamUser.current=guestId;g.Disconnect();run(400);
            Assert(h.wire!=null,"world reopens for the restored partner");
            h.Select();h.Disconnect();h.HostFailed(new InvalidDataException("bad"),Time.unscaledTime);run(250);
            Assert(h.wire==null,"faulty session backs off");
            run(60);Assert(h.wire!=null,"backoff ends");
            h.Select();h.Disconnect();h.guestLock=true;run(100);
            Assert(h.wire==null,"guest-locked game never opens a borrowed world");
        }finally{
            foreach(var p in new[]{h,g}){
                p.Select();p.Disconnect();if(p.invites!=null)p.invites.Dispose();
            }
            if(Directory.Exists(path))Directory.Delete(path,true);
        }
    }
    // The guest's own Join press is the only action. Every other way to a
    // finished transfer still waits for the manual confirmation.
    public static void RunJoin(){
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        SteamNetworking.ResetNetwork();
        SteamMatchmaking.other=0;SteamMatchmaking.owner=hostId;
        var h=new Plugin(true);var g=new Plugin(false);
        try{
            var menu=MenuStub();
            h.SetupFlow(Path.Combine(path,"host"),menu);g.SetupFlow(Path.Combine(path,"guest"),menu);
            Action<int> run=n=>{while(n-->0){Time.unscaledTime+=.1f;h.Guarded();g.Guarded();}};
            // Stop while the transfer is still running, at the same point each time.
            Action partial=()=>{
                for(int i=0;i<40 && (g.checkpoint==null || g.checkpoint.Offset==0);i++)run(1);
                Assert(g.wire!=null && g.checkpoint.Offset>0 && !g.checkpoint.Done,"transfer is under way");
            };
            Action leave=()=>{
                g.Select();SteamUser.current=guestId;g.Disconnect();
                // A cancelled native load still opens its world, then the guest leaves it.
                if(g.abandonedLoad){Entered();Leaving();}
                run(60);
            };
            run(40);
            g.Guarded(0x76);run(40);
            string slot=null;
            Assert(g.loadingGuest && g.guestLock && !g.Playing && g.joinConsent==null,"one Join press loads the verified world");
            g.Select();
            Assert(!RouteSlot("save0",ref slot) && new FileInfo(slot).Length==550123,"one-press join reads the staged host save");
            g.player=new Player{extra=g.bag};Entered();run(30);
            Assert(h.Playing && g.Playing,"one Join press reaches live play");
            g.Select();SteamUser.current=guestId;Leaving();g.player=null;run(60);
            g.Guarded(0x76);run(40);
            Assert(g.loadingGuest && g.guestLock,"one press also rejoins with saving still off");
            leave();
            Action<string> manual=what=>{
                g.actionPeer=hostId;g.actionQueued="join";run(60);
                Assert(g.GuestSaveReady && !g.loadingGuest,what);
            };
            manual("a completed load leaves no consent behind");leave();
            g.Guarded(0x76);partial();g.Guarded(0x77);
            Assert(g.wire==null && g.joinConsent==null && !g.loadingGuest,"F8 cancels a one-press join during the transfer");
            run(60);manual("cancelled Join press does not load a later session");leave();
            g.Guarded(0x76);partial();h.Guarded(0x77);run(5);
            Assert(g.wire==null && !g.loadingGuest,"host leaving ends the one-press join");
            h.hostClosed=false;run(60);manual("lost Join press does not load a later session");leave();
            g.Guarded(0x76);g.actionQueued="stop";run(60);
            Assert(g.wire==null && !g.loadingGuest,"cancel right after the press never joins");
            g.actionPeer=hostId;g.actionQueued="join";g.joinClicked=true;g.Guarded(0x77);run(60);
            Assert(g.wire==null && !g.loadingGuest,"F8 in the same moment as a menu Join cancels it");
            g.Guarded(0x76);partial();g.offMenu=true;run(40);
            Assert(g.GuestSaveReady && !g.loadingGuest,"nothing loads after the guest leaves the main menu");
            g.offMenu=false;leave();
            g.Guarded(0x76);partial();g.offMenu=true;g.scanMenu=0;run(1);
            Assert(!g.checkpoint.Done,"guest leaves the menu before the transfer ends");
            g.offMenu=false;g.scanMenu=0;run(40);
            Assert(g.GuestSaveReady && !g.loadingGuest,"returning to the menu does not restore the Join press");
            g.Guarded(0x76);
            Assert(g.loadingGuest,"manual confirmation still works without a Join press");leave();
            g.Guarded(0x76);partial();
            string pairing=Path.Combine(g.root,"ChopPartner.txt");
            File.WriteAllText(pairing,"3");run(40);
            Assert(g.GuestSaveReady && !g.loadingGuest,"changed partner withdraws the Join press");
        }finally{
            foreach(var p in new[]{h,g}){
                p.Select();p.Disconnect();if(p.invites!=null)p.invites.Dispose();
            }
            if(Directory.Exists(path))Directory.Delete(path,true);
        }
    }
    // Accepting a Steam join from inside one's own world.
    public static void RunMissed(){
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        SteamNetworking.ResetNetwork();
        SteamMatchmaking.other=0;SteamMatchmaking.owner=hostId;
        var h=new Plugin(true);var g=new Plugin(false);
        try{
            var menu=MenuStub();
            h.SetupFlow(Path.Combine(path,"host"),menu);g.SetupFlow(Path.Combine(path,"guest"),menu);
            Action<int> run=n=>{while(n-->0){Time.unscaledTime+=.1f;h.Guarded();g.Guarded();}};
            Action enter=()=>{g.player=new Player{extra=g.bag};g.Select();Entered();run(40);};
            Action quit=()=>{g.Select();SteamUser.current=guestId;Leaving();g.player=null;};
            Action accept=()=>{
                Callback<GameRichPresenceJoinRequested_t>.handler(new GameRichPresenceJoinRequested_t{
                    m_steamIDFriend=new CSteamID(hostId),m_rgchConnect="+ct_join "+hostId});
            };
            enter();
            Assert(g.wire!=null && g.wire.Host && g.MissedJoin(Time.unscaledTime,15)==null,"guest plays an own open world without a join notice");
            var own=g.wire;accept();run(1);
            Assert(g.MissedJoin(Time.unscaledTime,15)=="Return to the main menu to join Partner","Steam join inside a world explains the next step");
            run(160);
            Assert(ReferenceEquals(own,g.wire) && g.inWorld && !g.guestLock && g.MissedJoin(Time.unscaledTime,15)==null &&
                g.MissedJoin(Time.unscaledTime,MissedJoinLife)!=null,"own world keeps running and the screen notice ends first");
            // The player was paused all this time and only now sees the screen.
            Assert(g.MissedNotice(Time.unscaledTime)!=null,"screen notice waits until the player can see it");
            run(100);Assert(g.MissedNotice(Time.unscaledTime)!=null,"screen notice stays for its full time");
            run(60);Assert(g.MissedNotice(Time.unscaledTime)==null && g.missedPeer!=0,"screen notice ends before the request does");
            quit();run(60);
            Assert(g.loadingGuest && g.guestLock && g.missedPeer==0,"reaching the main menu continues the join and loads the world");
            g.Select();SteamUser.current=guestId;g.Disconnect();run(60);
            Assert(g.wire==null,"a continued join is used once");
            enter();accept();run(1);g.Guarded(0x77);quit();run(60);
            Assert(g.wire==null && g.guestLock,"F8 drops a remembered Steam join after a visit too");
            g.guestLock=g.hostClosed=false; // A restarted game.
            enter();accept();run(1);
            Assert(g.MissedNotice(Time.unscaledTime)!=null,"a new request shows its notice again");
            run(1250);
            Assert(g.MissedJoin(Time.unscaledTime,MissedJoinLife)==null,"old Steam join is forgotten");
            Assert(g.MissedNotice(Time.unscaledTime)==null,"a forgotten join never starts a screen notice");
            quit();run(60);Assert(g.wire==null,"forgotten Steam join never starts at the main menu");
            enter();accept();run(1);g.Guarded(0x77);quit();run(60);
            Assert(g.wire==null,"F8 drops a remembered Steam join");
            g.hostClosed=false;enter();
            Callback<GameLobbyJoinRequested_t>.handler(new GameLobbyJoinRequested_t{m_steamIDFriend=new CSteamID(hostId),m_steamIDLobby=new CSteamID(91)});run(1);
            Assert(g.invites.Id==hostId && g.missedPeer==hostId && g.missedRoom==91,"a lobby invitation from the friend chosen last keeps its room");
            accept();run(1);
            Assert(g.missedRoom==0,"a direct invitation after it needs no room");
            string pairing=Path.Combine(g.root,"ChopPartner.txt");
            File.WriteAllText(pairing,"3");quit();run(60);
            Assert(g.wire==null && g.missedPeer==0,"a new partner drops the remembered Steam join");
        }finally{
            foreach(var p in new[]{h,g}){
                p.Select();p.Disconnect();if(p.invites!=null)p.invites.Dispose();
            }
            if(Directory.Exists(path))Directory.Delete(path,true);
        }
    }
    // A guest whose native load hangs, then finishes long after the deadline.
    public static void RunStuck(){
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        SteamNetworking.ResetNetwork();
        SteamMatchmaking.other=0;SteamMatchmaking.owner=hostId;
        var h=new Plugin(true);var g=new Plugin(false);
        try{
            var menu=MenuStub();
            h.SetupFlow(Path.Combine(path,"host"),menu);g.SetupFlow(Path.Combine(path,"guest"),menu);
            Action<int> run=n=>{while(n-->0){Time.unscaledTime+=.1f;h.Guarded();g.Guarded();}};
            // Waits for the deadline and reports how long the load was allowed.
            string limit="Host world took too long to load";
            Func<float> expire=()=>{
                float start=Time.unscaledTime;
                while(Time.unscaledTime-start<700){
                    try{run(1);}
                    catch(TimeoutException e){
                        if(e.Message!=limit)throw;
                        g.Select();SteamUser.current=guestId;g.Fail(e);
                        return Time.unscaledTime-start;
                    }
                }
                return float.MaxValue;
            };
            run(40);g.Guarded(0x76);run(40);
            Assert(g.loadingGuest && h.wire.Paired && !h.Playing,"host is reserved while the guest loads");
            var reserved=h.wire;var staged=g.tempPath;
            run(5000);
            Assert(ReferenceEquals(reserved,h.wire) && g.loadingGuest && File.Exists(staged),"an eight-minute load is left alone");
            float waited=expire();
            Assert(waited<120 && g.wire==null && g.guestLock && !g.loadingGuest && !g.loaded,"a load past its deadline ends the session and keeps the save lock");
            run(60);
            Assert(h.wire!=null && !ReferenceEquals(reserved,h.wire) && !h.wire.Paired && h.KeepsOpen,"host is open again after the guest's load expired");
            g.Select();
            string slot=null;Task write=null;
            Assert(!RouteSlot("save0",ref slot) && slot==staged+".cancelled" && !File.Exists(slot),"an expired load cannot fall through to the guest's own save");
            Assert(!ProtectSave(ref write) && !((Task<bool>)write).Result,"an expired load still cannot save");
            // The friend tries again before the first native load finishes.
            g.Guarded(0x76);run(40);
            Assert(g.wire==null && g.steam==null && !g.loadingGuest && g.lobbyInfo=="Last world may still be loading · restart the game to join",
                "no new join while an abandoned load may still run");
            g.Select();SteamUser.current=guestId;Leaving();run(5);g.Guarded(0x76);
            Assert(g.wire==null && g.abandonedLoad,"leaving without a world does not end the abandoned load");
            // Should a session still slip through, the late world must not enter it.
            g.abandonedLoad=false;
            g.Guarded(0x76);
            for(int i=0;i<40 && (g.checkpoint==null || g.checkpoint.Offset==0);i++)run(1);
            Assert(g.wire!=null && g.wire.Paired && !g.loadingGuest,"another join can start after the deadline");
            g.player=new Player{extra=g.bag};g.Select();Entered();
            Assert(Guest && !ProtectSave(ref write),"late world stays isolated and unsaved");
            run(60);
            Assert(g.wire==null && !g.Playing && g.guestLock && h.wire!=null && !h.wire.Paired,"late world never joins a newer session or keeps the host reserved");
            g.Select();SteamUser.current=guestId;Leaving();g.player=null;run(60);
            g.Guarded(0x76);run(40);
            Assert(g.loadingGuest,"guest can join again after leaving the late world");
            // The world is up at the deadline, only its player is missing.
            run(5900);g.Select();Entered();
            run(150);
            Assert(g.wire!=null && g.loadingGuest,"a world that just opened gets time to finish");
            g.Select();string opened=null;RouteSlot("save0",ref opened);
            g.player=new Player{extra=g.bag};run(30);
            Assert(h.Playing && g.Playing,"slow load still reaches live play");
            run(300);Assert(h.Playing && g.Playing,"load deadline ends with the load");
            // Cancel while the native load runs. It opens, is left, and joining works again.
            g.Select();SteamUser.current=guestId;Leaving();g.player=null;run(60);
            Assert(!g.abandonedLoad,"a finished visit leaves no abandoned load");
            g.Guarded(0x76);run(40);
            Assert(g.loadingGuest,"visit after a slow load starts");
            g.Guarded(0x77);run(40);g.Guarded(0x76);run(40);
            Assert(g.wire==null && g.abandonedLoad && !g.loadingGuest,"F8 during the native load blocks a second load");
            g.player=new Player{extra=g.bag};g.Select();Entered();run(10);
            Assert(Guest && g.abandonedLoad && !ProtectSave(ref write),"abandoned world opens isolated and unsaved");
            g.Select();SteamUser.current=guestId;Leaving();g.player=null;run(10);
            g.Guarded(0x76);run(40);
            Assert(g.loadingGuest,"joining works again after the abandoned world is left");
            // The game reports leaving before that world ever opened.
            string route=g.tempPath;g.Select();SteamUser.current=guestId;Leaving();
            Assert(!RouteSlot("save0",ref slot) && slot==route+".cancelled","leaving during the load cannot fall through to the guest's own save");
            BeginFastLoad();run(5);g.Guarded(0x76);run(5);
            Assert(!g.soloLoading && g.wire==null && g.lobbyInfo=="Last world may still be loading · restart the game to join",
                "a cancelled load that starts late is not taken for a solo load");
            g.player=new Player{extra=g.bag};g.Select();Entered();run(10);
            g.Select();SteamUser.current=guestId;Leaving();g.player=null;run(10);
            g.Guarded(0x76);run(40);
            Assert(g.loadingGuest,"joining works after that world is left");
            // Cancelled before the game read the save. It returns to the menu
            // without any world, and nothing is left to wait for.
            g.Guarded(0x77);run(5);
            Assert(g.abandonedLoad,"cancelling the load blocks another join at first");
            g.Select();EndFastLoad();
            Assert(!g.abandonedLoad && g.guestLock,"the main menu proves that the cancelled load is over, saving stays off");
            run(20);g.Guarded(0x76);run(40);
            Assert(g.loadingGuest,"joining works again without a restart");
            g.Select();EndFastLoad();
            Assert(g.loadingGuest && !g.abandonedLoad,"a load that still belongs to the session is left alone");
            // Cancel between the world opening and its player appearing.
            g.Select();Entered();g.Guarded(0x77);
            Assert(Guest,"cancelled world is isolated before its player appears");
            g.Select();SteamUser.current=guestId;Leaving();run(20);
            Assert(!g.abandonedLoad,"leaving an opened world ends its load");
            g.Guarded(0x76);run(40);g.Select();SteamUser.current=guestId;Leaving();
            Assert(g.abandonedLoad,"a session exit before the world opens leaves its load unproven");
            // The transfer finished, but nobody opens the world.
            Entered();Leaving();run(60);
            Action ready=()=>{
                g.actionPeer=hostId;g.actionQueued="join";run(40);
                Assert(g.GuestSaveReady && !g.loadingGuest,"world waits for a manual confirmation");
            };
            ready();run(5500);
            Assert(g.GuestSaveReady,"a world can wait nine minutes for its confirmation");
            g.Guarded(0x76);run(5500);
            Assert(g.loadingGuest,"loading gets its full time after a late confirmation");
            g.Select();SteamUser.current=guestId;Entered();Leaving();run(60);
            ready();reserved=h.wire;limit="Host world was not opened in time. Join again.";waited=expire();run(60);
            Assert(waited<620 && g.wire==null && !g.abandonedLoad && h.wire!=null && !ReferenceEquals(reserved,h.wire) && !h.wire.Paired,
                "a world nobody opens frees the host");
            ready();
        }finally{
            foreach(var p in new[]{h,g}){
                p.Select();p.Disconnect();if(p.invites!=null)p.invites.Dispose();
            }
            if(Directory.Exists(path))Directory.Delete(path,true);
        }
    }
    // The main menu can stay visible while the guest's own save is loading.
    public static void RunSolo(){
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        SteamNetworking.ResetNetwork();
        SteamMatchmaking.other=0;SteamMatchmaking.owner=hostId;
        var h=new Plugin(true);var g=new Plugin(false);
        try{
            var menu=MenuStub();
            h.SetupFlow(Path.Combine(path,"host"),menu);g.SetupFlow(Path.Combine(path,"guest"),menu);
            Action<int> run=n=>{while(n-->0){Time.unscaledTime+=.1f;h.Guarded();g.Guarded();}};
            Action accept=()=>Callback<GameRichPresenceJoinRequested_t>.handler(new GameRichPresenceJoinRequested_t{
                m_steamIDFriend=new CSteamID(hostId),m_rgchConnect="+ct_join "+hostId});
            Action begin=()=>{g.Select();BeginFastLoad();};
            string slot=null;
            run(40);
            accept();Assert(g.invites.Accepted,"Steam admission is pending");
            g.soloChosen=true;run(60);
            Assert(g.wire==null && !g.invites.Accepted,"solo action cancels a pending Steam admission");
            g.actionPeer=hostId;g.actionQueued="join";g.joinClicked=true;g.soloChosen=true;run(60);
            Assert(g.wire==null,"solo action cancels a queued join");
            g.missedPeer=hostId;g.missedAt=Time.unscaledTime;g.soloChosen=true;run(60);
            Assert(g.wire==null && g.missedPeer==0,"solo action cancels a remembered join");
            // Accepted right after the click, before the game shows it is loading.
            g.soloChosen=true;run(1);accept();run(5);
            Assert(g.wire==null && g.invites.Accepted,"Steam join waits while a solo load may start");
            begin();run(60);
            Assert(g.wire==null && g.atMenu,"no join starts under a visible menu during a solo load");
            g.Guarded(0x76);run(20);
            Assert(g.wire==null && g.lobbyInfo=="Return to main menu to join","Join is refused during a solo load");
            accept();run(1);
            Assert(g.missedPeer==hostId,"Steam join during a solo load is remembered");
            g.player=new Player{extra=g.bag};g.Select();Entered();run(40);
            Assert(g.wire!=null && g.wire.Host && !g.guestLock && g.MissedNotice(Time.unscaledTime)!=null,"solo world opens normally and shows the notice");
            Assert(g.KeepsOpen && g.partnerId==hostId && !g.wire.Paired,"loading a save from the co-op page hosts it without a menu action");
            g.Guarded(0x77);g.Select();SteamUser.current=guestId;Leaving();g.player=null;g.hostClosed=false;run(60);
            Assert(g.wire==null,"cancelled request stays cancelled");
            begin();run(1);accept();Assert(g.invites.Missed,"Steam join arrives during a solo load");
            g.Guarded(0x77);g.Select();EndFastLoad();run(60);
            Assert(g.wire==null && g.missedPeer==0,"F8 in the same moment as a Steam join cancels it");
            // Only a dialogue was opened and closed.
            g.soloChosen=true;g.Guarded(0x76);run(5);
            Assert(g.wire==null,"a press in the same moment as a solo action is dropped");
            g.Guarded(0x76);run(18);
            Assert(g.GuestSaveReady && !g.loadingGuest,"world waits until the menu is stable");
            g.Guarded(0x76);Assert(!g.loadingGuest,"manual confirmation waits as well");
            run(20);
            Assert(g.loadingGuest && g.guestLock,"a Join press after closing a dialogue still loads by itself");
            g.Select();SteamUser.current=guestId;g.Disconnect();Entered();Leaving();
            g.guestLock=false;g.cancelledLoad=null;run(60); // A restarted game.
            // The transfer is running when the player loads a solo save.
            g.Guarded(0x76);
            for(int i=0;i<40 && (g.checkpoint==null || g.checkpoint.Offset==0);i++)run(1);
            g.soloChosen=true;begin();run(60);
            Assert(g.GuestSaveReady && !g.loadingGuest && !g.guestLock,"finished transfer never loads over a solo load");
            g.Guarded(0x76);g.Select();
            Assert(!g.loadingGuest && RouteSlot("save0",ref slot),"solo load keeps reading the guest's own save");
            g.Select();EndFastLoad();run(1);g.Guarded(0x76);
            Assert(g.loadingGuest,"back at the main menu the world can be confirmed by hand");
            g.Select();BeginFastLoad();
            Assert(!g.soloLoading,"the guest's own load is not mistaken for a solo load");
            g.Select();SteamUser.current=guestId;g.Disconnect();Entered();Leaving();run(60);
            g.actionPeer=3;g.actionQueued="join";g.joinClicked=true;run(1);
            Assert(g.wire==null && g.lobbyInfo=="Check Steam partner · try again","Join row for an earlier partner is refused");
        }finally{
            foreach(var p in new[]{h,g}){
                p.Select();p.Disconnect();if(p.invites!=null)p.invites.Dispose();
            }
            if(Directory.Exists(path))Directory.Delete(path,true);
        }
    }
    public static void RunFlow(){
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        var h=new Plugin(true);var g=new Plugin(false);
        try{
            var menu=MenuStub();
            SteamMatchmaking.owner=hostId;
            h.SetupFlow(Path.Combine(path,"host"),menu);g.SetupFlow(Path.Combine(path,"guest"),menu);
            Action step=()=>{Time.unscaledTime+=.1f;h.Frame();g.Frame();};
            Assert(h.atPause && g.atMenu && h.wire==null && g.wire==null && SteamFriends.connect=="","solo load and guest main menu leave Steam hosting off");
            h.actionPeer=guestId;h.actionQueued="hostpicker";
            var file=Path.Combine(h.root,"ChopPartner.txt");
            File.WriteAllText(file,"3");step();
            Assert(h.steam==null && SteamFriends.connect=="","changed partner between click and dispatch cancels hosting");
            File.WriteAllText(file,guestId.ToString());step();
            h.actionPeer=h.invites.Id;h.actionQueued="hostpicker";step();
            Assert(h.wire.Host && SteamMatchmaking.capacity==2 && SteamFriends.connect=="+ct_join "+hostId,"pause command starts two-seat friends lobby and host presence");
            CallResult<LobbyCreated_t>.handler(new LobbyCreated_t{m_ulSteamIDLobby=88,m_eResult=1},false);
            step();
            Assert(SteamMatchmaking.joinable && SteamFriends.dialogRoom==88 && h.invites.Ready,"host passes created Steam room to picker on next tick");
            var invitation=new GameLobbyJoinRequested_t{m_steamIDFriend=new CSteamID(hostId),m_steamIDLobby=new CSteamID(88)};
            Callback<GameLobbyJoinRequested_t>.handler(invitation);
            var late=CallResult<LobbyEnter_t>.handler;
            g.Frame(0x77);
            Assert(!g.invites.Joining && g.steam==null,"F8 cancels pending Steam admission before a world exists");
            late(new LobbyEnter_t{m_ulSteamIDLobby=88,m_EChatRoomEnterResponse=1},false);step();
            Assert(g.steam==null && SteamMatchmaking.left==88,"late admission after cancel leaves the stale room");
            Callback<GameLobbyJoinRequested_t>.handler(invitation);
            var marker=SteamMatchmaking.protocol;SteamMatchmaking.protocol="";
            SteamMatchmaking.other=guestId;
            CallResult<LobbyEnter_t>.handler(new LobbyEnter_t{m_ulSteamIDLobby=88,m_EChatRoomEnterResponse=1},false);
            step();Assert(g.steam==null && g.invites.Joining,"guest waits for room data before opening world channel");
            SteamMatchmaking.protocol=marker;
            for(int i=0;g.joinConsent==null && i<40;i++)step();
            Assert(g.joinConsent!=null && !g.GuestSaveReady,"accepting in Steam counts as the guest's Join click");
            // Withdraw the click. From here the world must wait for a confirmation.
            g.offMenu=true;for(int i=0;i<6;i++)step();g.offMenu=false;
            for(int i=0;i<40;i++)step();
            Assert(g.openLobby && !g.hidden && g.GuestSaveReady && !g.guestLock && !g.Playing,"accepted lobby opens native flow and stages save without loading it");
            Assert(!SteamMatchmaking.joinable && SteamFriends.connect=="" && SteamFriends.room=="" && !h.invites.Ready,"paired host withdraws Steam advertising before guest consent");
            g.Frame(0x76);
            string slot=null;
            Assert(g.loadingGuest && g.guestLock && !RouteSlot("save0",ref slot) && new FileInfo(slot).Length==550123,"explicit F7 invokes the load button and routes guest to staged save");
            g.player=new Player{extra=g.bag};Entered();
            h.wallet.ChangeAmount(3,70,false);h.bag.inventory.ChangeAmount(44,6,false);
            for(int i=0;i<30;i++)step();
            Assert(h.Playing && g.Playing && g.receivedState && g.wallet.TotalAmount==70 && g.bag.inventory.TotalAmount==0 && h.bag.inventory.TotalAmount==6,"lobby to live world preserves shared money and personal bags");
            Assert(h.peerStory && g.peerStory,"current host and guest agree on story support after loading");
            g.Frame(0x77);h.Frame(0x77);
            Assert(!h.peerStory && !g.peerStory,"story negotiation never survives a disconnect");
            Assert(g.wire==null && h.wire==null && !File.Exists(slot) && g.guestLock,"disconnect removes staged save while protecting the guest slot");
        }finally{
            foreach(var p in new[]{h,g}){
                p.Select();p.Disconnect();if(p.invites!=null)p.invites.Dispose();
            }
            if(Directory.Exists(path))Directory.Delete(path,true);
        }
    }
}
