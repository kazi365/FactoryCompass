using BepInEx.Configuration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace FactoryCompass {
    // The rest of the screen belongs to the game, so the player can move the
    // window out of the way.
    public sealed class DragHandle : MonoBehaviour, IDragHandler, IEndDragHandler {
        internal Action<Vector2> Moved;
        internal Action Dropped;
        public void OnDrag(PointerEventData data){if(Moved!=null)Moved(data.delta);}
        public void OnEndDrag(PointerEventData data){if(Dropped!=null)Dropped();}
    }
    // A few lines in the corner of the screen while the panel is closed: what
    // the new building site still needs before it runs at its rate.
    public sealed partial class Assistant {
        sealed class Following {
            internal string Name;
            internal int Icon;
            internal object Key;
            internal Job Owner;
            internal WeakReference Session;
            internal SiteWatch Watch;
            internal readonly HashSet<int> Numbers=new HashSet<int>();
            internal List<SiteStep> Steps;
            internal bool Folded;
            internal float End=-1;
        }
        const float FollowPace=.3f,FollowStay=15;
        const int FollowW=344,FollowHead=36,FollowRow=30,FollowCells=4;
        Following follow;
        ConfigEntry<string> followPlace;
        RectTransform followRoot,followCard;
        Canvas followCanvas;
        // Below the game's list of Dark Fog threats in the same corner.
        Vector2 followAt=new Vector2(36,300);
        string followKey="";
        float nextFollow;
        int followStep;
        // Parts of a plan that the player places by hand.
        readonly List<int> handParts=new List<int>();
        BlueprintData handPlan;
        Job handOwner,pendingOwner;
        // Set when the sheet came from the page for choosing a place.
        SiteOrder handOrder;
        int handNumber=-1,pendingNumber=-1,handFrame;

        void InitFollow(){
            if(followPlace!=null)return;
            followPlace=Config.Bind("Personal","FollowBar","","施工跟进小窗的位置");
            var at=followPlace.Value.Split(',');float x,y;
            if(at.Length==2&&float.TryParse(at[0],NumberStyles.Float,CultureInfo.InvariantCulture,out x)&&
                float.TryParse(at[1],NumberStyles.Float,CultureInfo.InvariantCulture,out y))followAt=new Vector2(x,y);
        }
        // `number`: which sheet of the owner's plan, -1 for a plan without one.
        void FollowSheet(string name,object key,Job owner,PlanetFactory f,IList<int> prebuilds,int number,BlueprintData plan,float gap=0){
            if(prebuilds.Count==0)return;
            try{
                var w=follow;
                // Further sheets of the same plan join in. The same sheet once
                // more is a second factory.
                if(w==null||w.Key!=key||w.Watch.Factory!=f||!Here(w.Session)||number>=0&&w.Numbers.Contains(number)){
                    EndFollow();InitFollow();
                    var h=GameMain.history;
                    follow=w=new Following{Name=name,Key=key,Owner=owner,Session=SessionRef(),
                        Icon=plan!=null&&plan.icon0>0&&LDB.items.Select(plan.icon0)!=null?plan.icon0:0,
                        Watch=new SiteWatch(f,World.ReadFacilities(),h.logisticCourierSpeedModified,h.logisticCourierCarries)};
                    if(owner!=null)DescribePlan(w);
                }
                var strips=owner==null?null:owner.Pages.Layouts.Strips;
                var strip=strips!=null&&strips.Count>0&&number>=0?strips[number%strips.Count]:null;
                w.Watch.Add(prebuilds,strip==null?null:strip.InputRates,strip!=null&&strip.Form==8);
                w.Numbers.Add(number>=0?number:w.Numbers.Count);
                if(owner==null)w.Watch.State.Pages=w.Numbers.Count;
                // One copy of every sheet can be measured, a dragged row of them cannot.
                if(owner!=null&&plan!=null&&prebuilds.Count==plan.buildings.Length&&!owner.Pages.IntegratedMall&&(owner.Pages.Single||owner.Pages.Modular))
                    w.Watch.Expect(owner.Pages,Targets(owner));
                CountSheets(w);
                w.Watch.State.Gap=gap<float.MaxValue?gap:0;
                w.End=-1;nextFollow=0;ReadFollow(true);
            }catch(Exception ex){Logger.LogWarning("Follow up: "+ex);EndFollow();}
        }
        // Every full copy of a plan adds its machines and its output.
        static void CountSheets(Following w){
            w.Watch.State.Placed=w.Numbers.Count;
            // Copies on other planets are not missing here.
            if(w.Owner!=null&&w.Owner.Copies>1)w.Watch.State.Pages=w.Owner.Total-w.Owner.Done.Except(w.Numbers).Count();
            if(w.Owner!=null)w.Watch.Repeat(Math.Max(1,w.Numbers.Count/w.Owner.Pages.Layouts.Pages.Count));
        }
        static Dictionary<int,double> Targets(Job owner){
            var spec=PlanSpec.Parse(owner.Spec);var goods=new Dictionary<int,double>();
            foreach(var order in spec.Orders){
                double rate;
                if(!spec.Rates.TryGetValue(order.Key,out rate))rate=order.Value;
                if(rate>0)goods[order.Key]=rate;
            }
            return goods;
        }
        // Goods that the towers of sheets still to come send out.
        static void DescribePlan(Following w){
            var pages=w.Owner.Pages.Layouts.Pages;
            w.Watch.State.Pages=w.Owner.Total;
            foreach(var tower in pages.SelectMany(p=>p.buildings).Where(b=>Layout.Tower(b.itemId)&&b.parameters!=null&&b.parameters.Length>30))
                for(int i=0;i<5;i++){
                    int near=tower.parameters[6*i+1],far=tower.itemId==GameIds.ILS?tower.parameters[6*i+2]:0;
                    if(tower.parameters[6*i]>0&&(near==1&&far!=2||far==1&&near!=2))w.Watch.Inside.Add(tower.parameters[6*i]);
                }
        }
        void EndFollow(){
            follow=null;followKey="";TagSite();
            if(followRoot!=null)Destroy(followRoot.gameObject);
            followRoot=followCard=null;followCanvas=null;
        }

        void NoteHandPart(int id){
            if(building!=null||handPlan==null||handPlan.buildings==null)return;
            handParts.Add(id);handFrame=Time.frameCount;
        }
        void TakeHandPlaced(){
            if(handParts.Count==0||Time.frameCount==handFrame)return;
            var parts=handParts.ToArray();handParts.Clear();
            if(!World.Playing||GameMain.localPlanet==null||GameMain.localPlanet.factory==null)return;
            FollowSheet(handOwner!=null?JobName(handOwner):handPlan.shortDesc??"",handOwner!=null?(object)handOwner:handPlan,handOwner,
                GameMain.localPlanet.factory,parts,handNumber,handPlan);
            // Otherwise the next press would build this copy once more.
            if(handOwner!=null&&handOwner==job&&job.Copies>1&&handNumber>=0){
                int page=handNumber%job.Pages.Layouts.Pages.Count;
                if(handOrder!=null&&handOrder.Again){handOrder.Again=false;marked.Clear();}
                for(int n=Math.Max(1,parts.Length/handPlan.buildings.Length);n>0;n--){marked.Add(handNumber);handNumber=NextNumber(page);}
                SetPage(page);
            }
        }
        void ReadFollow(bool all){
            var w=follow;
            for(int i=all?0:followStep;i<(all?SiteWatch.Steps:followStep+1);i++)w.Watch.Read(i,GameMain.mainPlayer,World.Have);
            if(GameMain.localPlanet!=w.Watch.Factory.planet)w.Watch.State.Away=w.Watch.State.Sites>0;
            followStep=all?0:(followStep+1)%SiteWatch.Steps;
            if(followStep>0)return;
            ScanBudget.Step(ref w.Watch.SupplyScan,ScanBudget.Deadline());
            w.Watch.Measure(GameMain.gameTick);
            w.Steps=SiteSteps.Of(w.Watch.State);TagSite();
        }
        void FollowTick(){
            ResumeFollow();
            TakeHandPlaced();
            var w=follow;
            if(w==null)return;
            if(!World.Playing||!Here(w.Session)||w.Watch.Parts.Count==0||w.End>0&&Time.unscaledTime>w.End){EndFollow();return;}
            try{
                if(w.Watch.SupplyScan!=null&&ScanBudget.Step(ref w.Watch.SupplyScan,ScanBudget.Deadline())){
                    w.Steps=SiteSteps.Of(w.Watch.State);TagSite();
                }
                if(Time.unscaledTime>=nextFollow){
                    nextFollow=Time.unscaledTime+FollowPace;ReadFollow(false);
                    if(w.End<0&&SiteSteps.Finished(w.Steps))w.End=Time.unscaledTime+FollowStay;
                }
                bool show=!ScreenTaken();
                // A click must find the button it started on.
                if(show&&!Input.GetMouseButton(0))DrawFollow();
                if(followCanvas==null)return;
                if(followCanvas.enabled!=show)followCanvas.enabled=show;
                if(show)PlaceFollow();
            }catch(Exception ex){Logger.LogWarning("Follow up: "+ex);EndFollow();}
        }
        bool ScreenTaken(){
            var ui=UIRoot.instance==null?null:UIRoot.instance.uiGame;
            return visible||VFInput.inFullscreenGUI||WindowOpen()||ui!=null&&(ui.hideAllUI0||ui.hideAllUI1);
        }
        void PlaceFollow(){
            float scale=Mathf.Clamp(Mathf.Min(Screen.width/1920f,Screen.height/1080f),.7f,2.4f);
            followCanvas.scaleFactor=scale;
            var size=followCard.sizeDelta;
            followCard.anchoredPosition=new Vector2(Mathf.Clamp(followAt.x,8,Mathf.Max(8,Screen.width/scale-size.x-8)),
                -Mathf.Clamp(followAt.y,8,Mathf.Max(8,Screen.height/scale-size.y-8)));
        }
        // Where the window lies on the screen, in GUI coordinates. Labels keep off it.
        Rect FollowArea(){
            if(followCard==null||!followCanvas.enabled)return new Rect();
            float scale=followCanvas.scaleFactor;var at=followCard.anchoredPosition;var size=followCard.sizeDelta;
            return new Rect(at.x*scale,-at.y*scale,size.x*scale,size.y*scale);
        }
        void DrawFollow(){
            var w=follow;bool done=w.End>0;
            string key=w.Name+w.Folded+done+string.Join("|",w.Steps.Select(s=>s.Kind+""+s.Done+s.Warn+s.Idle+s.Act+s.Note+
                string.Join(",",s.Items.Select(i=>i.Key+"x"+i.Value).ToArray())).ToArray());
            if(key==followKey&&followRoot!=null)return;
            followKey=key;
            if(followRoot!=null)Destroy(followRoot.gameObject);
            followRoot=Box(transform,"Factory Compass Follow Up",0,0,10,10);
            followCanvas=followRoot.gameObject.AddComponent<Canvas>();
            followCanvas.renderMode=RenderMode.ScreenSpaceOverlay;followCanvas.sortingOrder=29390;
            followRoot.gameObject.AddComponent<GraphicRaycaster>();
            var missing=w.Steps[0].Items;bool list=missing.Count>0;
            int open=w.Steps.Count(s=>!s.Done);
            int rows=!list?0:missing.Count>FollowCells?2:1;
            float h=w.Folded?FollowHead:FollowHead+FollowRow*w.Steps.Count+rows*26+8;
            var card=followCard=Box(followRoot,"Card",0,0,FollowW,h);
            Round(card,-5,3,FollowW+10,h+8,C(0x010712,.45f),13);
            Round(card,0,0,FollowW,h,C(0x0d1a2b,.93f),9,true);
            var head=Round(card,0,0,FollowW,FollowHead,C(0x1b3048,.95f),9,true);
            var grip=head.gameObject.AddComponent<DragHandle>();
            grip.Moved=d=>{followAt+=new Vector2(d.x,-d.y)/followCanvas.scaleFactor;PlaceFollow();};
            grip.Dropped=()=>{
                var at=followCard.anchoredPosition;followAt=new Vector2(at.x,-at.y);
                followPlace.Value=Mathf.RoundToInt(followAt.x).ToString(CultureInfo.InvariantCulture)+","+Mathf.RoundToInt(followAt.y).ToString(CultureInfo.InvariantCulture);
            };
            float x=12;
            if(w.Icon>0){MapIcon(head,w.Icon,9,7,22);x=38;}
            BarLabel(head,w.Name,x,0,160,FollowHead-1,16,Ice,true);
            BarLabel(head,done?"都好了":"还差 "+open+" 步",FollowW-176,0,100,FollowHead-1,13,done?Teal:Mute,false,TextAnchor.MiddleRight);
            FollowButton(head,w.Folded?"＋":"－",FollowW-66,5,26,C(0x203650,.01f),Mute,()=>w.Folded=!w.Folded,14);
            FollowButton(head,"×",FollowW-36,5,26,C(0x203650,.01f),Mute,EndFollow,17);
            if(w.Folded){PlaceFollow();return;}
            float y=FollowHead+4;var now=SiteSteps.Now(w.Steps);
            foreach(var step in w.Steps){
                FollowLine(card,step,y,step==now);
                y+=FollowRow;
                if(step.Kind!=SiteStepKind.Build||!list)continue;
                BarLabel(card,"缺件",36,y-2,54,26,14,Gold,false);
                int shown=missing.Count<=2*FollowCells?missing.Count:2*FollowCells-1;
                for(int i=0;i<shown;i++){
                    var part=missing[i];float left=90+i%FollowCells*60,top=y-2+i/FollowCells*26;
                    // Takes the player to a box that has it.
                    FollowButton(card,"",left-3,top+1,58,C(0x203650,.45f),Ice,()=>FetchPart(part.Key,part.Value),13);
                    FollowItem(card,part,left,top);
                }
                if(shown<missing.Count)BarLabel(card,"共 "+missing.Count+" 种",90+(FollowCells-1)*60,y+24,60,26,13,Mute,false);
                y+=rows*26;
            }
            PlaceFollow();
        }
        void FollowLine(RectTransform card,SiteStep step,float y,bool now){
            float middle=y+FollowRow/2f;
            if(step.Done)Tick(card,19,middle-1,Teal);
            else Round(card,15,middle-4,8,8,step.Warn?Gold:step.Idle?C(0x35506d):Teal,4);
            BarLabel(card,step.Name,36,y,54,FollowRow,14,step.Done?Mute:step.Idle?Ghost:Ice,false);
            float right=FollowW-12;
            if(step.Act!=SiteAct.None){
                string word=step.Act==SiteAct.Load?"补齐":step.Act==SiteAct.Look?"看原因":"定位";
                float wide=BarText(word,14,true)+24;right-=wide;
                FollowButton(card,word,right,y+3,wide,now?Teal:C(0x27425f),now?Ink:Ice,()=>FollowAct(step.Kind),14);
                right-=8;
            }
            if(step.Note!="")BarLabel(card,step.Note,90,y,right-90,FollowRow,14,step.Warn?Gold:step.Done||step.Idle?Mute:Ice,false);
            if(step.Kind==SiteStepKind.Build||step.Items.Count==0)return;
            float at=90+(step.Note==""?0:BarText(step.Note,14,false)+8);
            foreach(var item in step.Items){
                float wide=FollowWidth(item);
                if(at+wide>right)break;
                FollowItem(card,item,at,y+2);at+=wide;
            }
        }
        // Tens of thousands of belts still fit their place.
        static string Pieces(int n){
            return n<10000?n.ToString(CultureInfo.InvariantCulture):(n/10000d).ToString("0.#",CultureInfo.InvariantCulture)+"万";
        }
        float FollowWidth(KeyValuePair<int,int> item){return 25+(item.Value<=0?0:BarText(Pieces(item.Value),14,false)+8);}
        void FollowItem(RectTransform card,KeyValuePair<int,int> item,float x,float y){
            MapIcon(card,item.Key,x,y+2,22);
            if(item.Value>0)BarLabel(card,Pieces(item.Value),x+25,y,60,26,14,Gold,false);
        }
        // Buttons of the panel only answer while it is open, those of the bar
        // at the top close it.
        void FollowButton(Transform host,string s,float x,float y,float w,Color fill,Color ink,Action fn,int size){
            var t=Round(host,x,y,w,FollowRow-6,fill,5,true);
            var b=t.gameObject.AddComponent<Button>();b.targetGraphic=t.GetComponent<Image>();
            var nav=b.navigation;nav.mode=Navigation.Mode.None;b.navigation=nav;
            b.onClick.AddListener(delegate{
                try{fn();}
                catch(Exception ex){Logger.LogWarning(ex);WarnBar("这一步没有完成",ex.Message);}
            });
            BarLabel(t,s,0,0,w,FollowRow-7,size,ink,ink==Ink,TextAnchor.MiddleCenter);
        }
        void FollowAct(SiteStepKind kind){
            var w=follow;
            if(w==null)return;
            var player=GameMain.mainPlayer;var f=w.Watch.Factory;
            bool here=GameMain.localPlanet==f.planet;
            if(kind==SiteStepKind.Carriers){
                foreach(int item in w.Watch.State.Carriers.Select(c=>c.Item).Distinct().ToArray())w.Watch.Load(player,item);
                ReadFollow(true);return;
            }
            if(kind==SiteStepKind.Output){OpenCause(w);return;}
            if(!here){WarnBar("要先回到"+f.planet.displayName,"");return;}
            if(kind==SiteStepKind.Build){
                Vector3 at;
                if(w.Watch.NearestSite(player.position,out at))MarkPoint(at,w.Name,0,true);
            }else if(kind==SiteStepKind.Power){
                int dark=w.Watch.NearestDark(player.position);
                if(dark>0)MarkPoint(f.entityPool[dark].pos,World.Name(f.entityPool[dark].protoId)+"  没通电",dark);
            }else if(kind==SiteStepKind.Feed){
                var gates=w.Watch.NextStop(player.position);
                if(gates.Count>0)MarkPoint(gates[0].At.Pos,GateText(gates),Math.Max(0,gates[0].At.Id),true);
            }
        }
        static string GateText(SiteWatch.Gate g){
            string name=World.Name(g.Item);
            return g.Rate<=0?"要"+name:g.Batch?"要"+name+"  一批 "+Num(g.Rate):"要"+name+"  "+Num(g.Rate)+" / 分";
        }
        // Everything one place waits for, in one line.
        static string GateText(List<SiteWatch.Gate> gates){
            var first=gates[0];
            if(gates.Count==1)return GateText(first);
            string unit=gates.Any(g=>g.Rate<=0||g.Batch!=first.Batch)?"":first.Batch?"  一批":"  / 分";
            return "要"+string.Join("、",gates.Select(g=>World.Name(g.Item)+(unit==""?"":" "+Num(g.Rate))).ToArray())+unit;
        }
        void OpenCause(Following w){
            if(visible)return;
            StartHome();Show();
            if(w.Owner!=null&&w.Owner==job)ResumeJob();
            if(page==Page.Stages)OpenMonitor();else OpenScan();
        }
    }
}
