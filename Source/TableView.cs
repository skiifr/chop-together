using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using Object=UnityEngine.Object;

// Draws the picture trade window, the prompt beside the partner and the card
// with what they offer or still need. Pictures, font and names come from the
// installed game. A failure turns only this view off. Esc, then Trade remains.
public partial class Plugin {
    // In a class of its own, so nothing here can stop the plugin from loading.
    static class Look {
        internal static readonly Color Panel=new Color(.114f,.122f,.169f,.94f),Slot=new Color(1,1,1,.1f),
            Ring=new Color(1,1,1,.16f),Yellow=new Color(1,.78f,.29f,1),Green=new Color(.38f,.74f,.27f,1),
            Muted=new Color(.73f,.75f,.82f,1),Accept=new Color(.31f,.62f,.21f,1),Cancel=new Color(.76f,.23f,.17f,1),
            Step=new Color(.25f,.28f,.38f,1),Clear=new Color(1,1,1,0);
    }
    static Type UiType(string name){return Type.GetType("UnityEngine."+name+", UnityEngine.UI",true);}
    // Places by the top left corner, in 1280 x 720 units.
    static RectTransform Place(GameObject go,Transform parent,float x,float y,float w,float h){
        var rect=go.transform as RectTransform;
        if(!rect)rect=go.AddComponent<RectTransform>();
        rect.SetParent(parent,false);
        rect.localScale=Vector3.one;
        rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
        rect.anchoredPosition=new Vector2(x,-y);rect.sizeDelta=new Vector2(w,h);
        return rect;
    }
    sealed class Panel {
        internal GameObject go;
        internal RectTransform rect;
        internal Component image;
        Color color;
        internal Panel(Transform parent,string name,float x,float y,float w,float h,Color fill,Sprite sprite,bool hit=false){
            go=new GameObject(name);rect=Place(go,parent,x,y,w,h);
            image=go.AddComponent(UiType("UI.Image"));
            if(sprite){
                Set(image,"sprite",sprite);
                Set(image,"type",Enum.Parse(Prop(image,"type").GetType(),"Sliced"));
            }
            Set(image,"raycastTarget",hit);
            color=fill;Set(image,"color",fill);
        }
        internal void Tint(Color next){if(color==next)return;color=next;Set(image,"color",next);}
        internal void Show(bool on){if(go.activeSelf!=on)go.SetActive(on);}
    }
    sealed class Caption {
        internal readonly GameObject go;
        readonly Component text;
        string shown;
        Color color=Color.white;
        internal Caption(Component template,Transform parent,float x,float y,float w,float h,float size,string align){
            go=Object.Instantiate(template.gameObject);go.name="Text";
            Place(go,parent,x,y,w,h);
            text=go.GetComponent(template.GetType());
            PrepareText(text);SetHitTarget(text,false);
            Set(text,"alignment",Enum.Parse(Prop(text,"alignment").GetType(),align));
            Set(text,"fontSizeMax",size);Set(text,"fontSizeMin",Mathf.Min(9f,size));
            Set(text,"color",color);
            go.SetActive(true);Write("");
        }
        internal void Write(string value){if(shown==value)return;shown=value;Set(text,"text",value);}
        internal void Write(string value,Color tint){Write(value);if(color!=tint){color=tint;Set(text,"color",tint);}}
    }
    sealed class PressBox {
        internal readonly Panel panel;
        internal readonly Component button;
        internal readonly Caption caption;
        internal Action action;
        internal PressBox(Plugin owner,Component template,Transform parent,float x,float y,float w,float h,Color fill,Sprite sprite,float size){
            panel=new Panel(parent,"Button",x,y,w,h,fill,sprite,true);
            button=Clickable(panel,()=>{var a=action;if(a!=null && Application.isFocused)owner.TableClick(a);});
            if(size>0)caption=new Caption(template,panel.rect,8,0,w-16,h,size,"Center");
        }
    }
    static Component Clickable(Panel panel,UnityAction click){
        var button=panel.go.AddComponent(UiType("UI.Button"));
        Set(button,"targetGraphic",panel.image);
        ((UnityEvent)Prop(button,"onClick")).AddListener(click);
        return button;
    }
    sealed class ItemSlot {
        internal readonly Panel panel;
        internal readonly PressBox press;
        internal int item;
        readonly Panel ring,icon;
        readonly Caption count;
        internal ItemSlot(Plugin owner,Component template,Transform parent,float x,float y,bool click){
            const float size=74;
            if(click){press=new PressBox(owner,template,parent,x,y,size,size,Look.Slot,owner.roundFill,0);panel=press.panel;}
            else panel=new Panel(parent,"Slot",x,y,size,size,Look.Slot,owner.roundFill);
            icon=new Panel(panel.rect,"Icon",11,9,52,52,Color.white,null);
            Set(icon.image,"preserveAspect",true);icon.Show(false);
            ring=new Panel(panel.rect,"Ring",0,0,size,size,Look.Ring,owner.roundRing);
            count=new Caption(template,panel.rect,4,48,64,24,17,"Right");
        }
        internal void Draw(Plugin owner,int id,int amount,Color edge,Action click){
            if(item!=id){
                item=id;
                var sprite=id==0?null:owner.ItemSprite(id);
                icon.Show(sprite);
                if(sprite)Set(icon.image,"sprite",sprite);
            }
            // Without a picture, the name has to do.
            count.Write(id==0?"":owner.ItemSprite(id)?amount.ToString():amount+" "+owner.ItemName(id));
            ring.Tint(edge);
            if(press!=null)press.action=click;
        }
    }
    sealed class TradeWindow {
        internal GameObject root;
        internal Panel getRing,giveRing;
        internal Caption time,giveState,getState,status;
        internal readonly List<ItemSlot> give=new List<ItemSlot>(),get=new List<ItemSlot>(),bag=new List<ItemSlot>();
        internal PressBox accept,cancel,step,page;
    }
    sealed class NearCard {
        internal GameObject root;
        internal RectTransform area;
        internal Panel card,prompt,fill;
        internal Caption title,line,key,action,tap;
        internal readonly List<ItemSlot> slots=new List<ItemSlot>();
    }
    TradeWindow window;
    NearCard near;
    Texture2D fillTexture,ringTexture;
    Sprite roundFill,roundRing;
    readonly Dictionary<int,Sprite> itemSprites=new Dictionary<int,Sprite>();
    readonly Dictionary<int,string> itemNames=new Dictionary<int,string>();
    readonly TapHold tradeTap=new TapHold();
    bool tableBroken,tableEsc,cardShown,tableFocus;
    Component pointerInput;
    float nextNear;
    bool nearPartner;
    List<TradeLine> nearGift=new List<TradeLine>();
    SortedDictionary<int,int> nearNeed=new SortedDictionary<int,int>();

