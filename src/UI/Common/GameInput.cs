using System;
using HarmonyLib;
using UnityEngine;

namespace FactoryCompass {
    // The panel covers the whole screen, but the game goes on reading the wheel
    // and its shortcuts. The wheel belongs to the panel while it is open. A
    // shortcut belongs to the game, and the panel makes way for what it opens.
    public sealed partial class Assistant {
        static Assistant inputOwner;
        Harmony inputPatches;
        int gameWindows;
        float shortcutAt=-10;

        void InstallInputHooks(){
            try{
                inputPatches=new Harmony("local.dsp.factorycompass.input");
                inputOwner=this;
                // Every camera of the game zooms through these two. They also
                // cover a wheel that the player bound to something else.
                foreach(string name in new[]{"get__cameraZoomIn","get__cameraZoomOut"}){
                    var original=AccessTools.DeclaredMethod(typeof(VFInput),name,Type.EmptyTypes);
                    if(original==null)throw new MissingMethodException(typeof(VFInput).Name,name);
                    inputPatches.Patch(original,postfix:new HarmonyMethod(AccessTools.DeclaredMethod(typeof(Assistant),"HoldZoom")));
                }
            }catch(Exception ex){
                Logger.LogWarning("Wheel not separated from the game: "+ex.Message);RemoveInputHooks();
            }
        }
        void RemoveInputHooks(){
            if(ReferenceEquals(inputOwner,this))inputOwner=null;
            try{if(inputPatches!=null)inputPatches.UnpatchSelf();}
            catch(Exception ex){Logger.LogWarning("Input hooks: "+ex.Message);}
            inputPatches=null;
        }
        static void HoldZoom(ref float __result){
            if(!ReferenceEquals(inputOwner,null)&&inputOwner.visible)__result=0;
        }

        // What the keys of UIGame._OnUpdate and UIBuildMenu open, one bit each.
        static int WindowFlag(ManualBehaviour window,int bit){
            return window!=null&&window.active?1<<bit:0;
        }
        static int GameWindows(){
            var ui=World.Playing&&UIRoot.instance!=null?UIRoot.instance.uiGame:null;
            if(ui==null)return 0;
            return WindowFlag(ui.inventoryWindow,0)|WindowFlag(ui.mechaWindow,1)|WindowFlag(ui.replicator,2)|
                WindowFlag(ui.statWindow,3)|WindowFlag(ui.controlPanelWindow,4)|WindowFlag(ui.blueprintBrowser,5)|
                WindowFlag(ui.techTree,6)|WindowFlag(ui.dashboard,7)|WindowFlag(ui.starmap,8)|
                WindowFlag(ui.dysonEditor,9)|WindowFlag(ui.globemap,10)|WindowFlag(ui.zScreen,11)|
                WindowFlag(ui.communicatorWindow,12)|WindowFlag(ui.doodadWindow,13)|
                (ui.buildMenu!=null&&ui.buildMenu.currentCategory>0?1<<14:0);
        }
        static bool CanOpenAssistant(){
            if(!World.Playing||!VFInput.inFullscreenGUI)return true;
            var ui=UIRoot.instance!=null?UIRoot.instance.uiGame:null;
            // Planning is safe over either camera. PasteBlock still requires
            // returning to the planet before a placement can start.
            return ui!=null&&(ui.escMenu==null||!ui.escMenu.active)&&
                (ui.starmap!=null&&ui.starmap.active||ui.dysonEditor!=null&&ui.dysonEditor.active);
        }
        static bool WindowKey(){
            return !VFInput.inputing&&(VFInput._openInventoryPanel||VFInput._openMechaPanel||VFInput._openReplicatorPanel||
                VFInput._openProductionPanel||VFInput._openControlPanel||VFInput._openBlueprintLibrary||VFInput._openTechTree||
                VFInput._openDashboard||VFInput._openStarmap||VFInput._openPlanetView||VFInput._openDysonEditor);
        }
        // A window closed by its key was open behind the panel. Any other
        // close is the game's own business and leaves the panel alone.
        internal static bool MakesWay(int before,int now,bool key){
            return (now&~before)!=0||key&&(before&~now)!=0;
        }
        bool LeftForGame(){
            if(WindowKey())shortcutAt=Time.unscaledTime;
            int before=gameWindows;gameWindows=GameWindows();
            // The planet view fades for most of a second before it is closed.
            return MakesWay(before,gameWindows,Time.unscaledTime-shortcutAt<1);
        }
    }
}
