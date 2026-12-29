using System;
using System.IO;
using UnityEngine;
using BepInEx;
using Object=UnityEngine.Object;

public partial class Plugin {
    Wire confirmationWire;
    float confirmGuestAfter;
    bool GuestSaveReady {
        get{return wire!=null && !wire.Host && wire.Paired && !Playing && !loadingGuest && !loaded &&
            checkpoint!=null && checkpoint.Done;}
    }
    // Both F7 and the in-menu confirmation use the same gate. A late click
    // or key from an earlier session must never load the new checkpoint.
    bool GuestCanConfirm(float now){
        if(!GuestSaveReady){confirmationWire=null;return false;}
        if(!ReferenceEquals(confirmationWire,wire)){
            confirmationWire=wire;
            confirmGuestAfter=now+.75f;
        }
        return now>=confirmGuestAfter && !SoloBusy(now);
    }
    // New Game or Load was used on the main menu. It may start a solo load, or
    // only open a dialogue. Nothing loads the host's world until that is clear.
    float soloUntil;
    bool SoloBusy(float now){return soloChosen || soloLoading || now<soloUntil;}
    void SoloTick(float now){
        if(soloChosen){
            soloChosen=false;soloUntil=now+3;
            missedPeer=wanted=0;joinConsent=null;
            if(actionQueued=="join" || actionQueued=="friend" || actionQueued=="load"){actionQueued="";actionPeer=0;joinClicked=false;}
            if(steam==null && invites!=null && (invites.Joining || invites.Accepted))invites.Stop();
        }
        if(inWorld || now>=soloUntil)soloUntil=0;
        else if(!atMenu)soloUntil=now+3;
    }
    // Set only by the guest's own Join button or key, next to the command.
    bool joinClicked;
    Invites invites;
    ulong actionPeer;
    bool roomWasReady,wasPaired;
    // A loaded world stays open to Steam friends without a Host click.
    // Stopping by hand keeps it closed until the next load or manual host.
    bool hostClosed;
    float openAt,nextPartnerCheck;
    partial void PeerClosing(ref bool busy);
    partial void MissingHooks(ref bool missing);
    // Covers the settle delay, retries and draining as well as an open session.
    bool KeepsOpen {get{return inWorld && !guestLock && !hostClosed && invites!=null;}}
    // The world can wait for hours. Check the chosen friend, the host's approval
    // and the friendship again before a save is written or sent.
    partial void VerifyPartner(){
#if !CT_HARNESS || CT_STEAM_LAB
        if(Configured()!=partnerId || !Book.Allowed(partnerId))throw new InvalidOperationException("Steam partner changed");
        if(myId!="" && new Steam(partnerId).Me!=myId)throw new InvalidOperationException("Steam account changed");
#endif
    }
    bool AutoHost(float now){
        if(steam!=null || !KeepsOpen)doorOnly=false;
        if(!inWorld){hostClosed=false;openAt=0;return false;}
        if(steam!=null){openAt=0;return false;}
        if(!player || !KeepsOpen)return false;
        bool busy=false;
        PeerClosing(ref busy);
        if(busy)return false;
        if(openAt==0)openAt=now+2;
        if(now<openAt)return false;
        doorOnly=!Book.Allowed(invites.Id);
        if(doorOnly)return false;
        openAt=now+10; // Retry quietly if Steam refuses this attempt.
        return true;
    }
    void HostFailed(Exception ex,float now){
        // A guest leaving is routine. Give an incompatible or faulty session
        // longer, so a guest that keeps knocking cannot churn Steam lobbies.
        openAt=now+(ex is TimeoutException || ex.Message=="Partner disconnected"?2:30);
    }
    // A Steam join accepted inside a world. The guest leaves that world in
    // their own time, then the join continues at the main menu.
    ulong missedPeer;
    float missedAt,missedSeen;
    const float MissedJoinLife=120;
    string MissedJoin(float now,float span){
        return missedPeer!=0 && invites!=null && now-missedAt<span?
            "Return to the main menu to join "+(missedPeer==invites.Id?invites.Name:missedName):null;
    }
    // Paused players do not see the screen notice, so its time starts later.
    string MissedNotice(float now){
        string line=MissedJoin(now,MissedJoinLife);
        if(line==null)return null;
        if(missedSeen==0)missedSeen=now;
        return now-missedSeen<15?line:null;
    }
    void ResumeJoin(float now,bool allowJoin){
        bool paired=wire!=null && wire.Paired;
        if(invites.Missed){
            invites.Missed=false;
            if((inWorld || player || soloLoading) && !paired)Remember(invites.Id,invites.Name,invites.MissedRoom,now);
        }
        if(missedPeer==0)return;
        // Choosing someone else in the meantime drops the request.
        if((missedPeer!=invites.Id && missedFrom!=invites.Id) || paired || now-missedAt>=MissedJoinLife){missedPeer=0;return;}
        bool busy=false;
        PeerClosing(ref busy);
        if(!allowJoin || !atMenu || busy || actionQueued!="" || invites.Joining)return;
        ulong id=missedPeer;missedPeer=0;
        if(id!=invites.Id)PickFriend(id);
        // The room was only believed so far. Joining it checks its real owner.
        if(missedRoom!=0)invites.JoinRoom(missedRoom,now,true);
        else invites.Accepted=true;
    }
    // All commands share the same partner and menu checks. The peer on
    // the button is pinned until the command runs, even across a load.
    void ResetLobby(){
        if(invites!=null)invites.Stop();
        actionPeer=0;actionQueued=lobbyInfo="";joinClicked=false;
        openLobby=liveFriend=roomWasReady=wasPaired=false;
        inviteCooldown=refreshFriend=0;
    }
    bool SamePeer(ulong expected){
        return invites!=null && expected!=0 && expected==invites.Id && expected==Configured();
    }
    void CheckPartner(){
        lobbyInfo="Check Steam partner · try again";
        refreshFriend=0;
    }
    // Pressing F6/F7 and clicking the menu both use LobbyTick. F8 also
    // cancels a pending Steam admission.
    // A Join from this same moment has not reached LobbyTick yet.
    void SessionKeys(float now){
        bool stop=Press(0x77,ref f8);
        bool host=Press(0x75,ref f6),join=Press(0x76,ref f7);
        bool confirm=GuestCanConfirm(now);
        if(stop){
            if(steam!=null || KeepsOpen || missedPeer!=0 || wanted!=0 || actionQueued=="join" || actionQueued=="friend" ||
               (invites!=null && (invites.Joining || invites.Accepted || invites.Missed)))actionQueued="stop";
            return;
        }
        if(actionQueued!="")return;
        if(steam==null && host && !guestLock && inWorld && player)actionQueued="host";
        else if(steam==null && join && atMenu && !inWorld && !player){actionQueued="join";joinClicked=true;}
        else if(join && confirm)actionQueued="load";
        if(actionQueued!="")actionPeer=invites==null?0:invites.Id;
    }
    Type pauseMenu;
    bool atMenu,atPause,liveFriend;
    float scanMenu,refreshFriend,inviteCooldown;
    string lobbyInfo="",actionQueued="",myId="";
    string BagFile {get{return Path.Combine(Paths.GameRootPath,"ChopBags.txt");}}
    string PartnerFile {get{return Path.Combine(Paths.GameRootPath,"ChopPartner.txt");}}
    ulong Configured(){
        ulong id;
        return File.Exists(PartnerFile) && ulong.TryParse(File.ReadAllText(PartnerFile).Trim(),out id)?id:0;
    }
    void RefreshLobby(){
        if(!(bool)initialized.Invoke(null,null)){
            lobbyInfo="Steam is initializing · launch via Steam";
            return;
        }
        if(door==null)door=new SteamDoor();
        // Read once at startup, before a join or an edit changes the chosen friend.
        LoadBook();
        ulong id=steam==null?Configured():partnerId;
        // Someone who is no longer a friend. Friends can still join and be joined.
        if(steam==null && !door.IsFriend(id))id=0;
        // Steam may know the friend a moment after it started the game with a
        // join. Finish that join before moving on to the friend chosen last.
        bool starting=invites!=null && invites.Id==0 && (invites.Joining || invites.Accepted);
        if(invites!=null && id!=invites.Id && steam==null && !starting){invites.Dispose();invites=null;liveFriend=false;}
        if(myId=="")myId=new Steam(0).Me;
        if(invites==null){
            var verified=new Steam(id);
            invites=new Invites(id,verified.Me){
                Version=PeerProfile.ModVersion,Other=WantFriend,Owner=door.Owner,
                Welcome=peer=>!Book.Blocked(peer) && door.IsFriend(peer)};
            lobbyInfo="";
            try{
                invites.Listen();
                Logger.LogInfo("Steam invitations ready");
            }catch(Exception e){Logger.LogWarning(e);lobbyInfo="Steam callbacks unavailable · use Join";}
        }
        if(atMenu)liveFriend=invites.Online();
    }
    void InviteNow(float now,string command){
        if(invites==null || !(doorOnly && steam==null) &&
           (wire==null || !wire.Host || wire.Paired || Playing || invites.Id!=partnerId))return;
        if(command=="picker" || command=="hostpicker")invites.OpenPicker();
        else{
            if(now<inviteCooldown)return;
            inviteCooldown=now+2;
            if(command=="direct")invites.SendDirect();
            else invites.Invite();
        }
        Logger.LogInfo("Steam invitations · "+Unnamed(invites.Info));
    }
    // Names stay on the screen and out of the log.
    string Unnamed(string text){return string.IsNullOrEmpty(invites.Name)?text:text.Replace(invites.Name,"friend");}
    void LobbyTick(float now){
        if(!compatible)return;
        bool automatic=false;
        try{
            bool managerReady=false;
            if(now>=scanMenu){
                scanMenu=now+.45f;
                atMenu=!inWorld && Object.FindObjectOfType(menuType);
                atPause=inWorld && player && Object.FindObjectOfType(pauseMenu);
                // Register for invites during startup as soon as the game creates
                // its own manager. Calling Initialized earlier creates one.
                if(!atMenu && !inWorld && invites==null && myId=="" && initialized!=null)
                    managerReady=Object.FindObjectOfType(initialized.DeclaringType);
            }
            if((managerReady || atMenu || atPause || wire!=null || KeepsOpen || (invites==null && inWorld)) && now>=refreshFriend){
                refreshFriend=now+(myId==""?.5f:4f);
                try{RefreshLobby();}catch(Exception e){lobbyInfo="Steam friends unavailable · retrying";Logger.LogWarning(e.GetBaseException().Message);}
            }
            SoloTick(now);
            bool allowJoin=!inWorld && !player && steam==null && !soloLoading;
            if(invites!=null){
                invites.CanJoin=allowJoin;
                if(actionQueued!="stop")WantedTick(now,allowJoin);
                ResumeJoin(now,allowJoin);
                if(invites.Joining && allowJoin && atMenu && page!=MenuPage.Lobby)openLobby=true;
            }
            if(invites!=null && invites.Accepted && allowJoin && atMenu && actionQueued=="" && !SoloBusy(now)){
                invites.Accepted=false;
                // Steam reports only what the guest clicked: Join Game, an
                // accepted invite, or a game started that way. An invite that
                // just arrives never gets here.
                actionPeer=invites.Id;actionQueued="join";joinClicked=true;
                Logger.LogInfo("Steam invitation accepted · verifying partner");
            }
            // Withdraw an idle world soon after the player picks someone else or
            // takes an approval back.
            if(now>=nextPartnerCheck){
                nextPartnerCheck=now+4;
                if(wire!=null && wire.Host && !wire.Paired && (Configured()!=partnerId || !Book.Allowed(partnerId))){
                    bool other=Configured()!=partnerId;
                    Disconnect();
                    if(other)CheckPartner();
                }else if(door!=null && wire!=null && wire.Host && wire.Paired)VisitCheck();
            }
            DoorTick(now);
            WorldsTick(now);
            var command=actionQueued;actionQueued="";
            bool clicked=joinClicked && command=="join";joinClicked=false;
            ulong expected=actionPeer;actionPeer=0;
            if(command=="allow" || command=="block" || command=="later"){
                Answer(command,expected,now);command="";
            }
            if(command=="forget"){Book.Forget(expected);nextPartnerCheck=0;command="";}
            if(command=="friend" && atMenu){
                // A friend's row on the main menu.
                if(!allowJoin)lobbyInfo="Return to main menu to join";
                else{
                    PickFriend(expected);
                    command="join";clicked=true;
                }
            }
            bool hostClick=command=="host" || command=="both" || command=="hostpicker";
            if(hostClick && steam==null && inWorld && player && !guestLock && invites!=null && expected==invites.Id && !Book.Allowed(expected)){
                // Nobody is approved yet. Open the world and let friends ask.
                hostClosed=false;openAt=now;missedPeer=0;lobbyInfo="";
                hostClick=false;
            }
            if(AutoHost(now) && command==""){
                automatic=true;expected=invites.Id;command="host";
            }
            if(command=="stop"){missedPeer=wanted=asking=0;hostClosed=inWorld && !guestLock;Disconnect();return;}
            if(command=="load" && GuestCanConfirm(now) && expected==partnerId)LoadGuest();
            // Leaving the menu withdraws the Join click. The world then waits
            // for a manual confirmation, as it does without a click.
            if(!atMenu)joinConsent=null;
            if(joinConsent!=null && GuestSaveReady && !SoloBusy(now)){
                bool current=ReferenceEquals(joinConsent,wire) && Object.FindObjectOfType(menuType);
                joinConsent=null;
                if(current && SamePeer(partnerId))LoadGuest();
                else if(current)lobbyInfo="Partner changed · confirm to load";
            }
            if(steam==null && ((!guestLock && (automatic || hostClick)) || (atMenu && command=="join"))){
                lobbyInfo="";hostClosed=false;
                if(!automatic)missedPeer=0;
                if(!SamePeer(expected)){
                    if(invites!=null)invites.Stop();
                    CheckPartner();return;
                }
                if(command=="join"){
                    if(inWorld || player || soloLoading){
                        invites.Stop();lobbyInfo="Return to main menu to join";return;
                    }
                    string gap=VersionProblem(invites.Id);
                    if(gap!=null){
                        invites.Stop();lobbyInfo=gap;openLobby=true;hidden=false;return;
                    }
                    if(invites.Joining)invites.Stop();
                    openLobby=true;hidden=false;
                }else if(!inWorld || !player){
                    lobbyInfo="Load a world before hosting";return;
                }
                BeginWorld(command!="join");
                if(steam==null){invites.Stop();lobbyInfo=status;if(!automatic){openLobby=true;hidden=false;}}
                else{
                    if(clicked)joinConsent=wire;
                    Logger.LogInfo(command=="join"?"Steam guest · requesting host world":"Steam host · opening session");
                }
            }
            if(invites!=null){
                bool hosting=wire!=null && wire.Host;
                if(!atPause || page!=MenuPage.Lobby || hidden)invites.CancelPicker();
                bool ready=roomWasReady;
                string previousInfo=invites.Info;
                bool paired=wire!=null && wire.Paired;
                if(paired && !wasPaired)Logger.LogInfo("Steam peer connected · world handshake complete");
                wasPaired=paired;
                bool ask=doorOnly && steam==null;
                invites.Tick(now,hosting || ask,(hosting && !paired && !Playing) || ask,allowJoin && steam==null);
                if(!ready && invites.Ready)Logger.LogInfo("Steam lobby open for friends");
                if(previousInfo!=invites.Info && previousInfo=="Opening Steam invite window" && !string.IsNullOrEmpty(invites.Info))
                    Logger.LogInfo("Steam invitations · "+Unnamed(invites.Info));
                roomWasReady=invites.Ready;
                string error=invites.TakeError();
                if(error!=null)Logger.LogWarning("Steam lobby: "+error);
                if((ask && expected==invites.Id || hosting && !paired && !Playing && expected==partnerId) && (command=="invite" || command=="both" || command=="picker" || command=="direct" || command=="hostpicker"))
                    InviteNow(now,command);
            }
        }catch(Exception e){
            bool wasHidden=hidden;
            if(steam!=null && (wire==null || (guestLock && !loaded)))Fail(e);
            else lobbyInfo=e is CompatibilityException?e.Message:"Steam action failed. See LogOutput.log";
            // Do not take over the pause menu for a background attempt. Steam
            // metadata can be briefly unavailable, so keep retrying slowly.
            if(automatic){
                openLobby=false;hidden=wasHidden;openAt=now+30;
                // Hooks are installed once at startup and cannot recover.
                bool missing=false;
                MissingHooks(ref missing);
                if(missing)hostClosed=true;
            }
            else{openLobby=true;hidden=false;}
            Logger.LogWarning(e.GetBaseException().Message);
        }
    }
}
