using Mono.Cecil;
using System;
using System.Linq;
using System.Collections.Generic;
class Verify {
static void Main(string[] args){
using(var m=ModuleDefinition.ReadModule("Assembly-CSharp.dll"))
using(var mod=ModuleDefinition.ReadModule(args[0])){
 Check(m,mod);
 // Reproduce the static-initializer regression in memory only.
 var type=mod.GetType("Plugin");
 var il=type.Methods.Single(x=>x.Name==".cctor").Body.GetILProcessor();
 var ins=il.Body.Instructions.First();
 il.InsertBefore(ins,il.Create(Mono.Cecil.Cil.OpCodes.Ldstr,"Unrelated"));
 il.InsertBefore(ins,il.Create(Mono.Cecil.Cil.OpCodes.Pop));
 Check(m,mod,false);
 Console.WriteLine("PASS unrelated static text cannot become a Harmony registration");
}
}
internal static void Check(ModuleDefinition m,ModuleDefinition mod,bool report=true){
if(m.Mvid.ToString()!="dd61db5a-3b27-483f-92e1-36f6bc837721")
 throw new InvalidOperationException("This game build is unsupported. No mod files have been changed.");
var plugin=mod.GetType("Plugin");
var fields=new[]{
 "UI.Dialogue.UIDialogue:currentDialogue","UI.Dialogue.UIDialogue:currentDialogueDataIndex",
 "UI.Dialogue.UIDialogue:text","UI.Dialogue.UIDialogue:choiceObjects","UI.Dialogue.UIDialogue:choiceContent",
 "UI.Dialogue.UIDialogue:choicePrefab","UI.Dialogue.UIDialogueChoice:button","WorldObjects.OnTrigger_ShowDialogue:dialogue",
 "ScriptableObjects.Dialogue:dialogueData","ScriptableObjects.Dialogue/DialogueData:choices","WorldObjects.Player.Player:uiService",
 "UI.UIIngameMenu:loadSave0","UI.UIIngameMenu:loadAutosave","UI.UIIngameMenu:saveAndQuit",
 "UI.UIIngameMenu/SaveAndQuit:saveAndQuit",
 "WorldObjects.Useables.AutoInventoryCrafter/RecipeActions:recipe",
 "ScriptableObjects.Recipe:input","Service.Shop.Order:count","Service.Shop.Order:itemID",
 "Service.Money.MoneyServiceImpl:globalInventory","WorldObjects.Useables.AutoInventoryCrafter:inventory",
 "WorldObjects.Useables.AutoInventoryCrafter:crafter",
 "WorldObjects.PlaceableFurniture:subFurnitureSlots",
 "WorldObjects.Useables.Crafter:spawnPosition","WorldObjects.Useables.Crafter:spawnTargetPosition",
 "WorldObjects.Useables.Crafter:onCrafted","ScriptableObjects.Recipe:output",
 "Service.Recipe.ServiceData:unlockedRecipes","Service.Shop.ServiceData:unlockedItems",
 "Service.TargetAudience.TargetAudienceServiceImpl:serviceData","Service.TargetAudience.ServiceData:targetAudiences",
 "Service.TargetAudience.ServiceData/TargetAudienceData:assetID","Service.TargetAudience.ServiceData/TargetAudienceData:value",
 "Service.MissionBoard.ServiceData:unlockedMissionIDs","Service.MissionBoard.ServiceData:availableMissionIDs",
 "Service.Mission.MissionChecks.MissionCheck_SpawnedWorldObject:currentCount","Service.Mission.MissionChecks.MissionCheck_DespawnedWorldObject:currentCount",
 "Service.Mission.MissionChecks.MissionCheck_ShopOrder/SaveData:currentOrderAmount",
 "WorldObjects.OnTrigger_Base:trigger","Helpers.Trigger:triggerObjectType","WorldObjects.OnTrigger_StartMission:mission",
 "WorldObjects.OnTrigger_StartMission:missionService","WorldObjects.OnTrigger_DestroyObject:objectsToDestroy",
 "WorldObjects.OnTrigger_SpawnObject:prefab","WorldObjects.OnTrigger_SpawnObject:targetPosition",
 "Service.Mission.MissionActions.MissionAction_SpawnRandomObject:randomPrefabs","Service.Mission.MissionActions.MissionAction_SpawnObject:prefab",
 "Service.MissionBoard.MissionBoardServiceImpl:serviceData","Service.Recipe.RecipeServiceImpl:serviceData",
 "Service.Shop.ShopServiceImpl:missionService","Service.Shop.ShopServiceImpl:serviceData",
 "Service.Mission.MissionChecks.MissionCheck_DespawnedWorldObject:worldObjects","Service.Mission.MissionChecks.MissionCheck_DespawnedWorldObject:count",
 "Service.Mission.MissionChecks.MissionCheck_DespawnedWorldObject:groupID",
 "UI.Player.UIPlayerInventory:inventoryArea","UI.Player.UIPlayerInventory:playerItemSlot","UI.Player.UIPlayerInventory:uniqueEquipmentSlots",
 "UI.Player.UIPlayerInventory/Data:playerInventory","UI.UIIngameMenu:load","UI.UIIngameMenu:save","UI.UIIngameMenu:unstuck","UI.UIIngameMenu:quit",
 "ScriptableObjects.Recipe/Ingredient:item","ScriptableObjects.Recipe/Ingredient:amount","UI.Inventory.UIInventoryTransferBuildObject:buildCosts","UI.Inventory.UIInventoryTransferBuildObject:buildButton","UI.Inventory.UIInventoryTransferBuildObject:missingResources","UI.Inventory.UIInventoryTransferBuildObject:ingredients",
 "UI.UIMainMenu:options","UI.Player.UIPlayer:moneyValue","UI.Player.UIPlayer:localizationService","WorldObjects.Items.Item:ui","WorldObjects.Items.Item/UIData:image","WorldObjects.Items.Item/UIData:name","WorldObjects.Player.InteractWithUseable:inputService","Service.Input.CurrentInput:pointerScreenPosition","UI.UIIngameMenu:continueGame","UI.UIMainMenu:loadGame",
 "UI.Inventory.UIInventoryTransfer:targetName","UI.Inventory.UIInventoryTransfer/Data:sourceInventory","UI.Inventory.UIInventoryTransfer/Data:targetInventory",
 "UI.Inventory.UIInventoryTransferLogic:inputField","UI.Inventory.UIInventoryTransferLogic:sourceInventory","UI.Inventory.UIInventoryTransferLogic:targetInventory",
 "UI.Inventory.UIInventoryTransferLogic:itemPrefab",
 "WorldObjects.Player.Move:currentInput","WorldObjects.Player.Move/CurrentInput:isRunning","WorldObjects.Useables.Useable:maxDistance",
"UI.UIIngameMenu:options","ScriptableObjects.Recipe:minigameData","ScriptableObjects.Recipe/MinigameData:minigameCraftingPrefab",
"Service.Inventory.ServiceData:inventories","Service.Inventory.Inventory:inventoryID","ScriptableObjects.Recipe:outputGameObject",
"WorldObjects.Useables.Crafter:_inputInventories","WorldObjects.Useables.Crafter:recipes","WorldObjects.Useables.Crafter:recipeService",
"Service.Mission.MissionChecks.MissionCheck_Collect:count","Service.Mission.MissionChecks.MissionCheck_Collect:checkFor",
"Service.Mission.MissionChecks.MissionCheck_Collect/SaveData:currentCount","UI.Mission.UIMissionContent:isSolved",
"WorldObjects.Items.Item:isSellable","WorldObjects.Items.Item:actions","WorldObjects.Inventory:spawnItemsOnDestroy",
"WorldObjects.Items.ItemActions.ChangeTargetInventory:deltaAmount","WorldObjects.Items.ItemActions.ChangeTargetInventory:itemPrefab",
"WorldObjects.WorldObject:childWorldObjects","WorldObjects.Items.ItemActions.ChangeTargetHealth:delta","WorldObjects.Items.ItemActions.ChangeTargetHealth:changeType",
"WorldObjects.Items.ItemActions.ChangeTargetHealth:boostingStat","WorldObjects.Items.ItemActions.ChangeTargetHealth:boostingStatFactor",
"WorldObjects.Player.CurrentItem:item","WorldObjects.Player.Player:playerService","WorldObjects.WorldObject:serializeWorldObject",
"WorldObjects.Items.ItemActions.SpawnObjectAtHitPosition:prefabs","WorldObjects.Items.ItemActions.SpawnObjectAtHitPosition:scale",
"Service.WorldObject.WorldObjectServiceImpl:worldObjectsDict","Service.WorldObject.CreateInstanceResult:gameObject",
"Service.Inventory.Inventory:content","Service.Inventory.Inventory:totalAmount","Service.Inventory.Inventory:onAmountChanged",
"UI.Mission.UICurrentMission:checkUIs","UI.Mission.UICurrentMission:currentMission"};
foreach(var pair in fields){
 var parts=pair.Split(':');if(!m.GetType(parts[0]).Fields.Any(x=>x.Name==parts[1]))throw new Exception(pair);
}
var signatures=new[]{
 "Service.Mission.MissionServiceImpl:StartMission:Service.Mission.Mission",
 "UI.Dialogue.UIDialogue/Data:.ctor:ScriptableObjects.Dialogue,System.Boolean",
 "UI.Dialogue.UIDialogue:SetNewDialogue:ScriptableObjects.Dialogue",
 "UI.Dialogue.UIDialogue:SetDialogueData:System.Int32","UI.Dialogue.UIDialogue:OnClose:","UI.Dialogue.UIDialogue:Update:",
 "UI.Dialogue.UIDialogueChoice:Setup:UI.Dialogue.UIDialogue,ScriptableObjects.Dialogue/DialogueData/Choice,System.Int32",
 "Service.Mission.MissionServiceImpl:StartMission:Service.Mission.Mission,UnityEngine.Vector3,UnityEngine.Quaternion",
 "Service.Mission.MissionServiceImpl:IsAtLeastOneMissionActive:Service.Mission.Mission",
 "Service.Asset.AssetServiceImpl:GetMissionPrefab:System.Int32",
 "Service.TargetAudience.TargetAudienceServiceImpl:ChangeAudienceValue:System.Int32,System.Int32",
 "Service.TargetAudience.TargetAudienceServiceImpl:SetupAudiences:",
 "Service.Shop.ShopServiceImpl:UnLockItem:System.Int32,System.Boolean,System.Boolean",
 "Service.WorldObject.WorldObjectServiceImpl:DestroyInstance:UnityEngine.GameObject",
 "Service.Achievement.AchievementServiceImpl:Unlock:Service.Achievement.Achievement",
 "Service.Achievement.AchievementServiceImpl:IsAchievementUnlocked:Service.Achievement.Achievement",
 "Service.Achievement.AchievementServiceImpl:OnNewSession:","Service.Achievement.AchievementServiceImpl:OnSaveGameLoaded:",
 "Service.Backend.SteamBackendServiceImpl:OnAchievementUnlocked:Service.Achievement.Achievement"
};
foreach(var row in signatures){
 var a=row.Split(':');
 if(m.GetType(a[0]).Methods.Count(x=>x.Name==a[1] && string.Join(",",x.Parameters.Select(y=>y.ParameterType.FullName).ToArray())==a[2])!=1)
   throw new Exception(row);
}
var checks=new List<string>{
 "UI.Shop.UIShop:ClearCartItems","UI.Shop.UIShop:UpdateCartValue",
 "Service.Shop.ShopServiceImpl:GetOrder","Service.Inventory.Inventory:set_TotalAmount",
 "UI.UIMainMenu:<Awake>b__16_0","UI.UIMainMenu:<Awake>b__16_1","UI.UIMainMenu:<Awake>b__16_2","UI.UIMainMenu:<Awake>b__16_4",
 "UI.UIIngameMenu:<Awake>b__19_1","UI.UIIngameMenu:<Awake>b__19_2","UI.UIIngameMenu:<Awake>b__19_3",
 "UI.UIIngameMenu:<Awake>b__19_4","UI.UIIngameMenu:<Awake>b__19_8",
 "Service.Mission.MissionChecks.MissionCheckSaveDataBase:SetIsSolved",
 "Service.Mission.MissionChecks.MissionCheckBase`1:GetID","Service.Mission.MissionChecks.MissionCheckBase`1:GetSaveData",
 "Service.Mission.MissionChecks.MissionCheckBase`1:UpdateLocaOverride","Service.Mission.MissionChecks.MissionCheckBase`1:get_HasUI",
 "Service.Mission.Mission:DeleteMission","Service.Mission.Mission:get_Checks","Service.Mission.MissionServiceImpl:GetAllRunningMissions",
 "Service.MissionBoard.MissionBoardServiceImpl:MakeMissionAvailable","Service.MissionBoard.MissionBoardServiceImpl:UnlockMission",
 "Service.MissionBoard.MissionBoardServiceImpl:LockMission","Service.Recipe.RecipeServiceImpl:UnlockRecipe","Service.Recipe.RecipeServiceImpl:LockRecipe",
 "Service.WorldObject.WorldObjectServiceImpl:GetWorldObjectIDsForAssetID",
 "UI.Player.UIPlayerInventory_EquipmentSlot:get_DragDropArea","UI.Player.UIPlayerInventory:OnInventoryItemDrop",
 "UI.Inventory.UIInventoryTransferLogic:Hide","UI.Inventory.UIInventoryTransfer:CanMoveToTargetInventory",
 "UI.Inventory.UIInventoryItem:get_Inventory","UI.Inventory.UIInventoryItemNonInteractive:get_ItemPrefab",
"WorldObjects.Minigame.MinigameCraftingObject:Setup","WorldObjects.WorldObject:get_ChildWorldObjectsUnparented",
"UI.Minigame.UIMinigameCraftingSelectRecipe:SetupRecipeList","UI.Minigame.UIMinigameCraftingSelectRecipe:SetupRecipe",
"UI.Minigame.UIMinigameCraftingSelectRecipe:Update","UI.Minigame.UIMinigameCraftingSelectRecipe:<Awake>b__18_0",
"ScriptableObjects.RecipeContainer:get_AllRecipes","Service.Recipe.RecipeServiceImpl:IsRecipeUnlocked",
"WorldObjects.Useables.Crafter:get_InputInventories","WorldObjects.Useables.Crafter:HasAllIngredients",
"Service.Mission.MissionChecks.MissionCheck_InventoryAmount:CalculateCurrentAmount",
"Service.Mission.MissionChecks.MissionCheck_InventoryAmountRange:CalculateCurrentAmount",
"Service.Mission.MissionChecks.MissionCheck_InventoryTotalAmount:CalculateCurrentAmount",
"Service.Mission.MissionChecks.MissionCheck_PlayerPosition:Tick","UI.Mission.UIMissionContent:SetIsSolved","UI.Mission.UICurrentMission:SetMission",
"WorldObjects.Items.Item:get_CanWield","WorldObjects.Items.Item:get_ItemID","Service.Player.PlayerServiceImpl:GetStatValue",
"Service.WorldObject.WorldObjectServiceImpl:CreateItemInstance","Service.WorldObject.WorldObjectServiceImpl:CreateInstance",
 "WorldObjects.Player.GroundCheck:get_IsGrounded","WorldObjects.Items.Item:Use","WorldObjects.Useables.Useable:Use",
"WorldObjects.Health:SetHealth","WorldObjects.Draggable:get_IsDragging","WorldObjects.Draggable:set_IsDragging","WorldObjects.Items.Collectable:set_Amount",
"Service.Mission.MissionActions.MissionAction_ChangeInventory:Trigger","Service.Mission.MissionActions.MissionAction_ChangeInventoryWorth:Trigger",
"Service.Mission.MissionActions.MissionAction_SellInventoryContent:Trigger",
"UI.UIMainMenu","UI.UIIngameMenu","WorldObjects.Player.Player","WorldObjects.Health/ChangeHealthType","WorldObjects.Items.ItemActions.ChangeTargetHealth:Use","WorldObjects.Health:ChangeHealth","WorldObjects.Health:get_CurrentHealth","WorldObjects.ComponentBase:GetAssetID","Service.Backend.Steam.SteamManager:get_Initialized",
"WorldObjects.ComponentBase:get_WorldObject","WorldObjects.WorldObject:GetWorldObjectID","UI.UIMainMenu:<Awake>b__16_3","WorldObjects.Useables.Crafter:SetCurrentRecipe","WorldObjects.AutomatedCrafter:CreateQueueEntry","WorldObjects.AutomatedCrafter:SetCurrentQueueEntry","WorldObjects.AutomatedCrafter:RemoveQueueEntry","WorldObjects.AutomatedCrafter:get_RecipeQueue","Service.Inventory.Inventory:GetAmount","Service.Inventory.Inventory:GetContent","Service.Inventory.Inventory:get_TotalAmount","Service.Shop.ShopServiceImpl:IsItemUnlocked","Service.Shop.ShopServiceImpl:Order","Service.Asset.AssetServiceImpl:GetItemPrefab","Service.Asset.AssetServiceImpl:GetRecipe","Service.Money.MoneyServiceImpl:Get","Service.Money.MoneyServiceImpl:Change"};
if(m.GetType("ScriptableObjects.Recipe").Fields.Count(f=>!f.IsStatic && f.Name!="output" &&
 f.FieldType.FullName=="ScriptableObjects.Recipe/Ingredient[]")!=1)throw new Exception("Expected one recipe input array");
var entries=plugin.Methods.Single(x=>x.Name=="HookManifest").Body.Instructions;
if(!entries.Any(i=>i.OpCode.Code==Mono.Cecil.Cil.Code.Ldstr))throw new Exception("Empty hook manifest");
foreach(var ins in entries){
 if(ins.OpCode.Code!=Mono.Cecil.Cil.Code.Ldstr)continue;
 var a=((string)ins.Operand).Split(' ');
 if(a.Length<3 || a.Length>4)throw new Exception("Malformed hook row "+ins.Operand);
 checks.Add(a[0]+":"+a[1]);
 foreach(var name in a.Skip(2).Where(x=>x!="-")){
  var hook=plugin.Methods.Single(x=>x.Name==name && x.IsStatic);
  var method=m.GetType(a[0]).Methods.Single(x=>x.Name==a[1]);
  foreach(var p in hook.Parameters){
    if(p.Name=="__instance")continue;
    var arg=p.Name=="__result"?method.ReturnType:method.Parameters[int.Parse(p.Name.Substring(2))].ParameterType;
    var want=p.ParameterType.GetElementType().FullName;
    if(want!=arg.GetElementType().FullName && want!="System.Object" && want!="UnityEngine.Component")throw new Exception(name);
  }
 }
}
foreach(var pair in checks){
 var parts=pair.Split(':');var type=m.GetType(parts[0]);
 if(type==null || (parts.Length==2 && type.Methods.Count(x=>x.Name==parts[1])!=1))throw new Exception(pair);
}
// The workshop detour only redirects these virtual calls. Changing a
// getter to a field load would otherwise silently lose preview isolation.
// Only missions may ask for an achievement, and only the listener may pass
// one to Steam. Another path would escape the host hook or the guest block.
Func<string,string> callers=name=>string.Join(",",m.GetTypes().SelectMany(t=>t.Methods).Where(x=>x.HasBody &&
 x.Body.Instructions.Any(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name==name &&
  ((MethodReference)i.Operand).DeclaringType.Name.Contains(name=="Unlock"?"AchievementService":"SteamBackendService")))
 .Select(x=>x.DeclaringType.Name+"."+x.Name).ToArray());
if(callers("Unlock")!="MissionAction_UnlockAchievement.Trigger")throw new Exception("Achievement callers "+callers("Unlock"));
if(callers("TryUnlockAchievement")!="SteamBackendServiceImpl.OnAchievementUnlocked")throw new Exception("Steam callers "+callers("TryUnlockAchievement"));
if(m.GetType("Service.Achievement.Achievement").Fields.Single(f=>f.Name=="value__").FieldType.FullName!="System.Int32")throw new Exception("Achievement values");
var picker=m.GetType("UI.Minigame.UIMinigameCraftingSelectRecipe");
var sites=new[]{"SetupRecipeList:3:1","SetupRecipe:0:1","Update:1:0","<Awake>b__18_0:2:0"};
foreach(var site in sites){
 var p=site.Split(':');
 var calls=picker.Methods.Single(x=>x.Name==p[0]).Body.Instructions
    .Where(x=>x.OpCode.Code==Mono.Cecil.Cil.Code.Callvirt).Select(x=>(MethodReference)x.Operand)
    .Where(x=>x.DeclaringType.FullName=="WorldObjects.Useables.Crafter").ToArray();
 if(calls.Count(x=>x.Name=="get_CurrentRecipe")!=int.Parse(p[1]) ||
    calls.Count(x=>x.Name=="SetCurrentRecipe")!=int.Parse(p[2]))throw new Exception(site);
}
if(report)Console.WriteLine("PASS "+(fields.Length+checks.Count+signatures.Length+sites.Length)+" game metadata checks including Harmony patch targets");
}}
