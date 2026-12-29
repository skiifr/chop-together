using System;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;

public partial class Plugin {
    ConfigEntry<int> profile;
    ConfigEntry<bool> displayFrames,enablePings,logPerformance,smoothItems,takeAchievements;
    FrameStats stats;
    bool metricsFailed;
    void MeasureFrames(float now){
        if(metricsFailed || logPerformance==null || !logPerformance.Value){stats=null;return;}
        try{
            if(stats==null)stats=new FrameStats();
            string role=wire!=null?(wire.Host?"host":"guest"):link!=null?"classic":inWorld?(guestLock?"locked":"solo"):null;
            int queued=journal.Count+births.Count+pendingFurniture.Count+settleQueue.Count+
                       siteQueue.Count+corrections.Count+pendingSites.Count;
            int outstanding=wire==null || !wire.Host?0:pages!=null?pages.Offset-pages.Confirmed:
                            checkpoint!=null?checkpoint.Offset-checkpoint.Confirmed:0;
            string line=stats.Sample(now,role,steam,1000d*Time.unscaledDeltaTime,queued,outstanding);
            if(line!=null)Logger.LogInfo(line);
        }catch(Exception e){
            stats=null;metricsFailed=true;
            Logger.LogWarning("Local performance monitoring unavailable. "+e.Message);
        }
    }
    bool extrasDisabled,mouseDown,pingDown,controlsBound;
    float nextProfileCheck,nextFpsUpdate,frameWindow,sendAfter,receiveAfter;
    int frames,appliedMode;
    bool tuningFailed;
    string rate="",performanceInfo="Using game graphics settings",extrasCmd;
    Vector3 localMark,partnerMark;
    float localUntil,partnerUntil;
    RenderPipelineAsset activeAsset;
    PropertyInfo padCurrent,stickButton,pressed,scaleProp,shadowProp,aaProp;
    FieldInfo controllerMenu,controllerMinigame;
    float originalScale,originalShadow;
    int originalAA;

    void BindExtras(){
        logPerformance=Config.Bind("Diagnostics","LocalMetrics",false,"Log local frame and network counters every 30 seconds.");
        profile=Config.Bind("Display","Profile",0,"Local graphics preset. 0 = Original, 1 = Balanced, 2 = Fast.");
        displayFrames=Config.Bind("Display","FPS",false,"Show measured game frame rate and average frame time.");
        smoothItems=Config.Bind("Co-op","SmoothItems",true,"Guest only. Glide loose items between received positions. Off shows each position at once.");
        string key=Config.Bind("Co-op","TradeKey","T","Letter or digit that opens the trade window near your partner. Hold it to hand over building materials.").Value.Trim().ToUpperInvariant();
        if(key.Length==1 && (key[0]>='A' && key[0]<='Z' || key[0]>='0' && key[0]<='9'))tradeKey=key;
        takeAchievements=Config.Bind("Co-op","ReceiveAchievements",true,"Guest only. Unlock a Steam achievement when the host earns it while you play together.");
        enablePings=Config.Bind("Co-op","Pings",true,"Send and display crosshair pings in hosted sessions.");
    }
    partial void TakeAchievements(ref bool on){on=takeAchievements!=null && takeAchievements.Value;}
    partial void SmoothItems(ref bool on){on=smoothItems!=null && smoothItems.Value;}
    void RestoreGraphics(){
        if(activeAsset){
            try{
                if(scaleProp!=null)scaleProp.SetValue(activeAsset,originalScale,null);
                if(shadowProp!=null)shadowProp.SetValue(activeAsset,originalShadow,null);
                if(aaProp!=null)aaProp.SetValue(activeAsset,originalAA,null);
            }catch(Exception e){Logger.LogWarning("Graphics restore: "+e.GetBaseException().Message);}
        }
        activeAsset=null;
        scaleProp=shadowProp=aaProp=null;
        appliedMode=0;
    }
    static PropertyInfo Setting(Type type,string name,Type expected){
        var p=type.GetProperty(name,BindingFlags.Instance|BindingFlags.Public);
        return p!=null && p.PropertyType==expected && p.GetSetMethod()!=null && p.CanRead?p:null;
    }
    void ApplyProfile(){
        int mode=profile.Value;
        if(mode<1 || mode>2)mode=0;
        // DLSS sets the render size itself, and it cannot use a multisampled scene.
        // The graphics add-on is a DLL of its own and reports both here.
        int shared=tuningFailed?0:ExtraRules.Shared(AppDomain.CurrentDomain.GetData(ExtraRules.GraphicsSlot));
        bool dlss=(shared&1)!=0,plain=(shared&2)!=0;
        int wanted=mode+(dlss?10:0)+(plain?20:0);
        if(wanted==0){
            RestoreGraphics();
            performanceInfo="Using game graphics settings";
            return;
        }
        var current=GraphicsSettings.currentRenderPipeline;
        if(current && current==activeAsset && wanted==appliedMode)return;
        RestoreGraphics();
        if(!current || current.GetType().Name!="UniversalRenderPipelineAsset"){
            performanceInfo="Waiting for Universal Render Pipeline";
            return;
        }
        try{
            var type=current.GetType();
            var sc=Setting(type,"renderScale",typeof(float));
            var sh=Setting(type,"shadowDistance",typeof(float));
            var aa=Setting(type,"msaaSampleCount",typeof(int));
            if(sc==null)throw new InvalidOperationException("URP render scaling unavailable");
            originalScale=(float)sc.GetValue(current,null);
            originalShadow=sh==null?0:(float)sh.GetValue(current,null);
            originalAA=aa==null?1:(int)aa.GetValue(current,null);
            activeAsset=current;scaleProp=sc;shadowProp=sh;aaProp=aa;
            float scale=dlss?originalScale:ExtraRules.Scale(mode,originalScale);
            if(originalScale!=scale)sc.SetValue(current,scale,null);
            if(sh!=null && ExtraRules.Shadows(mode,originalShadow)!=originalShadow)
                sh.SetValue(current,ExtraRules.Shadows(mode,originalShadow),null);
            int samples=plain?1:ExtraRules.Samples(mode,originalAA);
            if(aa!=null && samples!=originalAA)aa.SetValue(current,samples,null);
            appliedMode=wanted;
            performanceInfo="Render scale "+Mathf.RoundToInt((float)sc.GetValue(current,null)*100)+"%   /   "+Screen.width+" x "+Screen.height+" output";
        }catch(Exception e){
            RestoreGraphics();
            profile.Value=0;tuningFailed=true;
            performanceInfo="Profile unavailable. Check LogOutput.log";
            Logger.LogWarning(e.GetBaseException().Message);
        }
    }