    // White rounded shapes, tinted by each Image and stretched from the middle.
    static Sprite Rounded(bool ring,out Texture2D texture){
        const int size=32;const float radius=10,line=2.2f;
        texture=new Texture2D(size,size,TextureFormat.RGBA32,false);
        texture.wrapMode=TextureWrapMode.Clamp;texture.hideFlags=HideFlags.HideAndDontSave;
        var pixels=new Color[size*size];
        for(int y=0;y<size;y++)for(int x=0;x<size;x++){
            float dx=Mathf.Max(0,Mathf.Abs(x+.5f-size/2f)-(size/2f-radius)),dy=Mathf.Max(0,Mathf.Abs(y+.5f-size/2f)-(size/2f-radius));
            float edge=dx>0 && dy>0?radius-Mathf.Sqrt(dx*dx+dy*dy):Mathf.Min(size/2f-Mathf.Abs(x+.5f-size/2f),size/2f-Mathf.Abs(y+.5f-size/2f));
            float alpha=Mathf.Clamp01(edge+.5f);
            if(ring)alpha*=Mathf.Clamp01(line-edge+.5f);
            pixels[y*size+x]=new Color(1,1,1,alpha);
        }
        texture.SetPixels(pixels);texture.Apply(false,true);
        var sprite=Sprite.Create(texture,new Rect(0,0,size,size),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect,new Vector4(12,12,12,12));
        sprite.hideFlags=HideFlags.HideAndDontSave;
        return sprite;
    }
    object ItemData(int id){
        var item=(Component)Call(Field(player.GetComponent(inventoryType),"assetService"),"GetItemPrefab",id);
        return item?Field(item,"ui"):null;
    }
    Sprite ItemSprite(int id){
        Sprite sprite;
        if(itemSprites.TryGetValue(id,out sprite))return sprite;
        try{var ui=ItemData(id);if(ui!=null)sprite=Field(ui,"image") as Sprite;}
        catch(Exception e){Logger.LogWarning("Item picture "+id+": "+e.GetBaseException().Message);}
        itemSprites[id]=sprite;
        return sprite;
    }
    string ItemName(int id){
        string name;
        if(itemNames.TryGetValue(id,out name))return name;
        try{
            var words=Field(hudOwner,"localizationService");
            // Get(int,LocaOverride[]) has overloads for other key types.
            foreach(var get in words.GetType().GetMethods()){
                var needs=get.GetParameters();
                if(get.Name!="Get" || needs.Length!=2 || needs[0].ParameterType!=typeof(int))continue;
                name=get.Invoke(words,new object[]{Convert.ToInt32(Field(ItemData(id),"name")),null}) as string;
                break;
            }
        }catch(Exception e){Logger.LogWarning("Item name "+id+": "+e.GetBaseException().Message);}
        if(string.IsNullOrEmpty(name))name=TradeName(id);
        itemNames[id]=name;
        return name;
    }
    GameObject Layer(string name,int order,bool clicks){
        var root=new GameObject(name);
        var canvas=root.AddComponent<Canvas>();
        canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=order;
        var scaler=root.AddComponent(UiType("UI.CanvasScaler"));
        Set(scaler,"uiScaleMode",Enum.Parse(Prop(scaler,"uiScaleMode").GetType(),"ScaleWithScreenSize"));
        Set(scaler,"referenceResolution",new Vector2(1280,720));
        Set(scaler,"screenMatchMode",Enum.Parse(Prop(scaler,"screenMatchMode").GetType(),"Expand"));
        if(clicks)root.AddComponent(UiType("UI.GraphicRaycaster"));
        Object.DontDestroyOnLoad(root);
        return root;
    }
    Component ViewTemplate(){
        if(!roundFill)roundFill=Rounded(false,out fillTexture);
        if(!roundRing)roundRing=Rounded(true,out ringTexture);
        return (Component)Field(hudOwner,"moneyValue");
    }
    const int Pitch=86; // Ten slots span the panel exactly.
    void BuildWindow(){
        var text=ViewTemplate();
        var w=new TradeWindow();window=w;
        w.root=Layer("Chop Together trade window",400,true);
        var shade=new Panel(w.root.transform,"Shade",0,0,0,0,new Color(.05f,.06f,.1f,.45f),null,true);
        shade.rect.anchorMin=Vector2.zero;shade.rect.anchorMax=Vector2.one;shade.rect.sizeDelta=Vector2.zero;
        var body=new Panel(w.root.transform,"Trade",0,0,900,566,Look.Panel,roundFill,true);
        body.rect.anchorMin=body.rect.anchorMax=body.rect.pivot=new Vector2(.5f,.5f);
        body.rect.anchoredPosition=Vector2.zero;
        var at=body.rect;
        new Caption(text,at,26,16,300,34,24,"Left").Write("TRADE");
        w.time=new Caption(text,at,474,16,400,34,17,"Right");
        w.giveRing=new Panel(at,"Mine",16,56,424,212,Look.Clear,roundRing);
        w.getRing=new Panel(at,"Theirs",460,56,424,212,Look.Clear,roundRing);
        new Caption(text,at,26,64,140,26,17,"Left").Write("YOU GIVE");
        new Caption(text,at,470,64,140,26,17,"Left").Write("YOU GET");
        w.giveState=new Caption(text,at,170,64,260,26,16,"Right");
        w.getState=new Caption(text,at,614,64,260,26,16,"Right");
        for(int i=0;i<Offer.Lines;i++){
            float x=i%4*Pitch,y=94+i/4*83;
            w.give.Add(new ItemSlot(this,text,at,26+x,y,true));
            w.get.Add(new ItemSlot(this,text,at,470+x,y,false));
        }
        new Caption(text,at,26,278,700,26,16,"Left").Write("YOUR BAG  ·  Click adds, Shift + click adds all. Click above to take back",Look.Muted);
        w.page=new PressBox(this,text,at,764,276,110,28,Look.Step,roundFill,15);
        for(int i=0;i<BagSlots;i++)w.bag.Add(new ItemSlot(this,text,at,26+i%10*Pitch,310+i/10*83,true));
        w.step=new PressBox(this,text,at,26,496,150,48,Look.Step,roundFill,17);
        w.status=new Caption(text,at,190,496,330,48,17,"Left");
        w.cancel=new PressBox(this,text,at,534,496,164,48,Look.Cancel,roundFill,18);
        w.accept=new PressBox(this,text,at,710,496,164,48,Look.Accept,roundFill,18);
        w.root.SetActive(false);
    }
    void BuildNear(){
        var text=ViewTemplate();
        var n=new NearCard();near=n;
        n.root=Layer("Chop Together trade prompt",20,false);
        n.area=(RectTransform)n.root.transform;
        n.card=new Panel(n.area,"Card",0,0,360,146,Look.Panel,roundFill);
        n.title=new Caption(text,n.card.rect,14,8,332,24,17,"Left");
        n.line=new Caption(text,n.card.rect,14,114,332,24,15,"Left");
        for(int i=0;i<4;i++)n.slots.Add(new ItemSlot(this,text,n.card.rect,14+i*83,36,false));
        n.prompt=new Panel(n.area,"Prompt",0,0,420,44,Look.Panel,roundFill);
        n.prompt.rect.anchorMin=n.prompt.rect.anchorMax=n.prompt.rect.pivot=new Vector2(.5f,0);
        n.fill=new Panel(n.prompt.rect,"Progress",0,0,0,44,new Color(.38f,.74f,.27f,.45f),roundFill);
        var keyBox=new Panel(n.prompt.rect,"Key",12,8,30,28,Color.white,roundRing);
        n.key=new Caption(text,keyBox.rect,0,0,30,28,16,"Center");
        n.action=new Caption(text,n.prompt.rect,52,0,356,44,17,"Left");
        n.tap=new Caption(text,n.prompt.rect,52,29,356,20,13,"Left");
        n.root.SetActive(false);
    }
    void DropTable(){
        if(tableOpen)CloseTable(Time.unscaledTime);
        if(window!=null && window.root)Object.Destroy(window.root);
        if(near!=null && near.root)Object.Destroy(near.root);
        window=null;near=null;pointerInput=null;cardShown=false;
        itemSprites.Clear();itemNames.Clear();
        foreach(Object made in new Object[]{roundFill,roundRing,fillTexture,ringTexture})if(made)Object.Destroy(made);
        roundFill=roundRing=null;fillTexture=ringTexture=null;
    }
    void TableClick(Action action){
        try{action();}
        catch(Exception e){TableFailed(e);}
    }
    void TableFailed(Exception e){
        Logger.LogWarning("Trade window stopped. Use Esc, then Trade. "+e);
        try{DropTable();}catch(Exception again){Logger.LogWarning(again.GetBaseException().Message);}
        tableOpen=false;tableBroken=true;
    }
    void TableTick(float now){
        if(tableBroken)return;
        try{
            bool world=!hidden && !atMenu && !atPause && player && Playing && splitBags && hudOwner;
            if(!world){
                if(tableOpen)CloseTable(now);
                tradeTap.Reset();nearPartner=false;
                ShowWindow(false);ShowNear(false);
                if(!player && (window!=null || near!=null))DropTable();
                return;
            }
            bool down=Application.isFocused && GetAsyncKeyState(tradeKey[0])<0;
            if(tableOpen){
                // Another native window took over, for example the inventory.
                if(nativeUi || Press(0x1B,ref tableEsc) || tradeTap.Step(down,now,false)==1)CloseTable(now);
                else TableStep(now);
                ShowNear(false);ShowWindow(tableOpen);
                if(tableOpen)DrawTable(now);
                return;
            }
            ShowWindow(false);
            if(nativeUi || Cursor.lockState!=CursorLockMode.Locked || !hudOwner.gameObject.activeInHierarchy){
                tradeTap.Reset();ShowNear(false);return;
            }
            if(now>=nextNear){
                nextNear=now+.1f;
                nearPartner=PartnerInFront();
                nearNeed=nearPartner?HelpMissing():new SortedDictionary<int,int>();
                nearGift=nearNeed.Count==0?new List<TradeLine>():HelpGift();
            }
            int press=tradeTap.Step(down,now,nearPartner && nearGift.Count!=0 && TradeReady && !TradePending);
            if(press==2){HandOver();nextNear=0;}
            else if(press==1 && (nearPartner || offer!=null) && OpenTable(now)){
                tableEsc=true;tableFocus=true;ShowNear(false);return;
            }
            ShowNear(nearPartner && TradeReady);
            if(near!=null && near.root.activeSelf)DrawNear();
        }catch(Exception e){TableFailed(e);}
    }
    const float TalkReach=4;
    bool PartnerInFront(){
        if(!Live || !hudCamera)return false;
        var them=avatar?avatar.transform.position:remote;
        if(avatar && !avatar.activeSelf || Vector3.Distance(player.transform.position,them)>TalkReach)return false;
        var eye=hudCamera.transform;
        return Vector3.Dot(eye.forward,(them+Vector3.up*1.1f-eye.position).normalized)>.82f;
    }
    void ShowWindow(bool on){
        if(on && (window==null || !window.root))BuildWindow();
        if(window!=null && window.root && window.root.activeSelf!=on)window.root.SetActive(on);
    }
    void ShowNear(bool on){
        if(on && (near==null || !near.root))BuildNear();
        if(near!=null && near.root && near.root.activeSelf!=on)near.root.SetActive(on);
        if(!on)cardShown=false;
    }
    void DrawTable(float now){
        var w=window;
        bool host=wire.Host,busy=TradePending || tableDraft.Count!=0;
        bool mine=offer!=null && offer.Ready(host) && tableDraft.Count==0,theirs=offer!=null && offer.Ready(!host) && tableDraft.Count==0;
        int i=0;
        foreach(var line in TableMine()){
            if(i==w.give.Count)break;
            int id=line.Key;
            w.give[i++].Draw(this,id,line.Value,Look.Yellow,()=>TablePut(id,false,ShiftHeld));
        }
        while(i<w.give.Count)w.give[i++].Draw(this,0,0,Look.Ring,null);
        i=0;
        if(offer!=null)foreach(var line in offer.Side(!host))if(i<w.get.Count)w.get[i++].Draw(this,line.Key,line.Value,Look.Ring,null);
        while(i<w.get.Count)w.get[i++].Draw(this,0,0,Look.Ring,null);
        var bag=bins[-2].Inventory;
        var items=TradeKeys(bag);
        items.RemoveAll(k=>Amount(bag,k)<=0);
        int pages=Math.Max(1,(items.Count+BagSlots-1)/BagSlots);
        tablePage=Math.Min(tablePage,pages-1);
        for(i=0;i<BagSlots;i++){
            int at=tablePage*BagSlots+i;
            if(at>=items.Count){w.bag[i].Draw(this,0,0,Look.Ring,null);continue;}
            int id=items[at],put=TableAmount(id);
            // Show what would be left, as if the offer were already handed over.
            w.bag[i].Draw(this,id,Math.Max(0,Amount(bag,id)-put),put>0?Look.Yellow:Look.Ring,()=>TablePut(id,true,ShiftHeld));
        }
        w.page.panel.Show(pages>1);
        w.page.caption.Write("PAGE "+(tablePage+1)+" / "+pages);
        w.page.action=()=>tablePage=(tablePage+1)%pages;
        w.step.caption.Write(tableStep==0?"ADD 1":tableStep==1?"ADD 10":"ADD ALL");
        w.step.action=()=>tableStep=(tableStep+1)%TableSteps.Length;
        w.giveRing.Tint(mine?Look.Green:Look.Clear);w.getRing.Tint(theirs?Look.Green:Look.Clear);
        w.giveState.Write(offer==null?"":mine?"You accepted":"Not accepted",mine?Look.Green:Look.Muted);
        w.getState.Write(offer==null?"":theirs?"Partner accepted":"Not accepted",theirs?Look.Green:Look.Muted);
        w.time.Write(offer==null?"Esc closes":"Ends in "+Math.Max(0,Mathf.CeilToInt(offer.until-now))+" s",Look.Muted);
        w.cancel.caption.Write(offer==null?"CLOSE":"CANCEL TRADE");
        w.cancel.action=()=>TableCancel();
        bool can=offer!=null && !mine && !busy && now>=tableArm && TradeReady;
        int token=offer==null?0:offer.id,rev=offer==null?0:offer.rev;
        w.accept.caption.Write(mine?"ACCEPTED":"ACCEPT");
        w.accept.panel.Tint(can?Look.Accept:Look.Step);
        w.accept.action=can?(Action)(()=>TableAccept(token,rev)):null;
        string over=HoveredItem();
        w.status.Write(now<tableNoteUntil?tableNote:!TradeReady?"Waiting for partner":over??(mine?"Waiting for your partner":""));
        if(tableFocus){tableFocus=false;Call(w.bag[0].press.button,"Select");}
    }
    static bool ShiftHeld {get{return GetAsyncKeyState(0x10)<0;}}
    string HoveredItem(){
        if(!pointerInput)pointerInput=player.GetComponent(playerType.Assembly.GetType("WorldObjects.Player.InteractWithUseable",true));
        if(!pointerInput)return null;
        var pos=(Vector2)Field(Call(Field(pointerInput,"inputService"),"GetCurrentInput"),"pointerScreenPosition");
        foreach(var list in new[]{window.bag,window.give,window.get})foreach(var slot in list)
            if(slot.item!=0 && RectTransformUtility.RectangleContainsScreenPoint(slot.panel.rect,pos))return ItemName(slot.item);
        return null;
    }
    void DrawNear(){
        var n=near;
        bool gift=nearGift.Count!=0;
        n.key.Write(tradeKey);
        n.action.Write(gift?"HOLD TO GIVE "+Listed(nearGift):offer!=null?"OPEN TRADE":"TRADE");
        n.tap.Write(gift?offer!=null?"TAP TO OPEN TRADE":"TAP TO TRADE":"",Look.Muted);
        // One line each, so a long list shrinks instead of wrapping.
        float width=gift?480:offer!=null?190:140,height=gift?54:44;
        n.prompt.rect.sizeDelta=new Vector2(width,height);
        n.prompt.rect.anchoredPosition=new Vector2(0,58);
        ((RectTransform)n.action.go.transform).sizeDelta=new Vector2(width-64,gift?32:44);
        n.fill.Show(tradeTap.Progress>0);
        n.fill.rect.sizeDelta=new Vector2(Mathf.Max(24,width*tradeTap.Progress),height);
        var theirs=offer==null?null:offer.Side(!wire.Host);
        bool need=nearNeed.Count!=0,deal=!need && theirs!=null && (theirs.Count!=0 || offer.Ready(!wire.Host));
        cardShown=need || deal;
        n.card.Show(cardShown);
        if(!cardShown)return;
        n.title.Write(need?FriendName+" needs":FriendName+(offer.Ready(!wire.Host)?" accepted the trade":" wants to trade"));
        int i=0,total=need?nearNeed.Count:theirs.Count;
        foreach(var line in need?nearNeed:theirs){
            if(i==n.slots.Count)break;
            n.slots[i].panel.Show(true);
            n.slots[i++].Draw(this,line.Key,line.Value,need && nearGift.Exists(g=>g.item==line.Key)?Look.Yellow:Look.Ring,null);
        }
        while(i<n.slots.Count)n.slots[i++].panel.Show(false);
        string more=total>n.slots.Count?"  ·  "+(total-n.slots.Count)+" more":"";
        n.line.Write((need?gift?"Yellow: you have these":"You have none of these":"Offered to you")+more,Look.Muted);
        // Beside the partner, never over their face, and always on screen.
        var them=(avatar?avatar.transform.position:remote)+Vector3.up*1.7f;
        var view=hudCamera.WorldToViewportPoint(them+hudCamera.transform.right*.55f);
        float w=n.area.rect.width,h=n.area.rect.height;
        n.card.rect.anchoredPosition=new Vector2(Mathf.Clamp(view.x*w+16,16,Mathf.Max(16,w-376)),-Mathf.Clamp((1-view.y)*h,90,Mathf.Max(90,h-300)));
    }
    string Listed(List<TradeLine> lines){
        string text="";
        for(int i=0;i<lines.Count && i<2;i++)text+=(i==0?"":", ")+lines[i].count+" "+ItemName(lines[i].item);
        return lines.Count>2?text+" +"+(lines.Count-2):text;
    }
}
