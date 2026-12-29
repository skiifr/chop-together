using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using Object=UnityEngine.Object;

public partial class Plugin {
    enum MenuPage { Game, Lobby, Friends, Display, Trade, Details }
    sealed class NativeChoice {
        internal GameObject go;
        internal Component button,label,graphic;
        internal Action action;
        string title;
        ulong peer;
        float changed=-1;
        // Shared pointer history, sampled once per frame while a menu is open.
        static float now,down=-1,up=-1;
        static int idle=9;
        static bool holding;
        internal static void Track(bool held,float time){
            now=time;
            if(held){
                if(!holding)down=time;
                up=time;idle=0;
            }else if(idle<9)idle++;
            holding=held;
        }
        // A progress figure alone is the same choice. Another friend is not,
        // even under the same label.
        internal void Assign(string label,Action next,ulong friend){
            string plain=System.Text.RegularExpressions.Regex.Replace(label,"[0-9]+%$","%");
            if(title!=plain || peer!=friend || (action==null)!=(next==null) || (next!=null && action.Method!=next.Method))changed=now;
            title=plain;peer=friend;action=next;
        }
        // Rows are reused, so Back can become Quit Game under the pointer.
        // Unity clicks on release. Ignore one whose press began before the
        // change. A controller acts on press, so allow time to see the change.
        bool Stale {get{return now-changed<.25f || (down<=changed && up>=changed && idle<3);}}
        internal void Click(){var a=action;if(a!=null && !Stale)a();}
    }
    readonly List<NativeChoice> entries=new List<NativeChoice>();
    readonly List<GameObject> suspended=new List<GameObject>();
    Component menuOwner,options;
    RectTransform column;
    bool flowLayout,openLobby,menuWarned;
    float menuRefresh,slotHeight,columnTop;
    bool splitOptions,f4,menuLogged;
    Vector2 originalSize,originalPosition;
    int usedRows;
    MenuPage page;
    static bool Inherits(Type t,string name){
        for(;t!=null;t=t.BaseType)if(t.FullName==name)return true;
        return false;
    }
    // Unity UI and TextMeshPro come from the installed game. Keep the original
    // game objects, persistent click events and localization bindings untouched.
    static Component TextOf(GameObject go){
        foreach(var c in go.GetComponentsInChildren<Component>(true)){
            if(c && Inherits(c.GetType(),"TMPro.TMP_Text"))return c;
        }
        foreach(var c in go.GetComponentsInChildren<Component>(true))
            if(c && Inherits(c.GetType(),"UnityEngine.UI.Text"))return c;
        throw new InvalidOperationException("Native button label missing");
    }
    static void PrepareText(Component text){
        foreach(var c in text.gameObject.GetComponentsInChildren<Component>(true))
            if(c && c.GetType().FullName=="UI.Helpers.UIFetchLoca")((Behaviour)c).enabled=false;
        if(Inherits(text.GetType(),"UnityEngine.UI.Text")){
            Set(text,"supportRichText",false);Set(text,"resizeTextForBestFit",true);
            return;
        }
        Set(text,"richText",false);
        Set(text,"enableAutoSizing",true);
        Set(text,"fontSizeMin",11f);
    }
    // A text-only Button may have no background Image. Unity's raycaster
    // must hit the label for the EventSystem to dispatch to its parent.
    static void SetHitTarget(object graphic,bool value){
        if((bool)Prop(graphic,"raycastTarget")!=value)Set(graphic,"raycastTarget",value);
    }
    static void RowInput(object button,object label,object graphic,bool active){
        if(!(bool)Prop(button,"enabled"))Set(button,"enabled",true);
        if((bool)Prop(button,"interactable")!=active)Set(button,"interactable",active);
        SetHitTarget(label,active);
        if(graphic!=null && !ReferenceEquals(graphic,label))SetHitTarget(graphic,active);
    }
    void RestoreSlot(){
        if(splitOptions && options){
            var t=(RectTransform)options.transform;
            t.sizeDelta=originalSize;t.anchoredPosition=originalPosition;
        }
        splitOptions=false;
    }
    void RestoreGame(){
        RestoreSlot();
        foreach(var go in suspended)if(go)go.SetActive(true);
        suspended.Clear();
    }
    void ClearMenu(){
        RestoreTrade();ReleaseGuestGuard();
        foreach(var row in entries){
            row.action=null;
            if(row.go){row.go.SetActive(false);Object.Destroy(row.go);}
        }
        entries.Clear();RestoreGame();page=MenuPage.Game;
        menuOwner=options=null;column=null;menuRefresh=0;confirmMergeUntil=0;
        shownWire=null;protectedIndex=-1;focusNext=false;
    }
    void HideRows(int start){
        for(int i=start;i<entries.Count;i++){
            entries[i].action=null;
            if(entries[i].go && entries[i].go.activeSelf)entries[i].go.SetActive(false);
        }
    }
    bool focusNext;
    int protectedIndex=-1;
    Wire shownWire;
    bool shownPaired;
    bool LockedMainMenu {get{return guestLock && atMenu;}}
    void Go(MenuPage to){
        if(LockedMainMenu && to==MenuPage.Game)to=MenuPage.Lobby;
        if(page!=to){
            if(page==MenuPage.Trade)RestoreTrade();
            HideRows(0);focusNext=true;
            if(to==MenuPage.Game)RestoreGame();
            page=to;confirmMergeUntil=0;
        }
        menuRefresh=0;
    }
    void QueueLobby(string command){
        actionQueued=command;joinClicked=command=="join";
        actionPeer=invites==null?0:invites.Id;
        if(command=="load")Go(MenuPage.Game);
        menuRefresh=0;
    }
    // Pin the friend the row shows. A click after a partner change must fail
    // the partner check instead of reaching someone else.
    void FriendChoice(string label,string command){
        ulong shown=invites==null?0:invites.Id;
        Choice(label,()=>{QueueLobby(command);actionPeer=shown;},shown);
    }
    void BindColumn(Component owner){
        menuOwner=owner;
        options=(Component)Field(owner,"options");
        var slot=(RectTransform)options.transform;
        column=(RectTransform)slot.parent;
        flowLayout=false;
        foreach(var c in column.gameObject.GetComponents<Component>()){
            if(!c || !(c is Behaviour) || !((Behaviour)c).enabled)continue;
            if(Inherits(c.GetType(),"UnityEngine.UI.LayoutGroup"))flowLayout=true;
        }
        float height=Mathf.Max(slot.rect.height,32f);
        float top=slot.localPosition.y,bottom=top;
        foreach(Transform tr in column){
            if(!tr.gameObject.activeSelf || !tr.gameObject.GetComponent(options.GetType()))continue;
            top=Mathf.Max(top,tr.localPosition.y);bottom=Mathf.Min(bottom,tr.localPosition.y);
        }
        slotHeight=height*1.08f;
        columnTop=top;
        // Fixed-position menus lack a layout group. Fit the submenu between
        // the native top/bottom rows, without changing their saved positions.
        if(top-bottom>height*2)slotHeight=Mathf.Min(slotHeight,(top-bottom+height)/6f);
        // Keep the fixed-position entry inside the visible Options row.
        // A second button outside this column can be clipped by its parent.
    }
    void SuspendGame(){
        RestoreSlot();
        if(suspended.Count!=0)return;
        foreach(Transform tr in column){
            if(!tr.gameObject.activeSelf || !tr.gameObject.GetComponent(options.GetType()))continue;
            if(entries.Exists(r=>r.go==tr.gameObject))continue;
            suspended.Add(tr.gameObject);
        }
        foreach(var go in suspended)go.SetActive(false);
    }
    NativeChoice CloneRow(){
        var row=new NativeChoice();
        row.go=Object.Instantiate(options.gameObject,column,false);
        entries.Add(row);
        row.go.name="Chop Together menu item";
        row.go.SetActive(false);
        row.button=row.go.GetComponent(options.GetType());
        var clicks=Activator.CreateInstance(Prop(row.button,"onClick").GetType());
        Set(row.button,"onClick",clicks);
        ((UnityEvent)clicks).AddListener(row.Click);
        foreach(var c in row.go.GetComponentsInChildren<Component>(true))
            if(c && c.GetType().FullName=="UI.Helpers.UIFetchLoca")((Behaviour)c).enabled=false;
        try{row.label=TextOf(row.go);}
        catch(InvalidOperationException){
            // Some button skins use only an icon. Reuse a native save-button
            // label in that case, without copying its click event.
            var source=TextOf(((Component)Field(menuOwner,"loadSave0")).gameObject);
            var text=Object.Instantiate(source.gameObject,row.go.transform,false);
            var box=(RectTransform)text.transform;
            box.anchorMin=Vector2.zero;box.anchorMax=Vector2.one;
            box.offsetMin=box.offsetMax=Vector2.zero;
            text.SetActive(true);row.label=TextOf(text);
        }
        PrepareText(row.label);
        var graphic=Prop(row.button,"targetGraphic") as Component;
        // Never change a graphic on the original Options button.
        if(graphic && (graphic.gameObject==row.go || graphic.transform.IsChildOf(row.go.transform)))
            row.graphic=graphic;
        // Cloning a button can also copy explicit links to vanilla controls.
        try{
            var nav=Prop(row.button,"navigation");
            var mode=Prop(nav,"mode").GetType();
            Set(nav,"mode",Enum.Parse(mode,"Automatic"));
            Set(row.button,"navigation",nav);
        }catch(Exception e){Logger.LogWarning("Keeping default navigation. "+e.GetBaseException().Message);}
        return row;
    }
    void Choice(string label,Action action,ulong friend=0){
        int i=usedRows++;
        var row=i<entries.Count?entries[i]:CloneRow();
        row.Assign(label,action,friend);
        if((string)Prop(row.label,"text")!=label)Set(row.label,"text",label);
        RowInput(row.button,row.label,row.graphic,action!=null);
        var rect=(RectTransform)row.go.transform;
        if(flowLayout){
            int index=rect.GetSiblingIndex();
            int slot=i;
            if(page==MenuPage.Game){
                int anchor=options.transform.GetSiblingIndex();
                // SetSiblingIndex first removes the moving control. A clone
                // before Options therefore shifts the reference left by one.
                slot=anchor+i+(index<anchor?0:1);
            }
            if(index!=slot)rect.SetSiblingIndex(slot);
        }else{
            var t=(RectTransform)options.transform;
            rect.localScale=t.localScale;
            if(page==MenuPage.Game){
                if(!splitOptions){
                    originalSize=t.sizeDelta;originalPosition=t.anchoredPosition;splitOptions=true;
                }
                float width=t.rect.width+originalSize.x-t.sizeDelta.x;
                int count=CanTrade?3:2;
                float part=width/count,buttonWidth=part*.96f;
                var size=originalSize;size.x-=width-buttonWidth;
                var start=originalPosition;start.x-=(width-buttonWidth)*t.pivot.x*t.localScale.x;
                t.sizeDelta=size;t.anchoredPosition=start;
                start.x+=(i+1)*part*t.localScale.x;
                rect.sizeDelta=size;rect.anchoredPosition=start;
            }else{
                rect.sizeDelta=t.sizeDelta;
                var p=t.localPosition;p.y=columnTop-slotHeight*i;
                rect.localPosition=p;
                if(t.rect.height>slotHeight*.95f)rect.localScale*=slotHeight*.95f/t.rect.height;
            }
        }
        if(!row.go.activeSelf)row.go.SetActive(true);
    }
    bool CanTrade {get{return atPause && Playing;}}
    string FriendName {get{return invites==null?"FRIEND":invites.Name;}}
    // One plain line per session state.
    string TransferStatus(float now){
        if(Playing)return wire.Host?"CONNECTED · "+FriendName:"CONNECTED · SAVING OFF";
        if(wire.Host && !wire.Paired)return "OPEN · FRIENDS CAN JOIN";
        if(loadingGuest || loaded)return "LOADING HOST WORLD";
        if(wire.Paired && !matched)return "CHECKING GAME, DLC AND MOD VERSIONS";
        // The host answers once per friend, and Steam does not tell a guest that
        // the question is on the other screen.
        if(!wire.Paired && now-lastProgress>6)return "WAITING FOR "+FriendName+" TO LET YOU IN";
        if(checkpoint==null || checkpoint.Length==0)
            return wire.Host?FriendName+" IS JOINING":"JOINING "+FriendName;
        int bytes=wire.Host?checkpoint.Confirmed:checkpoint.Offset;
        if(bytes==checkpoint.Length)return wire.Host?"WAITING FOR GUEST TO LOAD":"WORLD READY";
        return (wire.Host?"SENDING WORLD  ":"RECEIVING WORLD  ")+(100L*bytes/checkpoint.Length)+"%";
    }
    static string MenuLine(string line){
        if(string.IsNullOrEmpty(line))return "";
        line=line.Replace("\n"," ").Replace("\r"," ");
        return line.Length>96?line.Substring(0,95)+"…":line;
    }
    string lastNotice;
    float noticeUntil;
    string CoopTitle(){
        if(guestLock && !Playing && !loadingGuest)return "SAVING OFF · RESTART";
        if(asking!=0 && atPause)return "CO-OP · "+askingName+" WANTS TO JOIN";
        if(wire!=null && !Playing){
            if(wire.Host){
                if(!wire.Paired)return "CO-OP · OPEN";
                if(!matched || checkpoint==null || checkpoint.Length==0)return "CO-OP · JOINING";
                return checkpoint.Confirmed==checkpoint.Length?"CO-OP · LOADING":
                    "CO-OP · SENDING "+(100L*checkpoint.Confirmed/checkpoint.Length)+"%";
            }
            if(atMenu && loadingGuest)return "CO-OP · LOADING";
            if(atMenu)return GuestSaveReady?"CO-OP · WORLD READY":"CO-OP · JOINING";
        }
        if(Playing)return "CO-OP · CONNECTED";
        return atMenu && steam==null && ((liveFriend && invites!=null) || OpenCount>0)?"CO-OP · JOIN":"CO-OP";
    }
    int OpenCount {get{return openWorlds==null?0:openWorlds.Count;}}
    ulong shownAsk;
    int friendPage;
    // Pins the friend on the row, who need not be the chosen one.
    void PersonChoice(string label,string command,ulong id){
        Choice(label,()=>{QueueLobby(command);joinClicked=command=="friend";actionPeer=id;},id);
    }
    // Up to three rows. A longer list turns its last row into a page button.
    void PagedRows(int count,Action<int> row){
        if(count<=3){for(int i=0;i<count;i++)row(i);friendPage=0;return;}
        int pages=(count+1)/2;
        friendPage%=pages;
        for(int i=friendPage*2;i<Math.Min(count,friendPage*2+2);i++)row(i);
        Choice("MORE FRIENDS  "+(friendPage+1)+"/"+pages,()=>{friendPage++;menuRefresh=0;});
    }
    void FriendRows(){
        PagedRows(OpenCount,i=>{
            var world=openWorlds[i];
            string gap=PeerProfile.Gap(world.Name,world.Version);
            if(gap==null)PersonChoice("JOIN  "+world.Name,"friend",world.Id);
            else Choice(MenuLine(gap),null,world.Id);
        });
    }
    void AskChoices(){
        if(shownAsk!=asking){shownAsk=asking;focusNext=true;}
        Choice(askingName+" WANTS TO JOIN YOUR WORLD",null);
        // Never the first focus, so a stray button press lets nobody in.
        protectedIndex=usedRows;
        PersonChoice("LET THEM JOIN","allow",asking);
        PersonChoice("NOT NOW","later",asking);
        PersonChoice("BLOCK","block",asking);
        Choice("BACK",()=>Go(MenuPage.Game));
    }
    void FriendsPage(){
        var known=door==null || book==null?new List<ulong>():book.All();
        Choice("CHOP TOGETHER  "+PeerProfile.ModVersion,null);
        if(known.Count==0)Choice("FRIENDS YOU LET IN APPEAR HERE",null);
        // Forgetting only means the question comes back.
        PagedRows(known.Count,i=>{
            ulong id=known[i];
            PersonChoice("FORGET  "+door.Name(id)+(book.Allowed(id)?"  ·  ALLOWED":"  ·  BLOCKED"),"forget",id);
        });
        Choice("BACK",()=>Go(MenuPage.Lobby));
    }
    void LobbyChoices(float now){
        if(broken || !compatible){
            Choice("CHOP TOGETHER  "+PeerProfile.ModVersion,null);
            Choice(broken?"STARTUP FAILED · "+startupStage:"UNSUPPORTED GAME BUILD",null);
            Choice(broken?"SEE BEPINEX / LOGOUTPUT.LOG":"CHECK FOR A NEWER CHOP TOGETHER",null);
            Choice("BACK",()=>Go(MenuPage.Game));return;
        }
        if(LockedMainMenu)Choice("SAVING OFF · RESTART TO PLAY SOLO OR HOST",null);
        string notice=MissedJoin(now,MissedJoinLife);
        if(notice==null)notice=!string.IsNullOrEmpty(lobbyInfo)?lobbyInfo:invites!=null?invites.Info:null;
        bool paired=wire!=null && wire.Paired;
        if(!ReferenceEquals(shownWire,wire) || shownPaired!=paired){
            shownWire=wire;shownPaired=paired;focusNext=true;
        }
        if(asking!=0 && atPause){AskChoices();return;}
        shownAsk=0;
        if(steam!=null || doorOnly){
            if(doorOnly || (wire!=null && wire.Host && !Playing && !paired)){
                if(invites!=null){
                    // Show news briefly. The state is what the host looks for.
                    if(notice!=lastNotice){lastNotice=notice;noticeUntil=now+7;}
                    bool news=!string.IsNullOrEmpty(notice) && now<noticeUntil &&
                        notice!="Opening Steam lobby" && notice!="Steam lobby open";
                    Choice(MenuLine(MissedJoin(now,MissedJoinLife)??(news?notice:doorOnly?"OPEN · FRIENDS CAN JOIN":TransferStatus(now))),null);
                    FriendChoice("STEAM INVITE WINDOW","picker");
                    if(invites.Id!=0)FriendChoice("DIRECT INVITE · "+invites.Name,"direct");
                }else Choice("CHECKING STEAM",null);
            }else if(wire!=null && !Playing){
                Choice(TransferStatus(now),null);
                if(!wire.Host && !loadingGuest && !loaded){
                    // Keep this slot stable and unselected throughout transfer.
                    var session=wire;
                    Action confirm=null;
                    if(GuestCanConfirm(now))confirm=()=>{
                        if(ReferenceEquals(session,wire) && GuestSaveReady)QueueLobby("load");
                    };
                    protectedIndex=usedRows;
                    if(joinConsent!=null)Choice("LOADS WHEN READY",null);
                    else Choice("LOAD TRUSTED HOST SAVE",confirm);
                }
            }else Choice(Playing?TransferStatus(now):MenuLine(status),null);
            if((Playing || paired) && !string.IsNullOrEmpty(lobbyInfo) && usedRows<=2)
                Choice(MenuLine(lobbyInfo),null);
            Choice("SESSION DETAILS",()=>Go(MenuPage.Details));
            Choice(wire!=null && !wire.Host && !Playing && !loadingGuest && !loaded?"CANCEL JOIN":"DISCONNECT",()=>QueueLobby("stop"));
        }else if(atMenu && invites!=null && invites.Joining){
            Choice("JOINING "+FriendName,null);
            Choice("CANCEL",()=>QueueLobby("stop"));
        }else if(guestLock){
            if(!string.IsNullOrEmpty(notice))Choice(MenuLine(notice),null);
            if(atMenu)FriendChoice("REJOIN PARTNER","join");
            else Choice("RESTART TO PLAY SOLO OR HOST",null);
        }else{
            if(invites!=null){
                // A loaded world opens by itself, so the main menu only joins.
                if(atMenu){
                    FriendRows();
                    // Steam can be slow to show a friend's world. Keep a way to
                    // try the last one.
                    if(OpenCount==0){
                        if(invites.Id==0)Choice("NO FRIEND IS IN A WORLD YET",null);
                        else FriendChoice(liveFriend?"JOIN  "+invites.Name:"TRY  "+invites.Name,"join");
                    }
                }else{
                    FriendChoice("HOST + STEAM INVITE WINDOW","hostpicker");
                    if(invites.Id!=0)FriendChoice("HOST AND INVITE","both");
                    FriendChoice("START HOSTING","host");
                }
            }else if(string.IsNullOrEmpty(notice))Choice("CONNECTING TO STEAM",null);
            if(notice!=lastNotice){lastNotice=notice;noticeUntil=now+7;}
            Choice("FRIENDS",()=>Go(MenuPage.Friends));
            if(!string.IsNullOrEmpty(notice) && (invites==null || now<noticeUntil))
                Choice(MenuLine(notice),null);
        }
        if((wire==null || !wire.Host || Playing) && !doorOnly && usedRows<5)Choice("DISPLAY AND PINGS",()=>Go(MenuPage.Display));
        if(LockedMainMenu){
            // Never autofocus Quit or let it displace manual confirmation.
            Choice("QUIT GAME",()=>Application.Quit());
        }else Choice("BACK",()=>Go(MenuPage.Game));
    }
    string BuildingLine(float now){
        if(!BuildingSync)return "Buildings · checks off";
        string state=buildMismatch?"Mismatch":buildPending?"Checking":verifiedRevision==0?"Awaiting check":"Verified";
        string last=verifiedRevision==0?"":(buildMismatch?" · last match ":" ")+verifiedRevision+
            " · "+Math.Max(0,(int)(now-verifiedAt))+"s ago";
        return "Buildings · "+state+last;
    }
    string ProgressLine(bool city,float now){
        if(!peerStory || !storyReady)return "off";
        if(city?cityFailed:storyFailed)return "error";
        if(city?cityService==null:!CanSyncStory)return "waiting";
        if(!(city?hasCity:hasStory))return "waiting";
        if(now-(city?cityAt:storyAt)>StoryTimeout)return "stale";
        return wire.Host?"sent":"applied";
    }
    void DetailChoices(float now){
        if(Playing){
            Choice("CHOP TOGETHER  "+PeerProfile.ModVersion+" · "+(wire.Host?"HOST":"GUEST · SAVING OFF"),null);
            Choice(BuildingLine(now),null);
            Choice("Updates "+snapshots+" · Unresolved "+skips+" · Scene misses "+sceneMiss,null);
            Choice("Story "+ProgressLine(false,now)+" · City "+ProgressLine(true,now),null);
        }else{
            Choice("CHOP TOGETHER  "+PeerProfile.ModVersion,null);
            string detail=lobbyInfo;
            if(string.IsNullOrEmpty(detail) && wire!=null && wire.Paired)detail=TransferStatus(now);
            if(string.IsNullOrEmpty(detail) && invites!=null)detail=invites.Info;
            if(string.IsNullOrEmpty(detail))detail=note;
            if(string.IsNullOrEmpty(detail))detail="Steam  ·  "+(invites==null?"Partner":invites.Name);
            Choice(MenuLine(detail),null);
            if(wire!=null && wire.Host && !wire.Paired && invites!=null && invites.Ready)
                FriendChoice("SEND LOBBY INVITE","invite");
            // A waiting host is still playing solo and has no room for this row
            // on the main co-op page.
            if(doorOnly || (wire!=null && wire.Host))Choice("DISPLAY AND PINGS",()=>Go(MenuPage.Display));
        }
        if(Playing && wire.Host && splitBags && offer==null){
            bool confirming=now<confirmMergeUntil;
            Choice(confirming?"CONFIRM MERGE ALL":"MERGE BAGS",()=>{
                if(confirming && Time.unscaledTime<confirmMergeUntil){confirmMergeUntil=0;MergePouch();}
                else confirmMergeUntil=Time.unscaledTime+5;
                menuRefresh=0;
            });
        }
        Choice("BACK",()=>Go(MenuPage.Lobby));
    }
    void BuildMenu(float now){
        usedRows=0;protectedIndex=-1;
        if(LockedMainMenu && page==MenuPage.Game)Go(MenuPage.Lobby);
        if(page==MenuPage.Trade && !CanTrade)Go(MenuPage.Game);
        // No SuspendGame or cloned rows for Trade. Original buttons stay alive.
        if(page==MenuPage.Trade){DrawTrade(now);return;}
        if(page!=MenuPage.Game)SuspendGame();
        switch(page){
            case MenuPage.Game:
                Choice(CoopTitle(),()=>Go(MenuPage.Lobby));
                if(CanTrade)Choice(offer!=null?"TRADE · OFFER":splitBags?"TRADE":"BACKPACK",()=>Go(MenuPage.Trade));
                break;
            case MenuPage.Lobby:LobbyChoices(now);break;
            case MenuPage.Friends:FriendsPage();break;
            case MenuPage.Details:DetailChoices(now);break;
            case MenuPage.Display:
                if(profile!=null && !extrasDisabled){
                    Choice("GRAPHICS  ·  "+new[]{"ORIGINAL","BALANCED","FAST"}[Math.Max(0,Math.Min(2,profile.Value))],
                        ()=>extrasCmd=((profile.Value+1)%3).ToString());
                    Choice(performanceInfo,null);
                    Choice(displayFrames.Value?"FPS  ·  ON":"FPS  ·  OFF",()=>extrasCmd="fps");
                    Choice(enablePings.Value?"PINGS  ·  ON":"PINGS  ·  OFF",()=>extrasCmd="pings");
                    Choice(smoothItems.Value?"SMOOTH ITEMS  ·  ON":"SMOOTH ITEMS  ·  OFF",()=>extrasCmd="smooth");
                }
                Choice("BACK",()=>Go(MenuPage.Lobby));break;
        }
        HideRows(usedRows);
    }
    void MenuTick(float now){
        // Left or right, because Windows can swap the mouse buttons.
        if(atMenu || atPause)NativeChoice.Track(GetAsyncKeyState(1)<0 || GetAsyncKeyState(2)<0,now);
        if(tradeButtons!=null && (!menuOwner || !menuOwner.gameObject.activeInHierarchy)){
            ClearMenu();return;
        }
        if((atMenu || atPause) && Press(0x73,ref f4)){
            hidden=false;openLobby=true;menuRefresh=0;
        }
        if((hidden && !guestLock) || (!atPause && !atMenu)){
            if(entries.Count>0 || menuOwner)ClearMenu();
            return;
        }
        if(now<menuRefresh)return;
        menuRefresh=now+.18f;
        try{
            if(!menuOwner || !menuOwner.gameObject.activeInHierarchy || !column || !options ||
                !column.gameObject.activeInHierarchy || !menuOwner.GetType().Equals(atMenu?menuType:pauseMenu)){
                ClearMenu();
                var owner=Object.FindObjectOfType(atMenu?menuType:pauseMenu) as Component;
                if(!owner)return;
                BindColumn(owner);
            }
            if(openLobby){openLobby=false;Go(MenuPage.Lobby);}
            GuardPauseButtons();
            BuildMenu(now);
            if(atMenu && !menuLogged){
                menuLogged=true;
                Logger.LogInfo("Native Co-op menu bound. Layout "+(flowLayout?"automatic":"fixed")+", F4 opens Co-op.");
            }
            if(focusNext){
                focusNext=false;
                for(int i=0;i<usedRows;i++){
                    var entry=entries[i];
                    if(i==protectedIndex || entry.action==null || !entry.go.activeInHierarchy ||
                       (LockedMainMenu && page==MenuPage.Lobby && i==usedRows-1))continue;
                    try{Call(entry.button,"Select");}catch(Exception e){Logger.LogWarning(e.Message);}
                    break;
                }
            }
        }catch(Exception e){
            if(!menuWarned || page==MenuPage.Trade){Logger.LogWarning("Native menu: "+e);menuWarned=true;}
            ClearMenu();menuRefresh=now+3;
        }
    }
}
