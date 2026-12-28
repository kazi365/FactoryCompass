using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;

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
            return site==ProductionWorkspace.Anywhere?ZoneOf(0):ZoneOf(SiteRange.Is(site)?site:site-1);
        }
        // Where the search for free ground may go. Null keeps it near the
        // player, which is left to plans saved for one zone.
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

        void ChooseSite(int site){
            if(mallUi.Transient){
                // Only the order on screen moves, the workspace keeps its choice.
                lineUi.LineSpec.Zone=site==ProductionWorkspace.Anywhere?0:SiteRange.Is(site)?site:site-1;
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
            bool named=issue.Contains(zone.Name)||issue.Contains("场地范围");
            return zone.Middle||!named?null:ZoneOf(Math.Max(0,zone.Index-1));
        }
        RectTransform LatitudeSelector(Transform host,float x,float y,float w,float h){
            double sun;
            int site=TypedLatitude(out sun)?ProductionWorkspace.Around:mallUi.Transient?lineUi.LineSpec.Zone:workspace.Site;
            bool room=SiteRange.Is(site)&&Latitude.Within(GridSegments(),SiteRange.Low(site),SiteRange.High(site))!=null;
            string name=SiteRange.Title(site,room&&!TypedLatitude(out sun),SiteZone().Name);
            var box=Round(host,x,y,w,h,C(0x1b3048),6);
            Label(box,"纬度  "+(!mallUi.Transient&&workspace.Site==ProductionWorkspace.Anywhere?"全球":name),10,0,w-36,h-1,14,Ice);
            Stroke(box,w-19,h/2,7,1.5f,-42,Mute);Stroke(box,w-14,h/2,7,1.5f,42,Mute);
            ActionOn(box,()=>OpenLatitude(box));
            HintOn(box,"图纸按这个纬度画。越靠两极格子越窄，图也要越矮");
            return box;
        }
        // Two numbers and a globe that shows them while they are typed. The
        // sheets are only drawn again once the player confirms.
        void OpenLatitude(RectTransform anchor){
            if(!anchor)return;
            CloseFlyout();ClearHint();
            flyout=Box(window,"Dismiss",0,0,window.rect.width,window.rect.height);
            Fill(flyout,C(0,0),true);ActionOn(flyout,delegate{CloseFlyout();});
            const int width=446,height=212,side=196,x=side+20;
            var layer=Box(flyout,"Latitude",0,0,width,height);
            PlaceNear(anchor,layer,false);
            var host=FloatCard(layer,width,height);
            var globe=Box(host,"Globe",8,(height-side)/2,side,side).gameObject.AddComponent<SiteGlobe>();
            int site=mallUi.Transient?lineUi.LineSpec.Zone:workspace.Site;
            var current=SiteZone();
            globe.raycastTarget=false;globe.Zone=current;
            globe.Whole=!mallUi.Transient&&site==ProductionWorkspace.Anywhere;
            globe.View=new GlobeView{Latitude=(PlayerLatitude()<0?-1:1)*20*Mathf.Deg2Rad};
            if(World.Playing&&GameMain.localPlanet!=null&&GameMain.mainPlayer!=null){
                globe.Player=GameMain.mainPlayer.position.normalized;
                globe.View.Longitude=Mathf.Atan2(globe.Player.x,-globe.Player.z);
            }
            bool own=SiteRange.Is(site);
            Title(host,"按哪段纬度出图",x,12,width-x-12,28,14);
            InputField low=null,high=null;
            Text tip=null;
            Func<int> read=delegate{
                int from,to;
                string issue="";LatitudeZone zone=null;
                // An empty first box means from the equator.
                if(!int.TryParse(low.text.Trim()==""?"0":low.text,out from)||!int.TryParse(high.text,out to)||from<0||to>90||from>=to){
                    from=to=0;issue="填 0 到 90 的整数，先小后大";
                }else if((zone=Latitude.Within(GridSegments(),from,to))==null)issue="太窄了，同一段里至少留 6°";
                tip.color=issue==""?Mute:Gold;
                tip.text=issue!=""?issue:"图最高 "+zone.Rows+" 格，南北纬都算";
                if(zone==null)return 0;
                globe.Zone=zone;globe.Whole=false;globe.SetVerticesDirty();
                return SiteRange.Code(from,to);
            };
            Action<string> typed=text=>read();
            low=InputBox(x,52,48,34,"0",(globe.Whole?0:own?SiteRange.Low(site):current.From).ToString(),2,typed,host);
            Center(host,"到",x+50,52,26,34,13,Mute);
            high=InputBox(x+78,52,48,34,"29",(globe.Whole?90:own?SiteRange.High(site):current.To).ToString(),2,typed,host);
            Label(host,"度",x+132,52,20,34,13,Mute);
            tip=Label(host,"",x,94,width-x-12,24,12,Mute);
            Action apply=delegate{
                int code=read();
                if(code==0)return;
                CloseFlyout();ChooseSite(code);
            };
            ButtonAt(host,"用",x+160,52,54,34,apply,2,14);
            Label(host,"越靠两极格子越窄，图也要越矮。自动找空地只在这段纬度里找。",x,122,width-x-12,60,12,Mute,TextAnchor.UpperLeft,false,true);
            read();
            if(!own){globe.Zone=current;globe.Whole=!mallUi.Transient&&site==ProductionWorkspace.Anywhere;}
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
