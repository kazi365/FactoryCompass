using BepInEx;
using BepInEx.Configuration;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

[assembly: System.Reflection.AssemblyVersion("0.5.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.5.1.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("0.5.1")]

namespace FactoryCompass {
    [BepInPlugin("local.dsp.factorycompass","Factory Compass","0.5.1")]
    [BepInProcess("DSPGAME.exe")]
    public sealed partial class Assistant:BaseUnityPlugin {
        ConfigEntry<KeyCode> toggle;
        ConfigEntry<string> saved;
        HashSet<string> stars;
        Planner planner;
        Catalog catalog=new Catalog();
        bool ready,failed,visible,dirty,playingAtOpen;
        int pendingFrame;
        Entry pending;
        float startCheck,openAt;
        string notice="";
        float noticeEnd;
        void Awake() {
            InstallSiteHooks();InstallInputHooks();
            toggle=Config.Bind("General","Toggle",KeyCode.F8,"打开或收起工业助手");
            recentItems=Config.Bind("Personal","RecentProducts","","最近选过的产品");
            saved=Config.Bind("Personal","Favorites","","收藏的本地蓝图编号");
            stars=new HashSet<string>(saved.Value.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries));
            InitWeights();InitMine();
            InitUpdater(); Logger.LogInfo("Factory Compass loaded. Toggle "+toggle.Value+" / waiting for game database.");
        }
        void Update() {
            try {
                if(!ready) {
                    if(failed || !VFPreload.done || UIRoot.instance==null || Time.unscaledTime<startCheck) return;
                    if(startCheck==0) { startCheck=Time.unscaledTime+1.3f; return; }
                    if(LDB.items==null || LDB.recipes==null || LDB.items.Select(GameIds.YellowMatrix)==null) return;
                    try { Init(); ready=true; }
                    catch(Exception ex) { failed=true; if(root!=null) root.gameObject.SetActive(false); Logger.LogError("Startup error: "+ex); return; }
                }
                if(pendingLayout!=null && Time.frameCount>=pendingFrame) {
                    var bp=pendingLayout; pendingLayout=null; BeginLayout(bp);
                }
                if(pending!=null && Time.frameCount>=pendingFrame) {
                    Entry b=pending; pending=null; StartPaste(b);
                }
                if(Input.GetKeyDown(toggle.Value) && (visible || !VFInput.inputing)) {
                    if(visible) Hide(); else if(CanOpenAssistant()) OpenPanel();
                    return;
                }
                CheckPlanSession();
                if(visible&&playingAtOpen==World.Playing)WorkspaceTick();
                LocationTick();BuildTick();BarTick();
                PollLine();
                if(!visible)return;
                if(playingAtOpen!=World.Playing || UIRoot.instance==null || LeftForGame()) { Hide(); return; }
                if(page==Page.Stages&&hasJob&&(!Here(job.Session)||Location()!=job.World)){StartHome();Dirty();Alert("星球已变化，请点继续建造重新核对。");return;}
                if(Input.GetKeyDown(KeyCode.Escape)) { VFInput.UseEscape(); Back(); return; }
                if(resX!=Screen.width || resY!=Screen.height) Resize();
                if(notice!="" && Time.unscaledTime>noticeEnd) { notice=""; Footer(); }
                LiveTick();AssistTick();PowerTick();ReachTick();
                if((ViewingMonitor(MonitorTab.Diagnostics)||ViewingMonitor(MonitorTab.Acceptance))&&!diagnosticCamera.Dragging&&Time.unscaledTime>=diagnosticsUi.ScanTime)ReadScan();
                if(page==Page.Home&&Query==""){
                    // Why a page was left has to stay readable on the next one.
                    string said=notice;OpenRoot();
                    if(notice=="")notice=said;
                }
                if(Input.GetKeyDown(KeyCode.Slash)&&!Typing()){quickFind.Select();quickFind.ActivateInputField();}
                if(armed!=""&&Time.unscaledTime>armedUntil){armed="";Dirty();}
                if(dirty&&!MenuHolds) Redraw();
                if(Time.unscaledTime-openAt>0.35f && EventSystem.current!=null && !Typing() &&
                   (Input.GetKeyDown(KeyCode.PageDown) || Input.GetKeyDown(KeyCode.PageUp))) {
                    int shift=Input.GetKeyDown(KeyCode.PageDown)?1:-1;
                    if(flip!=null)flip(shift);
                }
            } catch(Exception ex) {
                // Not back to a page that cannot be drawn.
                Hide();hiddenAt=null;Logger.LogError("Window error: "+ex);
            }
        }
        static bool Typing(){
            var chosen=EventSystem.current==null?null:EventSystem.current.currentSelectedGameObject;
            return chosen!=null&&chosen.GetComponent<InputField>()!=null;
        }
        void Init() {
            planner=World.CreatePlanner();
            try{
                var other=Latitude.Learn(BuildBoxes);
                Logger.LogInfo("Building sizes read from the game."+(other.Length==0?"":" Changed since 0.10.35: "+string.Join(",",other.Select(i=>i.ToString()).ToArray())));
            }catch(Exception ex){Logger.LogWarning("Building sizes not readable, using the table: "+ex.Message);}
            lineUi.Product=RecentProducts().DefaultIfEmpty(lineUi.Product).First();
            catalog.Scan();
            Logger.LogInfo("Database: "+planner.Recipes.Count+" craftable outputs. Blueprint files: "+catalog.All.Count+" / absent: "+catalog.Missing+".");
            foreach(var group in planner.Machines) Logger.LogInfo("Workshop "+(ERecipeType)group.Key+" = "+
                string.Join(", ",group.Value.Select(m=>m.Id+" x"+m.Speed+" @"+m.MW+" MW").ToArray()));
            var test=planner.Calculate(GameIds.YellowMatrix,90);
            var direct=test.Steps[GameIds.YellowMatrix];
            Logger.LogInfo("Reference: 90 yellow/min; recipe="+direct.Formula.Id+" labs="+direct.Count+" ticks="+direct.Formula.Ticks+
                " items="+string.Join(",",direct.Formula.In.Select(i=>i.ToString()).ToArray())+" chain jobs="+test.Steps.Count+" MW="+test.MW);
            int checks=0;
            foreach(var key in planner.Recipes.Keys) {
                var p=planner.Calculate(key,90);
                if(p.Steps.ContainsKey(key) && p.Steps[key].Count>0 && !Double.IsInfinity(p.MW) && !Double.IsNaN(p.MW)) checks++;
            }
            var sample=catalog.HasStages?catalog.All.FirstOrDefault(x=>!x.Custom&&x.Id==50):null;
            if(sample!=null) {
                try { sample.Load(); Logger.LogInfo("Blueprint read OK: #50 buildings="+sample.Count+" (digest matched="+(!sample.Changed)+")"); }
                catch(Exception ex) { Logger.LogWarning("Blueprint #50 unavailable: "+ex.Message); }
            }
            Logger.LogInfo("Reference yellow final rates, no spray: "+string.Join(", ",catalog.Matches(GameIds.YellowMatrix).Select(e=>e.Id+"="+e.Capacity(planner)).ToArray()));
            Logger.LogInfo("Motor lookup: 1203 "+World.Name(GameIds.Motor)+" / 1204 "+World.Name(GameIds.Turbine)+" / 1205 "+World.Name(GameIds.MagneticRing));
            VerifyRows();
            Build();
            Redraw();
            var checksFlag=Config.Bind("Checks","RunGeneratorTests",false,"设为 true 后在下次启动时校验生成器，完成后自动关闭。");
            if(checksFlag.Value) { CheckGenerator(); checksFlag.Value=false; }
            Logger.LogInfo("Ready. Checked "+checks+"/"+planner.Recipes.Count+" production plans. Home ready. Hotkey "+toggle.Value+".");
        }
        void Show() {
            if(World.Playing!=playingAtOpen) {
                mallUi.MallTier=mallUi.MallMode=mallUi.MallFeed=mallUi.MallShape=0;mallUi.ExternalSender=false; mallUi.DraftPage=0;
            }
            playingAtOpen=World.Playing;mallUi.MallDirty=true;resumeScan=false;
            notice=""; Resize(); Redraw();
            visible=true; root.gameObject.SetActive(true); openAt=Time.unscaledTime;gameWindows=GameWindows();
            Logger.LogInfo("Open "+(playingAtOpen?"factory":"menu")+" / "+Screen.width+"x"+Screen.height+" / UI scale "+canvas.scaleFactor);
        }
        void Hide() {
            RememberTarget();
            CloseFlyout();ClearHint();
            // A finished sheet stays for when the panel comes back.
            if(!HasLayout||!lineUi.Displayed.Complete||rateStale)DropPreview();
            CancelGoalSearch();
            hiddenAt=Location();hiddenSession=SessionRef();
            visible=resumeScan=false;
            if(root==null) return;
            if(EventSystem.current!=null && EventSystem.current.currentSelectedGameObject!=null &&
               EventSystem.current.currentSelectedGameObject.transform.IsChildOf(root)) EventSystem.current.SetSelectedGameObject(null);
            root.gameObject.SetActive(false);
        }
        void OnDestroy() {
            RemoveSiteHooks();RemoveInputHooks();
            if(pinUI!=null){pinUI.enabled=false;Destroy(pinUI);}
            CloseMarker();CloseBar();CloseTags();
            StopWatchingBuild();
            FlushPendingUpdate();
            DropPreview();CancelGoalSearch();
            if(root!=null) Destroy(root.gameObject);
            ReleaseSkin();
            if(font!=null && createdFont) Destroy(font);
        }
        void Dirty() { dirty=true; }
        void Alert(string message) { notice=message; noticeEnd=Time.unscaledTime+6; Footer(); }
        void Refresh() {
            catalog.Scan();pick=null; Top("books");Top("book-folders"); Dirty();
            Alert("已刷新 "+catalog.All.Count+" 张蓝图"+(catalog.Missing>0?"，缺失 "+catalog.Missing+" 张":"")+(catalog.Unreadable>0?"，读取失败 "+catalog.Unreadable+" 项":""));
        }
        void ToggleStar(Entry e) {
            if(!stars.Add(e.Key)) stars.Remove(e.Key);
            saved.Value=string.Join(",",stars.OrderBy(s=>s).ToArray()); Dirty();
        }
        string PasteBlock(Entry e) {
            if(!World.Playing) return "进入存档后可预览";
            if(World.Limit==0) return "请先解锁批量建造";
            if(!World.Fits(e.Count)) return "建筑数超过蓝图上限";
            var planet=GameMain.localPlanet;
            if(planet==null || planet.factory==null || (planet.gasItems!=null && planet.gasItems.Length>0)) return "请先降落到可建造行星";
            var pc=GameMain.mainPlayer.controller;
            if(pc==null || pc.actionBuild==null || pc.actionBuild.blueprintMode!=EBlueprintMode.None) return "请先退出已有蓝图模式";
            if(VFInput.inFullscreenGUI || GameMain.isPaused || (UIRoot.instance.uiGame!=null && UIRoot.instance.uiGame.escMenu!=null && UIRoot.instance.uiGame.escMenu.active))
                return "请先返回正常建造视角";
            return "";
        }
        void Preview(Entry e) {
            var reason=PasteBlock(e);
            if(reason!="") { Alert(reason); return; }
            pending=e; pendingFrame=Time.frameCount+2; Hide();
        }
        void StartPaste(Entry e) {
            if(!World.Playing) return;
            try {
                var data=e.Load(); var reason=PasteBlock(e);
                if(reason!="") { Show(); Alert(reason); return; }
                GameMain.mainPlayer.controller.OpenBlueprintPasteMode(data,e.Full,true);
                WatchSavedShop(e);
            } catch(Exception ex) { Show(); Alert("预览未打开  "+ex.Message); Logger.LogWarning(ex); }
        }
    }
}