    bool StickPing(){
        if(!controlsBound){
            controlsBound=true;
            try{
                Type pad=Type.GetType("UnityEngine.InputSystem.Gamepad, Unity.InputSystem");
                if(pad==null)return false;
                padCurrent=pad.GetProperty("current",BindingFlags.Public|BindingFlags.Static);
                stickButton=pad.GetProperty("rightStickButton");
                if(stickButton!=null)pressed=stickButton.PropertyType.GetProperty("wasPressedThisFrame");
                foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies()){
                    Type t=assembly.GetType("ChopChopController.Pad",false);
                    if(t==null)continue;
                    const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
                    controllerMenu=t.GetField("ui",flags);
                    controllerMinigame=t.GetField("minigame",flags);
                    break;
                }
            }catch(Exception e){Logger.LogWarning("R3 setup: "+e.GetBaseException().Message);}
        }
        if(padCurrent==null || pressed==null)return false;
        try{
            object current=padCurrent.GetValue(null,null);
            if(current==null)return false;
            var button=stickButton.GetValue(current,null);
            if(button==null || !(bool)pressed.GetValue(button,null))return false;
            return !(controllerMenu!=null && (bool)controllerMenu.GetValue(null)) &&
                   !(controllerMinigame!=null && (bool)controllerMinigame.GetValue(null));
        }catch(Exception e){pressed=null;Logger.LogWarning("R3 unavailable: "+e.GetBaseException().Message);return false;}
    }
    void ExtrasTick(float now){
        if(extrasDisabled)return;
        try{
            if(profile==null)BindExtras();
            var cmd=extrasCmd;extrasCmd=null;
            if(cmd!=null){
                switch(cmd){
                    case "fps": displayFrames.Value=!displayFrames.Value;frames=0;frameWindow=now;nextFpsUpdate=now+.5f;break;
                    case "smooth":smoothItems.Value=!smoothItems.Value;break;
                    case "pings":enablePings.Value=!enablePings.Value;ExtraDisconnect();break;
                    case "0":case "1":case "2":profile.Value=int.Parse(cmd);nextProfileCheck=0;break;
                }
            }
            if(now>=nextProfileCheck){nextProfileCheck=now+2;ApplyProfile();}
            if(displayFrames.Value){
                frames++;
                if(now>=nextFpsUpdate){
                    float seconds=now-frameWindow;
                    if(seconds>.1f && frames>1)rate=(frames/seconds).ToString("0")+" FPS   /   "+(1000f*seconds/frames).ToString("0.0")+" ms";
                    frames=0;frameWindow=now;nextFpsUpdate=now+.5f;
                }
            }
            if(!Playing || !Live || !enablePings.Value || !player || !Application.isFocused || atMenu || atPause)return;
            bool trigger=Press(0x50,ref pingDown)|Press(4,ref mouseDown)|StickPing();
            if(!trigger || now<sendAfter || Cursor.visible && Cursor.lockState!=CursorLockMode.Locked)return;
            var cam=Camera.main;
            if(!cam)return;
            var ray=cam.ViewportPointToRay(new Vector3(.5f,.5f,0));
            RaycastHit hit;
            localMark=Physics.Raycast(ray,out hit,ExtraRules.Range,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
                ?hit.point:ray.GetPoint(ExtraRules.Range);
            sendAfter=now+ExtraRules.Cooldown;
            Send(Op.Ping,w=>WritePosition(w,localMark));
            localUntil=now+ExtraRules.Lifetime;
        }catch(Exception e){
            RestoreGraphics();extrasDisabled=true;
            Logger.LogWarning("Extras stopped. "+e.GetBaseException().Message);
        }
    }
    void ReadPing(BinaryReader r){
        float now=Time.unscaledTime;
        if(extrasDisabled || !Live || !Playing || enablePings==null || !enablePings.Value || now<receiveAfter)return;
        float a,b,c;
        if(!ExtraRules.Read(r,remote.x,remote.y,remote.z,out a,out b,out c))return;
        partnerMark=new Vector3(a,b,c);
        partnerUntil=now+ExtraRules.Lifetime;
        receiveAfter=now+.35f;
    }
    void ExtraDisconnect(){localUntil=partnerUntil=sendAfter=receiveAfter=0;}
    void ExtrasShutdown(){RestoreGraphics();}
}
