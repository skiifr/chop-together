using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

// Use the game's own TMP component, font, outline and player canvas. No
// separate canvas or IMGUI layer. The game owns HUD visibility and scaling.
public partial class Plugin {
    readonly Component[] hudText=new Component[11];
    readonly string[] hudValues=new string[11];
    readonly string[] markerTitles=new string[10],markerValues=new string[10];
    readonly int[] markerMeters=new int[10];
    readonly string[] markerArrows=new string[10];
    Camera hudCamera;
    float nextCamera;
    // One row per action. Reliable replies arrive in order, so an earlier
    // swing's reply must not clear a newer swing's pending indication.
    readonly string[,] actionLabels={
        {"Placing...","Placement accepted","Placement rejected"},
        {"Using tool...","Tool use accepted","Tool use rejected"},
        {"Dropping...","Dropped one","Drop rejected"}
    };
    readonly ActionCue[] cues=new ActionCue[3];
    partial void ActionFeedback(Op op,int state){
        if(state==3){
            Array.Clear(cues,0,cues.Length);
            return;
        }
        int i=op==Op.Place?0:op==Op.Tool?1:op==Op.Drop?2:-1;
        if(i<0)return;
        cues[i].Update(state,Time.unscaledTime);
        nextHud=0;
    }
    Type hudType;
    Component hudOwner;
    RectTransform hudRect;
    float nextHud,findHud;
    bool hudWarned;
    void ClearHud(){
        for(int i=0;i<hudText.Length;i++){
            if(hudText[i]){hudText[i].gameObject.SetActive(false);Object.Destroy(hudText[i].gameObject);}
            hudText[i]=null;hudValues[i]=null;
        }
        hudOwner=null;hudRect=null;hudCamera=null;nextCamera=findHud=nextHud=0;
    }
    void HudLabel(int i,string text,float x=0,float y=0){
        var label=hudText[i];
        if(text==null){if(label && label.gameObject.activeSelf)label.gameObject.SetActive(false);return;}
        if(!label){
            var template=(Component)Field(hudOwner,"moneyValue");
            var clone=Object.Instantiate(template.gameObject,hudRect,false);
            clone.name="Chop Together HUD text "+i;
            hudText[i]=label=clone.GetComponent(template.GetType());hudValues[i]=null;
            PrepareText(label);SetHitTarget(label,false);
            Set(label,"alignment",Enum.Parse(Prop(label,"alignment").GetType(),"Center"));
            Set(label,"fontSizeMax",Mathf.Clamp((float)Prop(template,"fontSize"),14,22));
            var rect=(RectTransform)clone.transform;
            rect.localScale=Vector3.one;
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f);
            rect.sizeDelta=new Vector2(i>=7 && i!=9?Mathf.Min(620,hudRect.rect.width*.9f):230,34);
        }
        if(!label.gameObject.activeSelf)label.gameObject.SetActive(true);
        if(hudValues[i]!=text){Set(label,"text",text);hudValues[i]=text;}
        var target=(RectTransform)label.transform;
        var position=new Vector2(x,y);
        if(target.anchoredPosition!=position)target.anchoredPosition=position;
    }
    void PointLabel(Camera cam,int i,Vector3 pos,string title){
        var v=cam.WorldToViewportPoint(pos);
        bool ping=i!=0;
        if(!ping && (v.z<=0 || v.x<0 || v.y<0 || v.x>1 || v.y>1 || (avatar && !avatar.activeSelf))){
            HudLabel(i,null);return;
        }
        float w=hudRect.rect.width,h=hudRect.rect.height;
        float x=(v.x-.5f)*w,y=(v.y-.5f)*h;
        if(v.z<=0){x=-x;y=-y;if(Mathf.Abs(x)+Mathf.Abs(y)<.01f)y=-1;}
        float mx=Mathf.Max(w*.5f-119,1),my=Mathf.Max(h*.5f-35,1);
        float k=Mathf.Max(Mathf.Abs(x)/mx,Mathf.Abs(y)/my);
        string arrow="";
        if(ping && (v.z<=0 || k>1)){
            x/=Mathf.Max(k,.0001f);y/=Mathf.Max(k,.0001f);
            arrow=Mathf.Abs(x)/mx>Mathf.Abs(y)/my?(x<0?"< ":"> "):(y<0?"v ":"^ ");
        }
        int meters=Mathf.RoundToInt(Vector3.Distance(player.transform.position,pos));
        if(markerMeters[i]!=meters || markerTitles[i]!=title || markerArrows[i]!=arrow){
            markerMeters[i]=meters;markerTitles[i]=title;markerArrows[i]=arrow;
            markerValues[i]=arrow+title+"  "+meters+" m";
        }
        HudLabel(i,markerValues[i],
            Mathf.Clamp(x,-mx,mx),Mathf.Clamp(y,-my,my));
    }
    void HudTick(float now){
        if(now<nextHud)return;
        nextHud=now+.016f;
        try{
            bool game=!hidden && !atMenu && !atPause && player;
            bool warning=guestLock && !Playing && !loadingGuest && player && !atMenu;
            string notice=game?CommerceStatus(now)??AskNotice()??MissedNotice(now):null;
            if(game && notice==null){
                if(now<triggerNoticeUntil)notice=triggerNotice;
                else if(pendingVisits.Count!=0)notice="Waiting for host · Stay in the area";
                else if(Playing)notice=TradeNotice(now);
            }
            bool live=game && Live;
            bool fps=game && displayFrames!=null && displayFrames.Value;
            if(!warning && notice==null && !live && !fps && !(game && Playing && (now<cues[0].Until || now<cues[1].Until || now<cues[2].Until))){
                if(hudOwner){
                    if(!player || atMenu)ClearHud();
                    else for(int i=0;i<hudText.Length;i++)HudLabel(i,null);
                }
                return;
            }
            if(!hudOwner || !hudRect){
                if(now<findHud)return;
                ClearHud();findHud=now+1;
                if(hudType==null)hudType=playerType.Assembly.GetType("UI.Player.UIPlayer",true);
                hudOwner=Object.FindObjectOfType(hudType) as Component;
                if(!hudOwner)return;
                hudRect=hudOwner.transform as RectTransform;
                if(!hudRect)return;
            }
            if(!hudOwner.gameObject.activeInHierarchy)return;
            if(live && (now>=nextCamera || (hudCamera && !hudCamera.isActiveAndEnabled))){
                hudCamera=Camera.main;nextCamera=now+.5f;
            }
            var cam=live?hudCamera:null;
            if(cam)PointLabel(cam,0,(avatar?avatar.transform.position:remote)+Vector3.up*2.05f,invites==null?"Partner":invites.Name);
            else HudLabel(0,null);
            bool ping=cam && Playing && enablePings!=null && enablePings.Value;
            if(ping && now<localUntil)PointLabel(cam,1,localMark,"Your ping");else HudLabel(1,null);
            if(ping && now<partnerUntil)PointLabel(cam,2,partnerMark,"Partner ping");else HudLabel(2,null);
            var site=cam && Playing?HelpStation():null;
            if(site)PointLabel(cam,9,site.transform.position+Vector3.up*1.2f,"Build here");else HudLabel(9,null);
            HudLabel(10,cardShown?null:HelpText(now,site),0,-hudRect.rect.height*.3f);
            HudLabel(3,fps?rate:null,hudRect.rect.width*.5f-125,hudRect.rect.height*.5f-24);
            // This warning survives disconnect and F10. The native pause and
            // main menus also keep saving and restart instructions visible.
            HudLabel(7,warning?"Guest disconnected · Saving off · Restart to play solo or host":null,0,hudRect.rect.height*.36f);
            HudLabel(8,notice,0,hudRect.rect.height*.27f);
            float y=-hudRect.rect.height*.17f;
            for(int i=0;i<3;i++){
                string message=Playing && now<cues[i].Until?actionLabels[i,cues[i].State]:null;
                HudLabel(4+i,message,0,y);
                if(message!=null){
                    // Brief local pulse, independent of the native tool and its audio.
                    float pulse=Mathf.Clamp01(1-(now-cues[i].Started)*7);
                    hudText[4+i].transform.localScale=Vector3.one*(1+.08f*pulse);
                    y-=36;
                }
            }
        }catch(Exception e){
            if(!hudWarned){Logger.LogWarning("Native HUD: "+e);hudWarned=true;}
            ClearHud();findHud=now+5;
        }
    }
    string helpText;
    float nextHelpText;
    // The full list for ten seconds, then only while close to the site.
    string HelpText(float now,Component site){
        if(!site || (now>=helpNoticeUntil && Vector3.Distance(player.transform.position,site.transform.position)>12))return null;
        if(now<nextHelpText)return helpText;
        nextHelpText=now+.5f;
        var need=HelpMissing();
        helpText=null;
        if(need.Count!=0){
            var have=new List<KeyValuePair<int,int>>();
            foreach(var line in HelpGift())have.Add(new KeyValuePair<int,int>(line.item,line.count));
            helpText="Partner needs "+TradeLines(need,"")+"  ·  "+(have.Count==0?"You have none":"You have "+TradeLines(have,""));
        }
        return helpText;
    }
    // The game's Build button also takes a partial payment during a session.
    // Only its caption changes, and only while it does that.
    Component buildButton,buildLabel;
    string buildCaption;
    partial void BuildCaption(Component button,bool adding){
        if(buildButton!=button){buildButton=button;buildLabel=null;buildCaption=null;}
        if(!adding){
            if(buildLabel && buildCaption!=null)Set(buildLabel,"text",buildCaption);
            buildLabel=null;buildCaption=null;return;
        }
        if(buildLabel)return;
        var label=TextOf(button.gameObject);
        buildCaption=(string)Prop(label,"text");buildLabel=label;
        Set(label,"text","ADD MATERIALS");
    }
}
