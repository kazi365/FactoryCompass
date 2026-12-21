using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {
        sealed class Site {
            public Vector3 Pos;
            public int Width,Height,Overlap,Wet,Veins;
            public bool Rotate,Cross;
            public float Distance;
            public double Cost {get{return (Cross?20000:0)+Overlap*1000+Wet*500+Veins*90+Distance+(Rotate?2:0);}}
        }
        readonly List<Site> sites=new List<Site>();
        Vector3 pin;
        int pinEntity,rotating;
        float pinEnd;
        string pinName="";
        WeakReference pinPlanet;
        BlueprintData sitePlan;
        void MarkEntity(PlanetFactory f,int id){
            if(!World.Playing||GameMain.localPlanet==null||GameMain.localPlanet.factory!=f||id<=0||id>=f.entityCursor||f.entityPool[id].id!=id){Alert("设备已变化，刷新诊断再定位。");return;}
            MarkPoint(f.entityPool[id].pos,World.Name(f.entityPool[id].protoId)+" #"+id,id);Hide();
        }
        void MarkPoint(Vector3 pos,string name,int entity=0){
            StopTravel();
            pin=pos;pinPlanet=new WeakReference(GameMain.localPlanet);pinName=name;pinEntity=entity;pinEnd=Time.unscaledTime+90;
        }
        void OnGUI(){
            if(pinPlanet==null||visible||!ready)return;
            if(!World.Playing||pinPlanet.Target!=GameMain.localPlanet||GameMain.localPlanet==null||Time.unscaledTime>pinEnd){pinPlanet=null;return;}
            var f=GameMain.localPlanet.factory;
            if(pinEntity>0&&(f==null||pinEntity>=f.entityCursor||f.entityPool[pinEntity].id!=pinEntity||(f.entityPool[pinEntity].pos-pin).sqrMagnitude>1)){pinPlanet=null;return;}
            var cam=GameCamera.main;if(cam==null)return;
            Vector3 p=cam.WorldToScreenPoint(pin+pin.normalized*1.2f);
            if(p.z<0){p.x=Screen.width-p.x;p.y=Screen.height-p.y;}
            float x=Mathf.Clamp(p.x,123,Screen.width-123),y=Mathf.Clamp(Screen.height-p.y,58,Screen.height-68);
            var old=GUI.color;
            try{
                GUI.color=Teal;
                GUI.Box(new Rect(x-120,y-47,240,31),pinName+"   "+Vector3.Distance(GameMain.mainPlayer.position,pin).ToString("0")+" m");
                GUI.DrawTexture(new Rect(x-10,y-1,20,2),Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(x-1,y-10,2,20),Texture2D.whiteTexture);
            }finally{GUI.color=old;}
        }
        void OpenTerrain(BlueprintData bp){
            sites.Clear();sitePlan=bp;
            var planet=World.Playing?GameMain.localPlanet:null;
            if(planet!=null&&planet.factory!=null&&planet.data!=null&&planet.aux!=null&&planet.aux.mainGrid!=null){
                var f=planet.factory;
                var origin=GameMain.mainPlayer.position.normalized;
                var east=Vector3.Cross(Vector3.up,origin).normalized;
                if(east.sqrMagnitude<.2f)east=Vector3.right;
                var north=Vector3.Cross(origin,east).normalized;
                int segments=planet.aux.mainGrid.segment;
                float radius=planet.realRadius,step=2*Mathf.PI*radius/(Math.Max(1,segments)*5);
                var occupied=new List<Vector3>();var veins=new List<Vector3>();
                float limit=step*(75+Math.Max(bp.dragBoxSize_x,bp.dragBoxSize_y));
                for(int i=1;i<f.entityCursor;i++)if(f.entityPool[i].id==i&&(f.entityPool[i].pos-origin*radius).sqrMagnitude<limit*limit)occupied.Add(f.entityPool[i].pos);
                for(int i=1;i<f.prebuildCursor;i++)if(f.prebuildPool[i].id==i&&(f.prebuildPool[i].pos-origin*radius).sqrMagnitude<limit*limit)occupied.Add(f.prebuildPool[i].pos);
                for(int i=1;i<f.veinCursor;i++)if(f.veinPool[i].id==i&&(f.veinPool[i].pos-origin*radius).sqrMagnitude<limit*limit)veins.Add(f.veinPool[i].pos);
                var all=new List<Site>();
                for(int j=-4;j<=4;j++)for(int i=-4;i<=4;i++){
                    var point=planet.aux.Snap((origin*radius+step*9*(east*i+north*j)).normalized*radius,true);
                    var u=point.normalized;var ex=Vector3.Cross(Vector3.up,u).normalized;var ey=Vector3.Cross(u,ex).normalized;
                    for(int a=0;a<2;a++){
                        var v=new Site{Pos=point,Distance=Vector3.Distance(point,GameMain.mainPlayer.position),Width=a==0?bp.dragBoxSize_x:bp.dragBoxSize_y,Height=a==0?bp.dragBoxSize_y:bp.dragBoxSize_x,Rotate=a==1};
                        float w=(v.Width*.5f+2)*step,h=(v.Height*.5f+2)*step;
                        float lat=Mathf.Asin(u.y);
                        int band=PlanetGrid.DetermineLngSegmentCountFromRad(lat,segments);
                        float hi=lat+h/radius,lo=lat-h/radius;
                        v.Cross=hi>1.54f||lo< -1.54f||band!=PlanetGrid.DetermineLngSegmentCountFromRad(lo,segments)||band!=PlanetGrid.DetermineLngSegmentCountFromRad(hi,segments);
                        Func<Vector3,bool> inside=p=>Mathf.Abs(Vector3.Dot(p-point,ex))<w&&Mathf.Abs(Vector3.Dot(p-point,ey))<h;
                        v.Overlap=occupied.Count(inside);v.Veins=veins.Count(inside);
                        if(planet.waterItemId!=0)for(int dy=-3;dy<=3;dy++)for(int dx=-3;dx<=3;dx++){
                            var pos=(point+ex*(dx*w/3)+ey*(dy*h/3)).normalized;
                            if(planet.data.QueryModifiedHeight(pos)<radius+planet.waterHeight-.1f)v.Wet++;
                        }
                        all.Add(v);
                    }
                }
                foreach(var v in all.OrderBy(z=>z.Cost)){
                    if(sites.Any(q=>(q.Pos-v.Pos).sqrMagnitude<100))continue;
                    sites.Add(v);if(sites.Count==3)break;
                }
            }
            Go(Page.Terrain);Dirty();
        }
        void TerrainPage(){
            Section("附近选址",sitePlan.dragBoxSize_x+" × "+sitePlan.dragBoxSize_y+" 格");
            Label(body,"按两种朝向检查玩家附近 81 个中心点，优先避开纬线变化、已有设施和水面。",35,101,827,47,16,Mute);
            int k=0;
            foreach(var z in sites){
                var v=z;
                var row=Round(body,32,168+k*86,840,77,k++==0?Selected:Panel,10);
                Title(row,v.Distance.ToString("0")+" 米    "+(v.Rotate?"转 90°":"原方向"),16,0,216,77,17);
                Label(row,(v.Cross?"跨纬线   ":"")+"已有设施 "+v.Overlap+"   水面采样 "+v.Wet+" / 49   矿点 "+v.Veins,237,0,350,77,15,v.Cost>=90?Gold:Teal);
                ButtonAt(row,"标记",595,17,96,43,delegate{MarkPoint(v.Pos,"推荐中心");Hide();},0,15);
                ButtonAt(row,"标记并预览",703,17,122,43,delegate{
                    if(!MonitorReady()){Alert("请先回到建造星球。");return;}
                    PreviewPage(sitePlan);
                    if(pendingLayout!=null){MarkPoint(v.Pos,"图纸中心");rotating=v.Rotate?90:0;}
                },1,15);
            }
            if(k==0)Center(body,"降落到建造星球后可检查地形。",40,228,822,112,18,Mute);
            Label(body,"十字标记保留 90 秒。采样可能漏掉狭窄水面和建筑边缘，最终以游戏放置检查为准。",35,439,828,42,15,Mute);
            Rule();ButtonAt(body,"重新选址",32,518,174,46,delegate{OpenTerrain(sitePlan);},0,16);
            ButtonAt(body,"返回建造",662,516,210,52,Back,2,17);
        }
    }
}
