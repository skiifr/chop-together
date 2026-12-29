using System;
using System.IO;
using System.Collections.Generic;
using BepInEx;

// Any Steam friend can ask to join. The host answers once per friend. A world
// session is still opened for one approved friend at a time.
public partial class Plugin {
    SteamDoor door;
    FriendBook book;
    // The world is open, but no approved friend is chosen yet. No world
    // session exists, so nothing can be sent to anyone.
    bool doorOnly;
    ulong asking;
    string askingName="";
    float askedAt,switchAfter,greetUntil;
    readonly Dictionary<ulong,float> later=new Dictionary<ulong,float>(),stillOpen=new Dictionary<ulong,float>();
    int strangerChecks;
    // A friend's world picked in Steam, waiting for the next safe moment.
    ulong wanted,wantedRoom,missedFrom,missedRoom;
    string missedName="";
    FriendBook Book {get{LoadBook();return book;}}
    void LoadBook(){
        if(book!=null)return;
        // One reading of the account decides whose answers count and who hosts.
        if(myId=="")myId=new Steam(0).Me;
        book=new FriendBook(Path.Combine(Paths.GameRootPath,"ChopFriends.txt"),ulong.Parse(myId));
    }
    partial void EarlierGuests(List<ulong> ids){ids.AddRange(Book.Seen);ids.Add(Configured());}
    bool HostIdle {get{return KeepsOpen && !Playing && (steam==null?doorOnly:wire!=null && wire.Host && !wire.Paired);}}
    // Chooses who the next session is for. Throws unless they are a Steam friend.
    void PickFriend(ulong id){
        new Steam(id);
        if(Configured()!=id){
            Book.Saw(Configured());
            File.WriteAllText(PartnerFile,id.ToString());
        }
        refreshFriend=0;
        RefreshLobby();
        if(invites==null || invites.Id!=id)throw new InvalidOperationException("Steam friend not ready");
    }
    // Nobody has joined yet, so the waiting session can be replaced.
    void OpenFor(ulong id,float now){
        if(steam!=null)Disconnect();
        PickFriend(id);
        // A join remembered inside this world is about another friend.
        if(missedPeer!=0)missedFrom=id;
        doorOnly=hostClosed=false;openAt=now;switchAfter=now+6;greetUntil=now+10;
        Logger.LogInfo("Approved friend is joining · opening the world for them");
    }
    // A waiting host never speaks first. The friend may be hosting their own
    // world, where a greeting would look like a request to join it. Greeting
    // also accepts a Steam session, so it answers a request from that friend.
    partial void HoldGreeting(float now,ref bool silent){
#if !CT_HARNESS || CT_STEAM_LAB
        silent=door!=null && wire.Host && !wire.Paired && !wire.LegacyPeer && now>=greetUntil &&
            (wire.Remote==0 || now-lastWorld>10);
#endif
    }
    // An unfriended or blocked guest does not stay until they leave by themselves.
    void VisitCheck(){
        bool fine=door.IsFriend(partnerId) && (Playing?!Book.Blocked(partnerId):Book.Allowed(partnerId));
        // Ask twice before ending a visit, in case Steam is reconnecting.
        strangerChecks=fine?0:strangerChecks+1;
        if(fine || (Playing && strangerChecks<2))return;
        strangerChecks=0;
        // Disconnect also asks for the chosen friend to be looked up again.
        Disconnect();
        lobbyInfo="Visit ended · no longer an approved Steam friend";
    }
    void DoorTick(float now){
        if(door==null)return;
        door.Now=now;
        if(!HostIdle){
            if(!KeepsOpen){door.Clear();stillOpen.Clear();}
            // A second friend cannot enter now.
            if(!KeepsOpen || (wire!=null && wire.Paired))asking=0;
            return;
        }
        if(steam==null)door.Listen();
        else door.Knock(steam.TakeStranger());
        foreach(ulong id in door.Take())Knocked(id,now);
        // Whoever stopped asking has given up.
        if(asking!=0 && (now-askedAt>90 || door.World(asking)!=null))asking=0;
    }
    void Knocked(ulong id,float now){
        if(!HostIdle || Book.Blocked(id) || !door.IsFriend(id))return;
        if(steam!=null && id==partnerId){greetUntil=now+10;return;}
        // In early test builds a host also greets the friend chosen last. Someone with
        // an open world is not trying to join this one.
        // But Steam can show a world the friend has only just left, and it takes
        // long to repeat a request. Look again for a few seconds.
        if(door.World(id)!=null){
            float since;
            if(!stillOpen.TryGetValue(id,out since) || now-since>12)stillOpen[id]=since=now;
            if(now-since<6)door.Knock(id);
            return;
        }
        stillOpen.Remove(id);
        if(Book.Allowed(id)){
            // Two approved friends can ask together. Give the first one time to
            // enter. A command from the player also goes first.
            if(now<switchAfter || actionQueued!="")door.Knock(id);
            else OpenFor(id,now);
            return;
        }
        float until;
        if(later.TryGetValue(id,out until) && now<until)return;
        if(asking==0){
            asking=id;askingName=door.Name(id);
            Logger.LogInfo("A Steam friend asks to join · waiting for the host's answer");
        }
        if(asking==id)askedAt=now;
    }
    // The row pins the friend it showed. A late click never answers for another.
    void Answer(string command,ulong id,float now){
        if(id==0 || id!=asking)return;
        bool open=HostIdle;
        asking=0;
        if(command=="later"){later[id]=now+60;return;}
        Book.Set(id,command=="allow");
        if(command=="allow" && open)OpenFor(id,now);
    }
    string AskNotice(){return asking==0?null:askingName+" wants to join · pause to answer";}
    void WantFriend(ulong id,ulong room){wanted=id;wantedRoom=room;}
    void WantedTick(float now,bool allowJoin){
        if(wanted==0)return;
        bool busy=false;
        PeerClosing(ref busy);
        // Another join is still waiting at the menu. This click replaces it.
        bool waiting=wire!=null && !wire.Host && !inWorld && !player && !loadingGuest && !loaded;
        if(waiting && !wire.Paired && wanted!=partnerId && door.IsFriend(wanted)){
            ulong next=wanted,lobby=wantedRoom;
            Disconnect();
            wanted=next;wantedRoom=lobby;return;
        }
        if(allowJoin && busy)return;
        ulong id=wanted,room=wantedRoom;
        wanted=wantedRoom=0;
        if(!door.IsFriend(id)){lobbyInfo="You can only join Steam friends";return;}
        if(allowJoin){
            PickFriend(id);
            if(room!=0)invites.JoinRoom(room,now);
            else invites.Accepted=true;
        }else if(waiting && id!=partnerId)lobbyInfo="Cancel the current join first · F8";
        else if((inWorld || player || soloLoading) && (wire==null || !wire.Paired))Remember(id,door.Name(id),room,now);
    }
    void Remember(ulong id,string name,ulong room,float now){
        missedPeer=id;missedRoom=room;missedName=name;missedFrom=invites.Id;missedAt=now;missedSeen=0;
        Logger.LogInfo("Steam join accepted in a world · waiting for the main menu");
    }
    // Friends in a world, for the main menu.
    List<OpenWorld> openWorlds;
    float nextWorlds;
    void WorldsTick(float now){
        if(!atMenu || steam!=null || door==null || now<nextWorlds)return;
        nextWorlds=now+4;
        openWorlds=door.Worlds();
    }
    // Both versions must match, so say who has to update before trying. Null
    // when they match or Steam does not know yet.
    string VersionProblem(ulong id){
        var world=door==null?null:door.World(id);
        return world==null?null:PeerProfile.Gap(world.Name,world.Version);
    }
}
