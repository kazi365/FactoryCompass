using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace FactoryCompass {
    // Where plans are to stand. One choice serves lines, shops and power. A
    // cell is equally tall everywhere but narrower towards the poles, and the
    // rings up there have fewer rows, so every plan is drawn for one zone.
    public sealed partial class Assistant {
        static int GridSegments(){
            var planet=World.Playing?GameMain.localPlanet:null;
            return planet==null||planet.aux==null||planet.aux.mainGrid==null?Latitude.Stock:planet.aux.mainGrid.segment;
        }
        // In degrees, south is negative. Zero without ground under the feet.
        static double PlayerLatitude(){
            if(!World.Playing||GameMain.localPlanet==null||GameMain.mainPlayer==null)return 0;
            double y=GameMain.mainPlayer.position.normalized.y;
            return Math.Asin(Math.Max(-1,Math.Min(1,y)))*180/Math.PI;
        }
        static LatitudeZone ZoneOf(int index){
            var all=Latitude.Zones(GridSegments());
            // A small planet may have no room between two typed latitudes.
            if(SiteRange.Is(index))return Latitude.Within(GridSegments(),SiteRange.Low(index),SiteRange.High(index))??ZoneHere();
            return all[Math.Max(0,Math.Min(index,all.Length-1))];
        }
        static LatitudeZone ZoneAt(double degrees){
            int segments=GridSegments();
            return Latitude.ZoneAt(segments,Latitude.RowAt(segments,degrees));
        }
        static LatitudeZone ZoneHere(){return ZoneAt(PlayerLatitude());}
        // Receivers are planned for the latitude typed for the sun.
        bool TypedLatitude(out double degrees){
            degrees=0;
            return page==Page.Power&&plantKind==3&&Expression.Try(plantLatitude.text,out degrees)&&Math.Abs(degrees)<=90;
        }
        double SiteLatitude(){double typed;return TypedLatitude(out typed)?typed:PlayerLatitude();}
        // A temporary order keeps the zone it was saved with.
        LatitudeZone SiteZone(){
            double typed;
            if(TypedLatitude(out typed))return ZoneAt(typed);
            if(mallUi.Transient)return ZoneOf(lineUi.LineSpec.Zone);
            int site=workspace.Site;
            // With the whole planet to choose from, the widest cells are best.
            return site==0?ZoneHere():site==ProductionWorkspace.Anywhere?ZoneOf(0):ZoneOf(SiteRange.Is(site)?site:site-1);
        }
        // Where the search for free ground may go. Null keeps it near the player.
        double[] SiteArea(){
            int site=workspace.Site;
            return site==ProductionWorkspace.Anywhere?new double[]{0,90}:
                SiteRange.Is(site)?new double[]{SiteRange.Low(site),SiteRange.High(site)}:null;
        }
        // Around the equator the grid sets no limit worth planning for.
        void PlaceStock(Stock s){
            var zone=SiteZone();
            s.Zone=zone.Middle&&!zone.Cut?null:zone;
            if(s.Zone!=null)s.SiteHeight=s.SiteHeight>0?Math.Min(s.SiteHeight,zone.Rows):zone.Rows;
        }
        static int ZoneIndex(Stock s){return s==null||s.Zone==null?0:s.Zone.Cut?SiteRange.Code(s.Zone.Low,s.Zone.High):s.Zone.Index;}
        // The limit the player set. That of the zone comes back with the zone.
        static int OwnHeight(Stock s){return s.Zone!=null&&s.SiteHeight==s.Zone.Rows?0:s.SiteHeight;}

        bool FollowsPlayer {get{return workspace.Site==0&&!mallUi.Transient;}}
        void ChooseSite(int site){
            if(mallUi.Transient){
                // Only the order on screen moves, the workspace keeps its choice.
                lineUi.LineSpec.Zone=site==0?ZoneHere().Index:site==ProductionWorkspace.Anywhere?0:SiteRange.Is(site)?site:site-1;
                ComputePlan();return;
            }
            if(workspace.Site==site)return;
            workspace.Site=site;
            if(page==Page.Power)ResetPower();
            else if(AtWorkspace)SettingsChanged();
            else Schedule();
        }
        // How many copies of a sheet one planet holds, on every ring of its
        // latitude and on both sides of the equator.
        static int SheetsPerPlanet(BlueprintData page,LatitudeZone zone){
            int width=Math.Max(1,page.dragBoxSize_x),height=Math.Max(1,page.dragBoxSize_y);
            return zone.Rings().Sum(b=>b.Around/width*(b.Rows/height));
        }
        // What does not fit here mostly fits one zone closer to the equator.
        LatitudeZone NextZone(string issue){
            var zone=SiteZone();
            bool named=issue.Contains(zone.Name)||issue.Contains("场地范围")&&lineUi.SiteW==0&&lineUi.SiteH==0;
            return zone.Middle||!named?null:ZoneOf(Math.Max(0,zone.Index-1));
        }
        RectTransform LatitudeSelector(Transform host,float x,float y,float w,float h){
            double sun;
            int site=TypedLatitude(out sun)?0:mallUi.Transient?lineUi.LineSpec.Zone:workspace.Site;
            bool room=SiteRange.Is(site)&&Latitude.Within(GridSegments(),SiteRange.Low(site),SiteRange.High(site))!=null;
            string name=SiteRange.Title(site,room,SiteZone().Name);
            var box=Round(host,x,y,w,h,C(0x1b3048),6);
            Label(box,"纬度  "+(FollowsPlayer?"自动 "+name:!mallUi.Transient&&workspace.Site==ProductionWorkspace.Anywhere?"全球":name),10,0,w-36,h-1,14,Ice);
            Stroke(box,w-19,h/2,7,1.5f,-42,Mute);Stroke(box,w-14,h/2,7,1.5f,42,Mute);
            ActionOn(box,()=>OpenLatitude(box));
            HintOn(box,"图纸按这个纬度画。越靠两极格子越窄，图也要越矮");
            return box;
        }
        // Pick a zone on the globe. Pointing at a row lights up its rings.
        void OpenLatitude(RectTransform anchor){
            if(!anchor)return;
            CloseFlyout();ClearHint();
            flyout=Box(window,"Dismiss",0,0,window.rect.width,window.rect.height);
            Fill(flyout,C(0,0),true);ActionOn(flyout,delegate{CloseFlyout();});
            var zones=Latitude.Zones(GridSegments());
            const int width=446,pitch=40,side=196,typed=72;
            int list=16+pitch*(zones.Length+2),height=Math.Max(side+16,list+typed);
            var layer=Box(flyout,"Latitude",0,0,width,height);
            PlaceNear(anchor,layer,false);
            var host=FloatCard(layer,width,height);
            var current=SiteZone();
            var globe=Box(host,"Globe",8,(height-side)/2,side,side).gameObject.AddComponent<SiteGlobe>();
            double here=PlayerLatitude();
            globe.raycastTarget=false;globe.Zone=current;
            globe.View=new GlobeView{Latitude=(here<0?-1:1)*20*Mathf.Deg2Rad};
            if(World.Playing&&GameMain.localPlanet!=null&&GameMain.mainPlayer!=null){
                globe.Player=GameMain.mainPlayer.position.normalized;
                globe.View.Longitude=Mathf.Atan2(globe.Player.x,-globe.Player.z);
            }
            int site=mallUi.Transient?lineUi.LineSpec.Zone:workspace.Site;
            bool any=!mallUi.Transient&&site==ProductionWorkspace.Anywhere;
            globe.Whole=any;
            int x=side+16,w=width-side-24;
            for(int i=-1;i<=zones.Length;i++){
                bool whole=i<0;
                int pick=whole?ProductionWorkspace.Anywhere:i;
                var zone=whole?zones[0]:i==0?ZoneHere():zones[i-1];
                bool chosen=mallUi.Transient?i>0&&!SiteRange.Is(site)&&zone.Index==current.Index:site==pick;
                // Follow the player first, then the whole planet.
                var row=Round(host,x,8+pitch*(i==0?0:whole?1:i+1),w,pitch-4,chosen?Selected:C(0x203650,.45f),6);
                Label(row,whole?"全球":i==0?"跟随我的位置":zone.Name,11,0,120,pitch-4,14,chosen?Teal:Ice);
                Right(row,whole?"自动找空地":i==0?World.Playing?"现在 "+Math.Round(Math.Abs(here))+"°":zone.Name:"最高 "+zone.Rows+" 格",
                    w-(chosen?128:106),0,96,pitch-4,12,Mute);
                if(chosen)Tick(row,w-19,(pitch-4)/2,Teal);
                ActionOn(row,delegate{CloseFlyout();ChooseSite(pick);});
                row.gameObject.AddComponent<ItemHover>().Display=show=>{
                    if(!globe)return;
                    globe.Whole=show?whole:any;
                    globe.Zone=show?zone:current;globe.SetVerticesDirty();
                };
            }
            bool own=SiteRange.Is(site);
            int y=8+pitch*(zones.Length+2);
            Label(host,"自己划",x+11,y,52,32,14,own?Teal:Ice);
            var low=InputBox(x+62,y,42,32,"0",own?SiteRange.Low(site).ToString():"",2,delegate{},host);
            Center(host,"到",x+106,y,22,32,13,Mute);
            var high=InputBox(x+130,y,42,32,"40",own?SiteRange.High(site).ToString():"",2,delegate{},host);
            var tip=Label(host,"度数，南北纬都算，回车确认",x+11,y+36,w-14,24,12,Mute);
            Action apply=delegate{
                int from,to;
                // An empty first box means from the equator.
                if(!int.TryParse(low.text.Trim()==""?"0":low.text,out from)||!int.TryParse(high.text,out to)||from<0||to>90||from>=to){
                    tip.color=Gold;tip.text="填 0 到 90 的整数，先小后大";return;
                }
                if(Latitude.Within(GridSegments(),from,to)==null){
                    tip.color=Gold;tip.text="太窄了，同一段里至少留 6°";return;
                }
                CloseFlyout();ChooseSite(SiteRange.Code(from,to));
            };
            ButtonAt(host,"用",x+w-44,y,44,32,apply,own?2:0,13);
            foreach(var box in new[]{low,high})box.onEndEdit.AddListener(delegate(string text){
                if(flyout&&low&&low.gameObject.activeInHierarchy&&
                    (Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.KeypadEnter)))apply();
            });
        }

        // The rows a plan is drawn on: the nearest ones in its zone that take it.
        readonly Dictionary<BlueprintData,LatitudeFit> pageFits=new Dictionary<BlueprintData,LatitudeFit>();
        int fitSegments;
        LatitudeSpot SpotFor(BlueprintData bp){
            if(bp.areas!=null&&bp.areas.Length>1)return null;
            int segments=GridSegments();
            LatitudeFit fit;
            if(pageFits.Count>11||fitSegments!=segments)pageFits.Clear();
            fitSegments=segments;
            if(!pageFits.TryGetValue(bp,out fit))pageFits[bp]=fit=new LatitudeFit(bp,false,segments);
            var zone=SiteZone();var bands=Latitude.Bands(segments);
            int middle=zone.Clamp(Latitude.RowAt(segments,SiteLatitude()));
            return fit.Nearest(zone.Rings(),middle)??fit.Nearest(bands,middle);
        }

        // The zones that take every page of a plan. A large set takes a while
        // to check, so it is read off the main thread and shown when ready.
        sealed class SiteReach {
            internal readonly List<BlueprintData> Pages;
            internal readonly int Segments;
            readonly LatitudeZone[] zones;
            bool[] holds;
            volatile bool ready;
            internal bool Shown;
            internal bool Ready {get{return ready;}}
            internal SiteReach(List<BlueprintData> pages,int segments){
                Pages=pages.ToList();Segments=segments;zones=Latitude.Zones(segments);
            }
            internal void Run(object state){
                var found=zones.Select(z=>true).ToArray();
                try{
                    foreach(var bp in Pages){
                        var fit=new LatitudeFit(bp,false,Segments);LatitudeFit turned=null;
                        for(int i=0;i<zones.Length;i++){
                            if(!found[i]||fit.Fits(zones[i]))continue;
                            if(turned==null)turned=new LatitudeFit(bp,true,Segments);
                            found[i]=turned.Fits(zones[i]);
                        }
                    }
                }catch(Exception){found=new bool[zones.Length];}
                holds=found;ready=true;
            }
            // "0–47°", or several parts. Empty when no zone takes the plan.
            internal string Text(){
                var parts=new List<string>();
                for(int i=0;i<zones.Length;i++){
                    if(!holds[i])continue;
                    int from=i;
                    while(i+1<zones.Length&&holds[i+1])i++;
                    parts.Add(zones[from].From+"–"+zones[i].To+"°");
                }
                return string.Join("、",parts.ToArray());
            }
        }
        SiteReach reach;
        string ReachText(List<BlueprintData> pages){
            // Production plans have already been checked on the worker.
            // Display the current drawing's centre, not the union of zones
            // where the pages might fit at different rows or headings.
            if(page==Page.Calc&&HasLayout){
                var pick=lineUi.Displayed.Pick;
                if(pick.Layouts.Pages==pages&&pages.Count>0){
                    int index=pick.Modular?Math.Min(modulePage,pages.Count-1):0;
                    string centre=pick.SuggestedCentre(index);
                    if(centre!=null)return "中心"+centre+"，不旋转";
                    return "";
                }
            }
            int segments=GridSegments();
            if(reach==null||reach.Segments!=segments||!reach.Pages.SequenceEqual(pages)){
                reach=new SiteReach(pages,segments);
                ThreadPool.QueueUserWorkItem(reach.Run);
            }
            if(!reach.Ready)return "";
            reach.Shown=true;
            string text=reach.Text();
            return text==""?"能放的纬度很少":text+" 放得下";
        }
        void ReachTick(){
            if(reach==null||!reach.Ready||reach.Shown)return;
            reach.Shown=true;
            if(visible&&(page==Page.Calc||page==Page.Power||MallGoals))Dirty();
        }
    }
}
