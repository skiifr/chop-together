// Dry-run Awake on an in-memory copy. Build empty type shells from game
// metadata so that Unity and third-party game dependencies need not run.
// Use real Harmony lookups, but record patch registrations without detours.
using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using HarmonyLib;
using Mono.Cecil;
using BepInEx.Logging;
public class StartupTests {
    static ModuleDefinition game;
    static ModuleBuilder shapes;
    static Dictionary<string,Type> cache=new Dictionary<string,Type>();
    static int count,craft,guarded,manual,loads;
    public static Type Shape(Assembly a,string name,bool required){
        Type value;
        if(cache.TryGetValue(name,out value))return value;
        var original=game.GetType(name.Replace('+','/'));
        if(original==null)throw new TypeLoadException(name);
        var type=shapes.DefineType(name.Replace('+','_'),System.Reflection.TypeAttributes.Public);
        foreach(var f in original.Methods.Where(x=>!x.IsConstructor)){
            // Distinguish creation and destruction overloads by the first argument.
            Type[] args=f.Parameters.Select(x=>typeof(object)).ToArray();
            if(f.Name=="CreateWorldObjectInstance")
                args[0]=f.Parameters[0].ParameterType.FullName=="System.Int32"?typeof(int):typeof(UnityEngine.GameObject);
            if(f.Name=="DestroyInstance" && args.Length>0)
                args[0]=f.Parameters[0].ParameterType.FullName=="System.UInt32"?typeof(uint):typeof(UnityEngine.GameObject);
            if(name=="WorldObjects.Draggable" && f.IsSetter && f.Name=="set_IsDragging" &&
               f.Parameters.Count==1 && f.Parameters[0].ParameterType.FullName=="System.Boolean"){
                var setter=type.DefineMethod(f.Name,System.Reflection.MethodAttributes.Public,typeof(void),new[]{typeof(bool)});
                setter.GetILGenerator().Emit(System.Reflection.Emit.OpCodes.Ret);
                type.DefineProperty("IsDragging",System.Reflection.PropertyAttributes.None,typeof(bool),Type.EmptyTypes).SetSetMethod(setter);
                continue;
            }
            var m=type.DefineMethod(f.Name,System.Reflection.MethodAttributes.Public|
                (f.IsStatic?System.Reflection.MethodAttributes.Static:0),typeof(object),args);
            var il=m.GetILGenerator();
            il.Emit(System.Reflection.Emit.OpCodes.Ldnull);il.Emit(System.Reflection.Emit.OpCodes.Ret);
            if(f.IsGetter && (f.Name=="get_CurrentHealth"||f.Name=="get_Initialized"))
                type.DefineProperty(f.Name.Substring(4),System.Reflection.PropertyAttributes.None,typeof(object),Type.EmptyTypes).SetGetMethod(m);
        }
        if(name=="WorldObjects.Health" && game.GetType("WorldObjects.ComponentBase").Methods.Any(x=>x.Name=="GetAssetID")){
            var il=type.DefineMethod("GetAssetID",System.Reflection.MethodAttributes.Public,typeof(void),Type.EmptyTypes).GetILGenerator();
            il.Emit(System.Reflection.Emit.OpCodes.Ret);
        }
        return cache[name]=type.CreateType();
    }
    public static ManualLogSource Log(object o){return new ManualLogSource("Startup test");}
    public static void Fail(object o,Exception e){throw e;}
    public static MethodInfo Record(Harmony h,MethodBase target,HarmonyMethod before,HarmonyMethod after,HarmonyMethod trans,HarmonyMethod final,HarmonyMethod extra){
        var hooks=new[]{before,after,trans,final,extra}.Where(x=>x!=null).ToArray();
        if(hooks.Length==0 || hooks.Any(x=>x.method==null))throw new Exception("Missing callback");
        if(target==null)throw new Exception("Null method for "+h.Id+" at "+hooks[0].method.Name);
        if(before!=null && (before.method.Name=="GuardManualLoad" || before.method.Name=="NativeSoloAction")){
            bool main=target.DeclaringType.FullName=="UI.UIMainMenu";
            if(!main && target.DeclaringType.FullName!="UI.UIIngameMenu")throw new Exception("Unexpected guest guard");
            string prefix=main?"<Awake>b__16_":"<Awake>b__19_";
            if(!(main?new[]{0,1,2,3,4}:new[]{1,2,3,4,8}).Any(i=>target.Name==prefix+i))
                throw new Exception("Unexpected guarded action "+target.Name);
            if(before.method.Name=="GuardManualLoad"){
                if(!main || target.Name!="<Awake>b__16_3")throw new Exception("Unexpected guest permission");
                manual++;
            }
            guarded++;
        }
        if(target.Name=="Craft"){
            if(target.DeclaringType.FullName!="WorldObjects.Useables.Crafter" || before==null || before.method.Name!="CraftRequest" ||
                after==null || after.method.Name!="CraftedProduct")throw new Exception("Craft registration incomplete");
            craft++;
        }
        if(before!=null && before.method.Name=="BeginFastLoad"){
            if(target.Name!="PreEnter" || target.GetParameters().Length!=0)throw new Exception("Invalid load hook");
            if(target.DeclaringType.FullName=="Gamestate.LoadSessionGS")loads|=1;
            if(target.DeclaringType.FullName=="Gamestate.CreateSessionGS")loads|=2;
        }
        if(before!=null && before.method.Name=="EndFastLoad" && target.Name=="PreEnter" &&
           target.DeclaringType.FullName=="Gamestate.MainMenuGS")loads|=4;
        count++;
        return null;
    }
    public static MethodInfo Record5(Harmony h,MethodBase t,HarmonyMethod b,HarmonyMethod a,HarmonyMethod tr,HarmonyMethod f){
        return Record(h,t,b,a,tr,f,null);
    }
    static Dictionary<string,Action> choices=new Dictionary<string,Action>();
    public static void RecordChoice(object instance,string title,Action action){
        choices.Add(title,action);
        // Mirror the production counter used to fit six native menu slots.
        var field=instance.GetType().GetField("usedRows",BindingFlags.Instance|BindingFlags.NonPublic);
        field.SetValue(instance,choices.Count);
    }
    public static void NoGameObjects(object instance){}
    static void InstrumentMenus(ModuleDefinition module,TypeDefinition plugin){
        foreach(var visual in plugin.Methods.Where(x=>x.Name=="RestoreGame" || x.Name=="HideRows")){
            visual.Body=new Mono.Cecil.Cil.MethodBody(visual);
            visual.Body.GetILProcessor().Emit(Mono.Cecil.Cil.OpCodes.Ret);
        }
        foreach(var m in new[]{plugin.Methods.Single(x=>x.Name=="Choice"),plugin.Methods.Single(x=>x.Name=="SuspendGame")}){
            m.Body=new Mono.Cecil.Cil.MethodBody(m);
            var il=m.Body.GetILProcessor();il.Emit(Mono.Cecil.Cil.OpCodes.Ldarg_0);
            if(m.Name=="Choice"){il.Emit(Mono.Cecil.Cil.OpCodes.Ldarg_1);il.Emit(Mono.Cecil.Cil.OpCodes.Ldarg_2);}
            il.Emit(Mono.Cecil.Cil.OpCodes.Call,module.ImportReference(typeof(StartupTests).GetMethod(m.Name=="Choice"?"RecordChoice":"NoGameObjects")));
            il.Emit(Mono.Cecil.Cil.OpCodes.Ret);
        }
    }
    sealed class GraphicFixture {
        public bool raycastTarget {get;set;}
    }
    sealed class ButtonFixture {
        public bool enabled {get;set;}
        public bool interactable {get;set;}
    }
    // Exercise production input configuration and NativeChoice.Click, even
    // though the offline menu tests have to substitute for Unity rendering.
    static void TestClick(Type type,Action click){
        var row=type.GetNestedType("NativeChoice",BindingFlags.NonPublic);
        var entry=Activator.CreateInstance(row,true);
        row.GetField("action",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(entry,click);
        var input=type.GetMethod("RowInput",BindingFlags.Static|BindingFlags.NonPublic);
        var button=new ButtonFixture();
        var label=new GraphicFixture();
        var image=new GraphicFixture();
        Action<GraphicFixture,bool> bind=(target,active)=>input.Invoke(null,new object[]{button,label,target,active});
        bind(null,true);
        if(!label.raycastTarget || !button.enabled || !button.interactable)throw new Exception("Text-only control missed mouse input");
        row.GetMethod("Click",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(entry,null);
        TestReusedRow(row);
        Console.WriteLine("PASS text-only Co-op label accepts hits and NativeChoice invokes menu action");
        bind(image,true);
        if(!label.raycastTarget || !image.raycastTarget)throw new Exception("Button graphic missing");
        bind(image,false);
        if(button.interactable || label.raycastTarget || image.raycastTarget)throw new Exception("Read-only row captures clicks");
        bind(label,true);
        if(!button.interactable || !label.raycastTarget)throw new Exception("Reused control inert");
        Console.WriteLine("PASS image-backed button, read-only row, reused text target");
        type.GetMethod("SetHitTarget",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{label,false});
        if(label.raycastTarget)throw new Exception("HUD captures pointer");
        Console.WriteLine("PASS HUD label ignores pointer hits");
    }
    // Drive one reused control the way the menu does: sample the pointer, then
    // assign the row. The click arrives between two samples.
    static void TestReusedRow(Type row){
        const BindingFlags own=BindingFlags.Instance|BindingFlags.NonPublic;
        var entry=Activator.CreateInstance(row,true);
        var track=row.GetMethod("Track",BindingFlags.Static|BindingFlags.NonPublic);
        float now=100;string hit="";ulong friend=2;
        Action back=()=>hit="back",quit=()=>hit="quit";
        Action<bool,string,Action> frame=(held,title,action)=>{
            now+=.02f;track.Invoke(null,new object[]{held,now});
            row.GetMethod("Assign",own).Invoke(entry,new object[]{title,action,friend});
        };
        Func<string> click=()=>{hit="";row.GetMethod("Click",own).Invoke(entry,null);return hit;};
        Action<int,bool,string,Action> frames=(n,held,title,action)=>{while(n-->0)frame(held,title,action);};
        frames(50,false,"BACK",back);frames(3,true,"BACK",back);
        if(click()!="back")throw new Exception("Ordinary click ignored");
        frames(20,false,"BACK",back);frames(5,true,"BACK",back);frames(100,true,"QUIT GAME",quit);
        if(click()!="")throw new Exception("Older press reached the new action");
        frame(false,"QUIT GAME",quit);
        if(click()!="")throw new Exception("Older press counted after its release");
        frames(5,false,"QUIT GAME",quit);frames(3,true,"QUIT GAME",quit);
        if(click()!="quit")throw new Exception("New press ignored");
        frames(20,false,"BACK",back);
        if(click()!="back")throw new Exception("Controller press ignored on a settled row");
        frame(false,"QUIT GAME",quit);
        if(click()!="")throw new Exception("Controller press hit a row that just changed");
        frames(20,false,"QUIT GAME",quit);
        if(click()!="quit")throw new Exception("Controller press blocked after the change settled");
        frame(false,"QUIT GAME",back);
        if(click()!="")throw new Exception("Same label hid a changed action");
        frames(20,false,"BACK",back);frames(5,true,"BACK",back);frame(true,"BACK",null);frames(20,true,"BACK",back);
        if(click()!="")throw new Exception("Row hidden during a press accepted its release");
        Action join=()=>hit="join";
        frames(20,false,"JOIN PARTNER",join);frames(5,true,"JOIN PARTNER",join);friend=3;frames(20,true,"JOIN PARTNER",join);
        if(click()!="")throw new Exception("Older press reached a new friend under the same label");
        for(int i=0;i<60;i++)frame(i>=55,"CO-OP · SENDING "+i+"%",join);
        if(click()!="join")throw new Exception("Transfer progress blocked a press");
        Console.WriteLine("PASS reused row ignores a press that began before its action changed");
    }
    // The friends list on the main menu and the host's question on the pause menu.
    static void TestFriends(Type type,object instance,BindingFlags flags,object chosen,string version,Action refresh){
        Func<string,FieldInfo> field=n=>type.GetField(n,flags);
        Action<string,object> set=(n,v)=>field(n).SetValue(instance,v);
        Func<string> queued=()=>field("actionQueued").GetValue(instance)+"/"+field("actionPeer").GetValue(instance)+"/"+field("joinClicked").GetValue(instance);
        var kind=type.Assembly.GetType("OpenWorld");
        var worlds=(System.Collections.IList)Activator.CreateInstance(field("openWorlds").FieldType);
        Action<ulong,string,string> add=(id,name,v)=>{
            var world=Activator.CreateInstance(kind,true);
            kind.GetField("Id").SetValue(world,id);kind.GetField("Name").SetValue(world,name);kind.GetField("Version").SetValue(world,v);
            worlds.Add(world);
        };
        set("page",Enum.Parse(field("page").FieldType,"Lobby"));
        var nobody=FormatterServices.GetUninitializedObject(chosen.GetType());
        set("invites",nobody);refresh();
        if(!choices.Keys.SequenceEqual(new[]{"NO FRIEND IS IN A WORLD YET","FRIENDS","DISPLAY AND PINGS","BACK"}))throw new Exception("Empty friends list");
        set("openWorlds",worlds);add(11,"Ann",version);add(12,"Bo",version);
        refresh();
        if(!choices.Keys.SequenceEqual(new[]{"JOIN  Ann","JOIN  Bo","FRIENDS","DISPLAY AND PINGS","BACK"}))throw new Exception("Friend rows "+string.Join("|",choices.Keys.ToArray()));
        var row=choices["JOIN  Bo"];worlds.RemoveAt(1);row();
        if(queued()!="friend/12/True")throw new Exception("Join row "+queued());
        Console.WriteLine("PASS main menu lists each friend in a world and Join keeps the friend it showed");
        worlds.Clear();add(11,"Ann","0.4.10.5");add(12,"Bo","99.0.0.0");refresh();
        string older="Ann needs to update Chop Together to "+version,newer="Update your Chop Together to 99.0.0.0 to join Bo";
        if(choices[older]!=null || choices[newer]!=null)throw new Exception("Version line acts as a button");
        Console.WriteLine("PASS a version difference names who must update and is never a button");
        worlds.Clear();for(ulong i=1;i<=5;i++)add(20+i,"F"+i,version);
        var seen=new HashSet<string>();
        for(int i=1;i<=3;i++){
            refresh();
            foreach(var name in choices.Keys.Where(x=>x.StartsWith("JOIN")))seen.Add(name);
            choices["MORE FRIENDS  "+i+"/3"]();
        }
        refresh();
        if(seen.Count!=5 || !choices.ContainsKey("MORE FRIENDS  1/3"))throw new Exception("Friend pages lost somebody");
        Console.WriteLine("PASS a long friends list pages through everybody within six rows");
        worlds.Clear();set("openWorlds",null);set("friendPage",0);
        set("atMenu",false);set("atPause",true);set("doorOnly",true);refresh();
        if(choices["OPEN · FRIENDS CAN JOIN"]!=null || choices.Keys.Any(x=>x.StartsWith("DIRECT")))throw new Exception("Open world without a chosen friend");
        choices["DISCONNECT"]();
        if(queued()!="stop/0/False")throw new Exception("Open world cannot be closed");
        Console.WriteLine("PASS an open world without a chosen friend shows its state and can be closed");
        set("asking",12UL);set("askingName","Bo");
        set("page",Enum.Parse(field("page").FieldType,"Game"));refresh();
        if(!choices.ContainsKey("CO-OP · Bo WANTS TO JOIN"))throw new Exception("Question missing on the pause menu");
        choices["CO-OP · Bo WANTS TO JOIN"]();
        foreach(var pair in new Dictionary<string,string>{{"LET THEM JOIN","allow"},{"NOT NOW","later"},{"BLOCK","block"}}){
            refresh();
            if(choices.First().Key!="Bo WANTS TO JOIN YOUR WORLD" || choices.First().Value!=null || (int)field("protectedIndex").GetValue(instance)!=1)throw new Exception("Question unclear");
            var answer=choices[pair.Key];
            set("asking",13UL);answer();set("asking",12UL);
            if(queued()!=pair.Value+"/12/False")throw new Exception("Answer "+queued());
        }
        Console.WriteLine("PASS host can let a friend join, wait or block, never by default focus, and only for the friend shown");
        set("asking",0UL);set("doorOnly",false);set("actionQueued","");set("actionPeer",0UL);
        set("atMenu",true);set("atPause",false);set("invites",chosen);
        set("page",Enum.Parse(field("page").FieldType,"Lobby"));
    }
    static void TestPages(Type type,object instance,BindingFlags flags){
        Func<string,FieldInfo> field=n=>type.GetField(n,flags);
        Action<string,object> set=(n,v)=>field(n).SetValue(instance,v);
        foreach(var n in new[]{"entries","suspended","bins"})set(n,Activator.CreateInstance(field(n).FieldType));
        foreach(var n in new[]{"myId","lobbyInfo","note","actionQueued"})set(n,"");
        set("atMenu",true);
        float now=1f;
        Action refresh=()=>{
            choices.Clear();type.GetMethod("BuildMenu",flags).Invoke(instance,new object[]{now});
            if(choices.Count>6)throw new Exception("Co-op page overflow");
        };
        Action<string> click=title=>{refresh();choices[title]();};
        Action<string> require=title=>{refresh();if(!choices.ContainsKey(title))throw new Exception("Missing "+title);};
        string version=(string)type.Assembly.GetType("PeerProfile").GetField("ModVersion").GetValue(null);
        refresh();TestClick(type,choices["CO-OP"]);require("CONNECTING TO STEAM");click("FRIENDS");require("CHOP TOGETHER  "+version);require("FRIENDS YOU LET IN APPEAR HERE");click("BACK");
        if(choices.Keys.Any(x=>x.Contains(" ID")))throw new Exception("Steam ID shown");
        Console.WriteLine("PASS joining needs no Steam ID and an empty friends page says so");
        var friend=FormatterServices.GetUninitializedObject(field("invites").FieldType);
        friend.GetType().GetField("Id").SetValue(friend,2UL);
        friend.GetType().GetProperty("Name").SetValue(friend,"Partner",null);
        set("invites",friend);
        refresh();
        if(choices.Keys.Any(x=>x.Contains("AFTER LOAD")))throw new Exception("Host After Load returned");
        if(!choices.Keys.SequenceEqual(new[]{"TRY  Partner","FRIENDS","DISPLAY AND PINGS","BACK"}) ||
           choices.Values.Any(x=>x==null) || (int)field("protectedIndex").GetValue(instance)!=-1)
            throw new Exception("Main menu page has no valid first focus");
        Console.WriteLine("PASS main menu page has no hosting buttons, focuses Join first and stays within six rows");
        click("TRY  Partner");
        if((string)field("actionQueued").GetValue(instance)!="join" || (ulong)field("actionPeer").GetValue(instance)!=2UL)throw new Exception();
        if(!(bool)field("joinClicked").GetValue(instance))throw new Exception("Join button gave no consent");
        refresh();var shownJoin=choices["TRY  Partner"];
        var other=FormatterServices.GetUninitializedObject(friend.GetType());
        friend.GetType().GetField("Id").SetValue(other,3UL);set("invites",other);shownJoin();
        if((ulong)field("actionPeer").GetValue(instance)!=2UL)throw new Exception("Stale row reached a new partner");
        set("invites",friend);
        Console.WriteLine("PASS a co-op row keeps the partner it showed");
        TestFriends(type,instance,flags,friend,version,refresh);
        type.GetMethod("QueueLobby",flags).Invoke(instance,new object[]{"host"});
        if((bool)field("joinClicked").GetValue(instance))throw new Exception("Join consent moved to another command");
        set("page",Enum.Parse(field("page").FieldType,"Lobby"));
        set("liveFriend",true);click("BACK");click("CO-OP · JOIN");require("JOIN  Partner");
        set("lobbyInfo","Partner unavailable");require("Partner unavailable");now=9f;require("DISPLAY AND PINGS");
        set("lobbyInfo","");set("liveFriend",false);
        Console.WriteLine("PASS live partner cue, queued Steam identity and bounded status notice");
        click("BACK");require("CO-OP");
        set("atMenu",false);set("atPause",true);click("CO-OP");require("HOST AND INVITE");
        click("HOST + STEAM INVITE WINDOW");
        if((string)field("actionQueued").GetValue(instance)!="hostpicker")throw new Exception();
        set("steam",FormatterServices.GetUninitializedObject(field("steam").FieldType));
        set("wire",Activator.CreateInstance(field("wire").FieldType,new object[]{true,1L}));
        Action<string,string> state=(title,line)=>{
            set("page",Enum.Parse(field("page").FieldType,"Game"));require(title);
            set("page",Enum.Parse(field("page").FieldType,"Lobby"));require(line);
            if(choices[line]!=null)throw new Exception("Status line acts as a button");
        };
        state("CO-OP · OPEN","OPEN · FRIENDS CAN JOIN");
        var info=friend.GetType().GetProperty("Info");
        info.SetValue(friend,"Steam lobby open",null);require("OPEN · FRIENDS CAN JOIN");
        info.SetValue(friend,"Steam invite declined",null);require("Steam invite declined");
        now=17f;require("OPEN · FRIENDS CAN JOIN");now=9f;info.SetValue(friend,null,null);
        click("STEAM INVITE WINDOW");
        if((string)field("actionQueued").GetValue(instance)!="picker")throw new Exception();
        click("DIRECT INVITE · Partner");
        if((string)field("actionQueued").GetValue(instance)!="direct")throw new Exception();
        Console.WriteLine("PASS pause menu opens Steam picker command, keeps host controls and offers direct invite");
        var wire=field("wire").GetValue(instance);
        var paired=wire.GetType().GetProperty("Paired");paired.SetValue(wire,true,null);
        set("matched",true);state("CO-OP · JOINING","Partner IS JOINING");set("matched",false);
        var transfer=Activator.CreateInstance(field("checkpoint").FieldType);
        var ct=transfer.GetType();
        ct.GetMethod("Start").Invoke(transfer,new object[]{new byte[100]});
        ct.GetField("Offset").SetValue(transfer,100);
        ct.GetField("Confirmed").SetValue(transfer,20);set("checkpoint",transfer);
        require("CHECKING GAME, DLC AND MOD VERSIONS");
        set("matched",true);require("SENDING WORLD  20%");
        state("CO-OP · SENDING 20%","SENDING WORLD  20%");
        if(choices.ContainsKey("STEAM INVITE WINDOW"))throw new Exception("Invite while paired");
        ct.GetField("Confirmed").SetValue(transfer,100);
        ct.GetMethod("Release").Invoke(transfer,null);
        require("WAITING FOR GUEST TO LOAD");
        state("CO-OP · LOADING","WAITING FOR GUEST TO LOAD");
        var active=Activator.CreateInstance(field("link").FieldType);
        set("link",active);state("CO-OP · CONNECTED","CONNECTED · Partner");set("link",null);
        Console.WriteLine("PASS host sees one status line each for open, joining, sending, loading and connected");
        Console.WriteLine("PASS host shows confirmed progress and stops inviting a paired guest");
        var guest=Activator.CreateInstance(field("wire").FieldType,new object[]{false,2L});
        paired.SetValue(guest,true,null);
        set("atMenu",true);set("atPause",false);set("wire",guest);set("actionQueued","");
        set("checkpoint",null);require("JOINING Partner");require("CANCEL JOIN");
        set("loadingGuest",true);state("CO-OP · LOADING","LOADING HOST WORLD");require("DISCONNECT");set("loadingGuest",false);
        set("atMenu",false);set("atPause",true);set("link",active);state("CO-OP · CONNECTED","CONNECTED · SAVING OFF");
        set("link",null);set("atMenu",true);set("atPause",false);set("checkpoint",transfer);
        Console.WriteLine("PASS guest sees one status line each for joining, loading and connected");
        now=10f;require("WORLD READY");
        const string permission="LOAD TRUSTED HOST SAVE";
        if(choices[permission]!=null || (int)field("protectedIndex").GetValue(instance)!=1)
            throw new Exception("Load button unsafe before manual consent");
        now=11f;refresh();
        var oldLoad=choices[permission];
        if(oldLoad==null)throw new Exception("Guest cannot load");
        set("joinConsent",guest);require("LOADS WHEN READY");
        if(choices.ContainsKey(permission) || choices["LOADS WHEN READY"]!=null)throw new Exception("Join press asks twice");
        set("joinConsent",null);
        Console.WriteLine("PASS Join button carries consent for its own command and replaces the second confirmation");
        click("BACK");click("CO-OP · WORLD READY");
        set("wire",null);oldLoad();
        if((string)field("actionQueued").GetValue(instance)!="")throw new Exception("Stale load");
        set("wire",guest);click(permission);
        if((string)field("actionQueued").GetValue(instance)!="load")throw new Exception("Manual load missing");
        Console.WriteLine("PASS guest load delayed, excluded from autofocus, manual and bound to current transfer");
        set("atMenu",false);set("atPause",true);set("checkpoint",null);
        set("wire",null);set("steam",null);
        click("CO-OP");click("DISPLAY AND PINGS");click("BACK");click("BACK");require("CO-OP");
        Console.WriteLine("PASS native main and pause page actions, pairing, host, invite, join, display and back");
        set("atPause",false);set("atMenu",true);set("broken",true);set("startupStage","world");
        click("CO-OP");require("STARTUP FAILED · world");click("BACK");
        set("broken",false);set("compatible",false);
        click("CO-OP");require("UNSUPPORTED GAME BUILD");click("BACK");
        set("compatible",true);
        var statics=BindingFlags.Static|BindingFlags.NonPublic;
        type.GetField("self",statics).SetValue(null,instance);
        Func<string,bool> guard=name=>(bool)type.GetMethod(name,statics).Invoke(null,null);
        if(!guard("NativeSoloAction") || !guard("GuardManualLoad"))throw new Exception("Fresh solo play blocked");
        foreach(var name in new[]{"NativeSoloAction","GuardManualLoad"}){
            set("joinConsent",guest);guard(name);
            if(field("joinConsent").GetValue(instance)!=null)throw new Exception("Solo play kept the Join press");
        }
        Console.WriteLine("PASS starting a solo game withdraws the Join press");
        if(!(bool)field("soloChosen").GetValue(instance))throw new Exception("Solo click did not hold guest loads");
        set("soloChosen",false);set("inWorld",true);set("missedPeer",2UL);guard("NativeSoloAction");
        if((bool)field("soloChosen").GetValue(instance) || (ulong)field("missedPeer").GetValue(instance)!=2UL)
            throw new Exception("Save and quit dropped the remembered join");
        set("inWorld",false);set("missedPeer",0UL);
        Console.WriteLine("PASS main menu solo actions hold guest loads and pause menu actions keep a remembered join");
        set("guestLock",true);
        if(guard("NativeSoloAction") || guard("GuardManualLoad"))throw new Exception("Guest can load local save");
        Console.WriteLine("PASS native recovery menu on startup error and game mismatch");
        require("REJOIN PARTNER");require("SAVING OFF · RESTART TO PLAY SOLO OR HOST");require("QUIT GAME");
        if(choices.ContainsKey("BACK") || choices.Keys.Any(x=>x.StartsWith("HOST") || x.StartsWith("START HOSTING")))throw new Exception("Guest lock bypass");
        const string error="Steam build check failed. Restart Steam and the game.";
        set("lobbyInfo",error);require(error);set("lobbyInfo","");
        click("REJOIN PARTNER");
        if((string)field("actionQueued").GetValue(instance)!="join")throw new Exception("Rejoin disabled");
        set("steam",FormatterServices.GetUninitializedObject(field("steam").FieldType));set("wire",guest);
        set("checkpoint",transfer);now=12;refresh();now=13;refresh();
        if(choices[permission]==null || !choices.ContainsKey("QUIT GAME") || choices.ContainsKey("BACK"))
            throw new Exception("Rejoin confirmation missing");
        click(permission);
        if((string)field("actionQueued").GetValue(instance)!="load")throw new Exception("Trusted rejoin blocked");
        set("loadingGuest",true);
        if(guard("GuardManualLoad"))throw new Exception("Unapproved direct load");
        set("authorizingGuestLoad",true);
        if(guard("NativeSoloAction") || !guard("GuardManualLoad") || guard("GuardManualLoad"))
            throw new Exception("Trusted load must allow exactly one manual-slot dispatch");
        set("loadingGuest",false);
        set("wire",null);set("steam",null);set("atMenu",false);set("atPause",true);
        set("page",Enum.Parse(field("page").FieldType,"Game"));require("SAVING OFF · RESTART");
        Console.WriteLine("PASS guest lock keeps restart visible and blocks solo save/load while preserving quit and consent-bound rejoin");
        set("guestLock",false);set("wire",wire);set("link",Activator.CreateInstance(field("link").FieldType));
        set("splitBags",true);set("snapshots",31);set("skips",2);set("sceneMiss",4);
        set("page",Enum.Parse(field("page").FieldType,"Details"));
        type.GetProperty("BuildingSync",flags).SetValue(instance,true,null);
        require("Buildings · Awaiting check");require("Updates 31 · Unresolved 2 · Scene misses 4");
        require("MERGE BAGS");require("Story off · City off");
        set("verifiedRevision",18UL);set("verifiedAt",10f);set("peerStory",true);set("storyReady",true);
        require("Buildings · Verified 18 · 3s ago");require("Story waiting · City waiting");
        set("buildMismatch",true);set("storyFailed",true);set("cityFailed",true);
        require("Buildings · Mismatch · last match 18 · 3s ago");require("Story error · City error");
        foreach(var name in new[]{"shop","storyBoard","storyRecipes","assets","cityService"})set(name,new object());
        set("storyFailed",false);set("cityFailed",false);set("hasStory",true);set("hasCity",true);
        set("storyAt",13f);set("cityAt",13f);
        require("Story sent · City sent");set("wire",guest);require("Story applied · City applied");
        now=24;require("Story stale · City stale");
        Console.WriteLine("PASS six-row session details distinguish received updates, current skips, historical misses, verification age, mismatch and story/city state");
        set("link",null);set("wire",null);set("atMenu",true);set("atPause",false);
        set("page",Enum.Parse(field("page").FieldType,"Friends"));
        set("actionQueued","");
        require("FRIENDS YOU LET IN APPEAR HERE");
        if(choices.Keys.Any(x=>x.Contains("STEAM UPDATES")))throw new Exception("The mod never offers to send or receive files");
        if((string)field("actionQueued").GetValue(instance)!="")throw new Exception("Friends page queued a world action");
        Console.WriteLine("PASS friends page opens without a world and offers no file exchange");
    }
    public static void Main(string[] args){
        bool menuOnly=args.Length==2 && args[1]=="--menus-only";
        if(!menuOnly)game=ModuleDefinition.ReadModule("Assembly-CSharp.dll");
        shapes=AppDomain.CurrentDomain.DefineDynamicAssembly(new AssemblyName("Shapes"),AssemblyBuilderAccess.Run).DefineDynamicModule("Shapes");
        var mod=ModuleDefinition.ReadModule(args[0]);
        var plugin=mod.GetType("Plugin");
        foreach(var m in plugin.Methods.Where(x=>x.Name=="Awake" || x.Name=="get_Logger" || x.Name.StartsWith("Install"))){
            foreach(var ins in m.Body.Instructions){
                var method=ins.Operand as MethodReference;
                if(method==null)continue;
                string to=null;
                if(method.Name=="GetType" && method.DeclaringType.FullName=="System.Reflection.Assembly" && method.Parameters.Count==2)to="Shape";
                if(method.Name=="Patch" && method.DeclaringType.FullName=="HarmonyLib.Harmony")to=method.Parameters.Count==5?"Record5":"Record";
                if(method.Name=="Fail" || method.Name=="StopMotion")to="Fail";
                if(method.Name=="get_Logger" && method.DeclaringType.Name!="Plugin")to="Log";
                if(to==null)continue;
                ins.OpCode=Mono.Cecil.Cil.OpCodes.Call;
                ins.Operand=mod.ImportReference(typeof(StartupTests).GetMethod(to));
            }
        }
        // The first holder keeps a shared object only if both later hooks run.
        foreach(string hook in new[]{"LateUpdate","FixedUpdate"}){
            var calls=plugin.Methods.Single(x=>x.Name==hook).Body.Instructions.Select(x=>x.Operand).OfType<MethodReference>();
            if(calls.Select(x=>x.Name).FirstOrDefault()!="KeepGuestHolds")throw new Exception(hook+" does not keep shared holds first");
        }
        Console.WriteLine("PASS LateUpdate and FixedUpdate keep a shared object with its first holder");
        var first=plugin.Methods.Single(x=>x.Name=="OnDestroy").Body.Instructions.Select(x=>x.Operand).OfType<MemberReference>().First().Name;
        if(first!="guestOrphan")throw new Exception("Shutdown can fail before the guest's saves are locked");
        Console.WriteLine("PASS shutdown locks the guest's saves before anything else");
        InstrumentMenus(mod,plugin);
        var stream=new MemoryStream();mod.Write(stream);
        var type=Assembly.Load(stream.ToArray()).GetType("Plugin");
        var instance=FormatterServices.GetUninitializedObject(type);
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        if(menuOnly){
            type.GetField("compatible",flags).SetValue(instance,true);
            TestPages(type,instance,flags);return;
        }
        // Awake clears old copies of worlds. Give it a folder of its own.
        string temp=Path.Combine(Path.GetTempPath(),"ct-"+Guid.NewGuid().ToString("N")),guid=Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(temp);Environment.SetEnvironmentVariable("TMP",temp);
        var gone=new[]{"ChopTogether-"+guid+".sav"};var kept=new[]{"ChopTogether-backup.sav","ChopTogether-"+guid+".sav.txt","ChopTogether-"+guid.Substring(1)+"0.sav"};
        foreach(string f in gone.Concat(kept))File.WriteAllText(Path.Combine(temp,f),"x");
        foreach(string f in gone.Concat(kept.Take(2)))File.SetLastWriteTimeUtc(Path.Combine(temp,f),DateTime.UtcNow.AddDays(-2));
        string clean=(string)type.Assembly.GetType("CleanLog").GetMethod("Scrub",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{
            "Could not find "+temp.ToUpperInvariant()+"\\a.sav and "+Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)+"\\b"});
        if(clean!="Could not find ~\\a.sav and ~\\b")throw new Exception("Log keeps a private path: "+clean);
        Console.WriteLine("PASS log lines leave out the Windows folder");
        type.GetMethod("Awake",flags).Invoke(instance,null);
        if(File.Exists(Path.Combine(temp,gone[0])) || kept.Any(f=>!File.Exists(Path.Combine(temp,f))))throw new Exception("Wrong leftover files deleted");
        Console.WriteLine("PASS only the mod's own old world copies are deleted");
        Directory.Delete(temp,true);
        if(count!=93 || loads!=7 || guarded!=10 || manual!=1 || craft!=1 || !(bool)type.GetField("motionEnabled",flags).GetValue(instance))
            throw new Exception("Incomplete startup "+count+" registrations, "+craft+" craft. "+type.GetField("status",flags).GetValue(instance));
        TestPages(type,instance,flags);
        Console.WriteLine("PASS Awake dry run, "+count+" registrations including one paired Craft hook and integrated motion");
    }
}
