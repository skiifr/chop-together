// Runs both ends of the world session with native button and event fixtures.
using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
namespace UnityEngine.Events {
    public class UnityEvent {
        event Action run;
        public void AddListener(Action fn){run+=fn;}
        public void Invoke(){if(run!=null)run();}
    }
}
namespace UnityEngine {
    public partial class GameObject{
        public bool activeInHierarchy=true;public Component text,caption;
        public T[] GetComponentsInChildren<T>(){return new[]{(T)(object)caption};}
    }
    public struct Vector2 {
        public float x,y;
        public static explicit operator Vector2(Vector3 v){return new Vector2{x=v.x,y=v.y};}
    }
    public static class Application{public static bool isFocused=true;}
    public static class Screen{public static int width=1920,height=1080;}
    public class RectTransform:GameObject{
        public float l,r;
        public RectTransform(float left,float right){l=left;r=right;}
        public static implicit operator bool(RectTransform v){return v!=null;}
        public GameObject gameObject{get{return this;}}
        public void GetWorldCorners(Vector3[] points){
            points[0]=new Vector3(l,180,0);points[1]=new Vector3(l,880,0);
            points[2]=new Vector3(r,880,0);points[3]=new Vector3(r,180,0);
        }
    }
    public static class RectTransformUtility{
        public static bool RectangleContainsScreenPoint(RectTransform area,Vector2 p){return p.x>=area.l && p.x<=area.r;}
    }
}
class TradeMenuTests { public static void Main(){Plugin.TradeSuite();} }
public partial class Plugin {
    enum MenuPage{Game,Trade}
    bool atPause=true,focusNext;
    float menuRefresh;
    Component menuOwner;
    MenuPage page=MenuPage.Trade;
    void RestoreSlot(){}
    void Go(MenuPage p){RestoreTrade();page=p;}
    static bool Inherits(Type t,string key){return t==typeof(Label) && key=="TMPro.TMP_Text";}
    static void SetHitTarget(object label,bool value){Set(label,"raycastTarget",value);}
    static Component TextOf(GameObject go){return go.text;}
    static string TradeName(int id){return "Wood "+id;}
    int dropped;
    void DropOne(int id){dropped=id;note="DROPPED ONE";}
    class Label:Component{
        public bool enabled{get;set;}
        public string text{get;set;}
        public bool raycastTarget{get;set;}
        public bool enableAutoSizing{get;set;}
    }
    class Button:Component{
        public bool interactable{get;set;}
        public bool enabled{get;set;}
        public bool broken,originalFired;
        public string initial;
        public UnityEvent original=new UnityEvent();
        UnityEvent bound;
        public UnityEvent onClick{get{return bound;}set{if(broken && value!=original)throw new Exception("injected binding failure");bound=value;}}
        public Label label{get{return (Label)gameObject.text;}}
        public Button(string name){
            initial=name;gameObject.text=new Label{text=name,enabled=true};enabled=interactable=true;
            original.AddListener(()=>originalFired=true);onClick=original;
        }
        public void Select(){}
        public bool Restored{get{return onClick==original && label.text==initial && enabled && interactable &&
            !label.raycastTarget && !label.enableAutoSizing;}}
    }
    class PauseStub:Component{
        public Button continueGame=new Button("Continue"),load=new Button("Load"),save=new Button("Save"),
            options=new Button("Options"),unstuck=new Button("Unstuck"),quit=new Button("Quit");
        public Button[] Buttons{get{return new[]{continueGame,load,save,options,unstuck,quit};}}
        public PauseStub(int visible){
            load.gameObject.activeInHierarchy=visible>=6;save.gameObject.activeInHierarchy=visible>=5;
        }
        public Button Find(string title){
            var b=Buttons.FirstOrDefault(x=>x.gameObject.activeInHierarchy && x.label.text.Contains(title));
            if(b==null)throw new Exception("Missing "+title+" in "+string.Join("/",Buttons.Select(x=>x.label.text)));
            return b;
        }
        public void Click(string title){
            var b=Find(title);if(!b.interactable || !b.label.raycastTarget)throw new Exception("Disabled "+title);
            b.onClick.Invoke();
            if(Buttons.Any(x=>x.originalFired))throw new Exception("Vanilla button executed during trade");
        }
    }
    PauseStub Panel(int size){
        RestoreTrade();page=MenuPage.Trade;var ui=new PauseStub(size);menuOwner=ui;
        Select();DrawTrade(Time.unscaledTime);return ui;
    }
    class GearSlot:Component{
        public RectTransform DragDropArea{get{return (RectTransform)transform;}}
        public GearSlot(float l,float r){transform=new RectTransform(l,r);}
    }
    class PackScreen:Component{
        public Dictionary<int,PackRow> inventoryObjects=new Dictionary<int,PackRow>();
        public RectTransform inventoryArea=new RectTransform(520,1310);
        public GearSlot playerItemSlot=new GearSlot(395,510);
        public GearSlot[] uniqueEquipmentSlots=new[]{new GearSlot(1340,1575)};
        public PackScreen data;
        public object playerInventory;
        public PackScreen(object bag){playerInventory=bag;data=this;}
    }
    class PackRow:Component{
        public object Inventory{get;set;}
        public PackRow ItemPrefab{get{return this;}}
        public int ItemID{get{return 10;}}
    }
    static void ReleaseTests(Plugin g){
        g.Select();g.ResetTradeInput();g.dropped=0;
        var view=new PackScreen(g.bag.inventory);
        var row=new PackRow{Inventory=g.bag.inventory};
        view.inventoryObjects[10]=row;
        Action<int> release=x=>ReleasedInventoryItem(view,row,new Vector3(x,450,0));
        release(440);release(1020);release(1465);
        Assert(g.queuedDrop==null,"native drag handler leaves grid and both equipment areas alone");
        // Between the panels, above them, below them and at the very edges.
        foreach(var at in new[]{new Vector3(1325,450,0),new Vector3(515,450,0),new Vector3(1576,450,0),new Vector3(440,1000,0),new Vector3(1465,40,0),new Vector3(0,0,0),new Vector3(1919,1079,0)}){
            ReleasedInventoryItem(view,row,at);
            if(g.queuedDrop==null)throw new Exception("Release refused at "+at.x+","+at.y);
            g.queuedDrop=null;
        }
        Assert(true,"release anywhere off the grid and slots starts a drop");
        ReleasedInventoryItem(view,row,new Vector3(1920,450,0));
        Assert(g.queuedDrop==null,"release outside the window cancels");
        row.Inventory=g.box.inventory;release(1750);
        Assert(g.queuedDrop==null,"chest row cannot initiate a personal drop");
        row.Inventory=g.bag.inventory;release(1750);
        Assert(g.queuedDrop!=null && g.dropped==0,"drag callback queues until the original drag graphic is released");
        Application.isFocused=false;g.CompleteDrop();Application.isFocused=true;
        Assert(g.dropped==0 && g.queuedDrop==null,"losing focus discards pending drag");
        release(85);view.gameObject.activeInHierarchy=false;g.CompleteDrop();view.gameObject.activeInHierarchy=true;
        Assert(g.dropped==0 && g.queuedDrop==null,"closing inventory cancels a queued drag");
        release(85);view.inventoryObjects[10]=new PackRow{Inventory=g.bag.inventory};g.CompleteDrop();
        Assert(g.dropped==0,"replacing the dragged stack cancels even at the same count");
        view.inventoryObjects[10]=row;
        release(85);g.CompleteDrop();
        Assert(g.dropped==10 && g.queuedDrop==null,"clear side drag dispatches the selected material");
        g.dropped=0;release(85);g.CompleteDrop();
        Assert(g.dropped==0,"pending host confirmation rejects another drag");
        g.TradeReply(Op.Trade,true);g.TradeStateReceived();
        Assert(g.TradePending,"unrelated result and older snapshot cannot unlock pending drop");
        g.TradeReply(Op.Drop,true);release(85);g.CompleteDrop();
        Assert(g.dropped==0 && g.TradePending,"drop receipt waits for updated host stock");
        g.TradeStateReceived();
        Assert(!g.TradePending,"first post-receipt snapshot unlocks the next action");
    }
    static void TableTests(Plugin h,Plugin g,Action<int> pump){
        var key=new TapHold();
        Func<bool,float,bool,int> step=(down,at,hold)=>key.Step(down,at,hold);
        Assert(step(true,0,true)==0 && step(false,.1f,true)==0,"a key already held when the prompt appears does nothing");
        Assert(step(true,1,false)==1 && step(true,3,false)==0 && step(false,3.1f,false)==0,"without materials the key opens at once and only once");
        Assert(step(true,4,true)==0 && step(false,4.2f,true)==1,"a short tap opens the window");
        Assert(step(true,5,true)==0 && step(true,5.25f,true)==0 && key.Progress>.45f && key.Progress<.55f && step(true,5.5f,true)==2 &&
            step(true,9,true)==0 && step(false,9.1f,true)==0,"holding hands over exactly once and shows progress");
        step(true,10,true);
        Assert(step(true,10.6f,false)==0 && step(false,10.7f,false)==1,"a request that ends mid-hold falls back to opening the window");
        step(true,11,true);key.Reset();
        Assert(step(true,12,true)==0 && step(false,12.1f,true)==0,"a reset forgets the current press");

        h.Select();
        int hostWood=h.bag.inventory.GetAmount(10),guestWood=((Bag)h.pouch).GetAmount(10);
        h.bag.inventory.ChangeAmount(40,25,false);((Bag)h.pouch).ChangeAmount(41,3,false);h.nextState=0;pump(9);
        Action<int> run=n=>{for(int i=0;i<n;i++){pump(1);h.Select();h.TableStep(Time.unscaledTime);g.Select();g.TableStep(Time.unscaledTime);}};
        bool ui=false;h.Select();h.tableHold=0;HoldControls(ref ui);
        Assert(!ui && !h.nativeUi,"closed window leaves the game's controls alone");
        h.Select();Assert(h.OpenTable(Time.unscaledTime) && !h.OpenTable(Time.unscaledTime),"window opens once");
        HoldControls(ref ui);Assert(ui && !h.nativeUi,"open window holds movement and frees the cursor");
        Assert(h.offer==null,"opening the window alone bothers nobody");
        Assert(!h.TableAccept(0,0) && !h.TablePut(77,true,false),"nothing to accept and nothing to add from an empty stack");
        Assert(h.TablePut(40,true,false) && h.TablePut(40,true,false) && h.TablePut(40,true,false) && h.TableAmount(40)==3 && h.offer==null,"quick clicks add up before they are sent");
        run(4);
        Assert(h.offer!=null && h.offer.host[40]==3 && h.offer.rev==1,"three clicks travel as one change");
        h.Select();h.tableStep=1;h.TablePut(40,true,false);run(3);
        Assert(h.offer.host[40]==13,"the larger step adds ten");
        h.Select();h.TablePut(40,true,true);run(3);
        Assert(h.offer.host[40]==25 && !h.TablePut(40,true,true),"Shift adds the stack and no more than the stack");
        h.Select();h.TablePut(40,false,false);h.tableStep=0;run(3);
        Assert(h.offer.host[40]==15,"clicking the offer takes items back");
        run(6);
        g.Select();Assert(g.OpenTable(Time.unscaledTime),"guest opens the window on the same deal");
        // Wait out the pause after opening, so only the unsent clicks can refuse.
        run(6);g.Select();
        g.TablePut(41,true,false);g.TablePut(41,true,false);
        Assert(!g.TableAccept(g.offer.id,g.offer.rev),"cannot accept while own clicks are still on the way");
        run(1);
        Assert(g.TableAmount(41)==2,"own clicks stay visible while waiting for the host");
        run(12);
        Assert(h.offer.guest[41]==2 && g.offer.guest[41]==2 && g.TableAmount(41)==2 && !g.TradePending,"guest clicks reach the host");
        h.Select();int id=h.offer.id,rev=h.offer.rev;
        Assert(!h.TableAccept(id,rev-1) && h.TableAccept(id,rev) && h.offer.hostReady && !h.TableAccept(id,rev),"accept counts once and only for the terms on screen");
        run(10);
        g.Select();g.TablePut(41,true,false);
        for(int i=0;i<15 && h.offer.guest[41]!=3;i++)run(1);
        h.Select();
        Assert(!h.offer.hostReady && h.offer.guest[41]==3 && !h.TableAccept(h.offer.id,h.offer.rev),"changed terms clear the acceptance and pause Accept");
        run(12);
        h.Select();Assert(h.TableAccept(h.offer.id,h.offer.rev),"accept works again after a moment");
        run(10);
        g.Select();Assert(g.TableAccept(g.offer.id,g.offer.rev),"guest accepts from the window");
        run(12);
        Assert(h.offer==null && g.offer==null && h.bag.inventory.GetAmount(41)==3 && h.bag.inventory.GetAmount(40)==10 && g.bag.inventory.GetAmount(40)==15 && g.bag.inventory.GetAmount(41)==0,"the swap completes for both players");
        Assert(h.tableNote=="Trade complete" && g.tableNote=="Trade complete" && h.tableOpen,"both windows say so and stay open");
        h.Select();h.TablePut(40,true,false);run(12);
        g.Select();Assert(g.TableCancel() && !g.tableOpen && !g.TableCancel(),"cancel closes the window");
        run(12);
        Assert(h.offer==null && h.tableNote=="Trade closed" && h.bag.inventory.GetAmount(40)==10,"the other player is told and keeps everything");
        // Nine kinds do not fit.
        for(int i=50;i<59;i++)h.bag.inventory.ChangeAmount(i,1,false);
        h.Select();int put=0;for(int i=50;i<59;i++)if(h.TablePut(i,true,false))put++;
        Assert(put==8 && h.tableNote.Contains("8"),"a ninth kind is refused with a reason");
        run(3);
        Assert(h.offer.host.Count==8,"eight kinds travel in one message");
        h.Select();h.CloseTable(Time.unscaledTime);
        Assert(h.offer!=null,"closing the window keeps the deal open");
        ui=false;HoldControls(ref ui);Assert(ui,"the Esc that closed the window does not open the pause menu");
        Time.unscaledTime+=.3f;ui=false;HoldControls(ref ui);Assert(!ui,"controls return right after");
        ui=true;HoldControls(ref ui);Assert(ui && h.nativeUi,"native windows are still reported");
        h.offer=null;h.nativeUi=false;
        for(int i=50;i<59;i++)h.bag.inventory.ChangeAmount(i,-1,false);

        // Holding the key beside a partner who builds.
        h.askSite=null;g.Select();
        h.machine.recipes.AllRecipes[0].input=g.machine.recipes.AllRecipes[0].input=new[]{new Job.Ingredient{item=new StorageItem{id=40},amount=12}};
        h.machine.CurrentRecipe=h.machine.recipes.AllRecipes[0];g.machine.CurrentRecipe=g.machine.recipes.AllRecipes[0];
        h.box.extra=h.machine;h.askSite=h.box;h.askUntil=Time.unscaledTime+100;h.askAt=0;h.nextState=0;
        pump(15);g.Select();
        Assert(g.helpSite==42 && g.HelpGift().Count==1 && g.HelpGift()[0].count==2,"guest sees that two are missing");
        Assert(g.HandOver() && !g.HandOver(),"one hold sends one hand-over");
        pump(15);
        Assert(h.bag.inventory.GetAmount(40)==12 && g.bag.inventory.GetAmount(40)==13 && g.commerceNotice=="Materials handed over" && !g.TradePending,"materials arrive without a trade");
        g.Select();Assert(!g.HandOver() && g.helpSite==0,"nothing more to give afterwards");
        h.Select();h.ResetHelp();g.ResetHelp();h.box.extra=null;h.machine.CurrentRecipe=g.machine.CurrentRecipe=null;
        // Restore the stock the remaining checks expect.
        h.Select();
        foreach(int i in new[]{40,41}){h.bag.inventory.ChangeAmount(i,-h.bag.inventory.GetAmount(i),false);if(((Bag)h.pouch).GetAmount(i)>0)((Bag)h.pouch).ChangeAmount(i,-((Bag)h.pouch).GetAmount(i),false);}
        h.nextState=0;pump(12);
        Assert(h.bag.inventory.GetAmount(10)==hostWood && ((Bag)h.pouch).GetAmount(10)==guestWood,"window checks conserve the other stock");
    }
    public static void TradeSuite(){
        var h=new Plugin(true);var g=new Plugin(false);
        Action<int> pump=n=>{for(int i=0;i<n;i++){Time.unscaledTime+=.1f;h.Tick();g.Tick();}};
        Action<Plugin> render=p=>{p.Select();p.DrawTrade(Time.unscaledTime);};
        try{
            pump(40);g.Select();g.guestLock=g.loadingGuest=true;string tmp=null;
            if(RouteSlot("save0",ref tmp))throw new Exception();
            g.player=new Player{extra=g.bag};Entered();pump(15);
            var ui=h.Panel(6);
            Assert(ui.Find("EMPTY BACKPACK")!=null && ui.Find("BACK").interactable,"empty trade page retains a clickable native Back");
            ui.Click("BACK");
            Assert(ui.Buttons.All(b=>b.Restored),"Back restores original listeners, labels, input flags and styling");
            h.Select();h.page=MenuPage.Trade;PauseClosing(ui);
            Assert(h.page==MenuPage.Game,"closing pause before Trade draws cancels the pending page");
            h.page=MenuPage.Trade;ui.continueGame.label.gameObject.activeInHierarchy=false;
            var caption=new Label{text="Visible"};ui.continueGame.gameObject.caption=caption;
            render(h);
            Assert(caption.enabled && caption.text=="BACK" && ui.continueGame.label.text=="Continue","Back binds the visible caption even with a hidden text child");
            h.RestoreTrade();
            Assert(!caption.enabled && caption.text=="Visible","caption and disabled state restored on exit");
            h.bag.inventory.ChangeAmount(10,4,false);
            for(int i=11;i<28;i++)h.bag.inventory.ChangeAmount(i,1,false);
            pump(10);
            ui=h.Panel(6);pump(5);render(h);
            ui.Click("CHANGE");ui.Click("DROP ONE");
            Assert(h.dropped==0,"navigation disarms all old sibling commands before redraw");
            ui.load.gameObject.activeInHierarchy=false;render(h);
            Assert(ui.load.Restored && ui.Find("OFFER").interactable,"hiding Load rebinds the visible pause buttons");
            ui.load.gameObject.activeInHierarchy=true;render(h);
            Assert(ui.load.onClick!=ui.load.original,"revealed Load cannot execute a vanilla action on Trade");
            h.Select();PauseClosing(ui);
            Assert(ui.Buttons.All(b=>b.Restored) && h.page==MenuPage.Game,"pause close restores all rebound buttons");
            foreach(int slots in new[]{4,5,6}){
                ui=h.Panel(slots);ui.Click("CHANGE");render(h);
                ui.Click("NEXT");render(h);
                ui.Click("Wood "+(10+slots-2));render(h);
                Assert(ui.Find("CHANGE")!=null && ui.Find("DROP ONE")!=null && ui.Find("BACK")!=null,"multi-item bag paginates inside "+slots+" native controls");
                ui.Click("BACK");Assert(ui.Buttons.All(b=>b.Restored),"hidden pause buttons remain intact with "+slots+" controls");
                h.tradeItem=10;
            }
            // Draw, wait out the arming delay, draw again and press.
            Action<Plugin,PauseStub,string> press=(p,view,title)=>{render(p);pump(9);render(p);p.Select();view.Click(title);pump(9);render(p);};
            ui=h.Panel(5);var other=g.Panel(6);
            press(h,ui,"OFFER");
            Assert(ui.Find("1 OF 4")!=null && ui.Find("OFFER  1")!=null,"amount starts at one");
            press(h,ui,"MORE");
            Assert(ui.Find("2 OF 4")!=null,"amount steps through half and all");
            press(h,ui,"MORE");
            press(h,ui,"OFFER  4");
            Assert(h.offer!=null && h.offer.host[10]==4 && ui.Find("YOU GIVE  4")!=null && ui.Find("YOU GET  NOTHING")!=null,"offer page lists both sides");
            press(h,ui,"ACCEPT");
            Assert(ui.Find("WAITING FOR PARTNER")!=null && h.bag.inventory.GetAmount(10)==4,"own acceptance waits for the partner");
            render(g);pump(9);render(g);
            Assert(other.Find("YOU GET  4")!=null && other.Find("PARTNER IS READY")!=null && g.bag.inventory.TotalAmount==0,"host offer displayed without spending or autofiring Accept");
            Assert(!h.MergePouch(),"pending offer blocks stale merge confirmation");
            press(g,other,"ACCEPT");
            Assert(h.bag.inventory.GetAmount(10)==0 && g.bag.inventory.GetAmount(10)==4,"guest acceptance via native button transfers one stack");
            // A real swap, bargained from both menus.
            press(g,other,"OFFER");press(g,other,"OFFER  1");press(g,other,"ACCEPT");
            Assert(h.offer!=null && h.offer.guestReady,"guest offer and acceptance reach the host");
            render(h);press(h,ui,"CHANGE");press(h,ui,"Wood 11");press(h,ui,"ADD  1");
            Assert(!h.offer.guestReady && h.offer.host[11]==1,"adding a return gift withdraws the guest's acceptance");
            render(h);var stale=ui.Find("ACCEPT");
            h.Select();h.ApplyTrade(false,TradeCmd.Offer,h.offer.id,0,new TradeLine(10,2,4));
            stale.onClick.Invoke();
            Assert(!h.offer.hostReady,"a click on terms that just changed accepts nothing");
            press(h,ui,"ACCEPT");render(g);press(g,other,"ACCEPT");
            Assert(h.bag.inventory.GetAmount(10)==2 && g.bag.inventory.GetAmount(10)==2 && g.bag.inventory.GetAmount(11)==1 && h.bag.inventory.GetAmount(11)==0,"guest offer and host acceptance conserve stock");
            // Restore the stock the remaining checks expect.
            h.Select();h.bag.inventory.ChangeAmount(10,-1,false);((Bag)h.pouch).ChangeAmount(10,1,false);((Bag)h.pouch).ChangeAmount(11,-1,false);h.nextState=0;pump(9);
            foreach(int slots in new[]{4,5,6}){
                ui=h.Panel(slots);h.Select();
                h.ApplyTrade(true,TradeCmd.Offer,0,0,new TradeLine(12,1,1));render(h);pump(9);render(h);
                Assert(ui.Find("ACCEPT").interactable && ui.Find("CANCEL").interactable && ui.Find("GIVE").interactable && ui.Find("BACK")!=null,"deal page fits "+slots+" native controls");
                press(h,ui,"CANCEL");
                Assert(h.offer==null,"cancel closes the deal with "+slots+" controls");
            }
            TableTests(h,g,pump);
            // The partner stands at a blueprint that still needs two of item 10.
            g.Select();
            g.machine.recipes.AllRecipes[0].input=new[]{new Job.Ingredient{item=new StorageItem{id=10},amount=2}};
            g.machine.CurrentRecipe=g.machine.recipes.AllRecipes[0];
            // The host's machine state is authoritative and reaches the guest.
            h.machine.recipes.AllRecipes[0].input=g.machine.recipes.AllRecipes[0].input;
            h.machine.CurrentRecipe=h.machine.recipes.AllRecipes[0];
            g.helpSite=42;g.helpAsset=Model(g.machine);g.helpUntil=Time.unscaledTime+60;g.helpShort[10]=2;
            foreach(int slots in new[]{4,5,6}){
                other=g.Panel(slots);
                press(g,other,"GIVE FOR BUILD");
                h.Select();
                Assert(h.offer!=null && h.offer.guest.Count==1 && h.offer.guest[10]==2 && h.offer.host.Count==0 && !h.offer.guestReady,
                    "one press offers exactly the missing materials with "+slots+" controls");
                press(g,other,"CANCEL");
                Assert(h.offer==null && g.offer==null,"the gift can be withdrawn with "+slots+" controls");
            }
            g.Select();g.ClearHelp();g.machine.CurrentRecipe=h.machine.CurrentRecipe=null;other=g.Panel(6);
            render(g);pump(9);render(g);
            Assert(!other.Buttons.Any(b=>b.gameObject.activeInHierarchy && b.label.text.Contains("GIVE FOR BUILD")),"no gift button without a request");
            var old=g.bins[-2].Inventory;
            Assert(g.bag.inventory.GetAmount(10)==3,"guest stock ready for stale click checks");
            var replacement=new Bag();replacement.ChangeAmount(10,3,false);g.bins[-2].Inventory=replacement;
            other.Click("DROP ONE");g.bins[-2].Inventory=old;
            Assert(g.dropped==0,"replacement backpack with identical stock cannot receive an old click");
            render(g);
            g.bag.inventory.ChangeAmount(10,-1,false);
            other.Click("DROP ONE");Assert(g.dropped==0,"stale selection after inventory change cannot drop a different quantity");
            pump(10);render(g);pump(6);render(g);other.Click("DROP ONE");
            Assert(g.dropped==10,"Drop One passes the selected item to the world action");
            ReleaseTests(g);
            var retained=other.Find("DROP ONE").onClick;
            g.RestoreTrade();g.dropped=0;retained.Invoke();
            Assert(g.dropped==0 && other.Buttons.All(b=>b.Restored),"closing Trade invalidates retained button events");
            h.Select();h.offer=new Offer{id=77,until=Time.unscaledTime-1};h.offer.host.Add(10,1);
            render(h);
            Assert(h.offer==null && ui.Find("DROP ONE")!=null,"expired offer clears without waiting for a network tick");
            Assert(!h.ApplyTrade(true,TradeCmd.Offer,77,0,new TradeLine(10,1,1)),"stale offer token cannot start another offer");
            h.RestoreTrade();ui=new PauseStub(6);h.menuOwner=ui;ui.options.broken=true;
            bool failed=false;try{render(h);}catch(Exception){failed=true;}
            Assert(failed && ui.Buttons.All(b=>b.Restored),"mid-bind failure restores every native pause control");
            foreach(int x in new[]{460,461,1000,1579,1580})
                if(!OnPanel(x,500,460,1580,180,880))throw new Exception("Unsafe release");
            Assert(!OnPanel(459,500,460,1580,180,880) && !OnPanel(1581,500,460,1580,180,880) &&
                !OnPanel(1000,881,460,1580,180,880) && !OnPanel(1000,179,460,1580,180,880),"every panel edge is exact");
            Assert(InsideWindow(0,0,1920,1080) && !InsideWindow(-1,5,1920,1080) && !InsideWindow(5,1080,1920,1080) &&
                !InsideWindow(0,0,0,0),"off-window releases cancel");
            object w=g.wire,bg=g.bag.inventory;
            Assert(CanRelease(w,w,3,3,bg,bg,3,3,false,false) && !CanRelease(w,h.wire,3,3,bg,bg,3,3,false,false) &&
              !CanRelease(w,w,3,4,bg,bg,3,3,false,false) && !CanRelease(w,w,3,3,bg,h.bag.inventory,3,3,false,false) &&
              !CanRelease(w,w,3,3,bg,bg,3,1,false,false) && !CanRelease(w,w,3,3,bg,bg,3,3,true,false) &&
              !CanRelease(w,w,3,3,bg,bg,3,3,false,true),"queued drop pins session, bag, epoch, count and pending actions");
        }finally{g.Select();g.Disconnect();h.Select();h.Disconnect();}
    }
}
