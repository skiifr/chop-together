using System;


internal sealed partial class Invites {
    // The overlay picker is an explicit action. Direct invites are only ever
    // sent to the chosen friend, after Steam confirmed the friendship.
    bool pickerPending;
    float pickerDeadline;
    public bool OpenPicker(){
        if(!waiting)return false;
        if(creating!=null){
            pickerPending=true;pickerDeadline=time+4;
            Info="Opening Steam invite window";
            return true;
        }
        return ShowPicker();
    }
    // Wait briefly for the lobby ID. Never launch an overlay inside a
    // Steam callback or after the user has closed the hosting session.
    void PickerTick(){
        if(!waiting)pickerPending=false;
        if(pickerPending && (Ready || creating==null || time>=pickerDeadline)){
            pickerPending=false;ShowPicker();
        }
    }
    public void CancelPicker(){pickerPending=false;}
    bool ShowPicker(){
        if(!waiting)return false;
        try{
            var utils=api.GetType("Steamworks.SteamUtils");
            var available=utils==null?null:utils.GetMethod("IsOverlayEnabled",Type.EmptyTypes);
            if(available!=null && !(bool)available.Invoke(null,null)){
                Error="SteamUtils.IsOverlayEnabled returned false";
                Info="Steam overlay off · use Direct Invite";
                return false;
            }
            if(Ready && friends.GetMethod("ActivateGameOverlayInviteDialog")!=null)
                Friend("ActivateGameOverlayInviteDialog",room);
            else if(friends.GetMethod("ActivateGameOverlayInviteDialogConnectString")!=null)
                Friend("ActivateGameOverlayInviteDialogConnectString",connect);
            else{
                Error="Steamworks binding has no invite picker";
                Info="Steam picker unavailable · use Direct Invite";
                return false;
            }
            Info=Id==0?"Choose a friend in Steam":"Choose "+Name+" in Steam";
            return true;
        }catch(Exception e){
            Error="Steam invite window · "+e.GetBaseException().Message;
            Info="Steam picker unavailable · use Direct Invite";
            return false;
        }
    }
    public bool SendDirect(){
        if(!waiting || Id==0)return false;
        sendInvite=pickerPending=false;
        try{
            bool sent=DirectInvite();
            Info=sent?"Direct invite requested · "+Name:"Steam declined · your friend can use Join";
            if(!sent)Error="InviteUserToGame declined";
            return sent;
        }catch(Exception e){
            Error="Direct Steam invite · "+e.GetBaseException().Message;
            Info="Direct invite failed · your friend can use Join";
            return false;
        }
    }
}
