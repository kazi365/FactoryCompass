using System;
using UnityEngine;

namespace FactoryCompass {
    // A target on this planet. The game's navigation only accepts planets,
    // drops and enemies, so reuse its line and ring visuals. They belong to a
    // shared pool and are never saved.
    public sealed partial class Assistant {
        const float ArriveRange=15,BeamHeight=40;
        Vector3 pin;
        int pinEntity;
        float pinEnd;
        bool pinStays,pinNear,pinFailed;
        string pinName="";
        WeakReference pinPlanet;
        LineGizmo pinGuide,pinBeam;
        CircleGizmo pinRing;
        GUIStyle pinStyle;

        void MarkEntity(PlanetFactory f,int id){
            if(!World.Playing||GameMain.localPlanet==null||GameMain.localPlanet.factory!=f||id<=0||id>=f.entityCursor||f.entityPool[id].id!=id){Alert("设备已变化，刷新诊断再定位。");return;}
            MarkPoint(f.entityPool[id].pos,World.Name(f.entityPool[id].protoId)+" #"+id,id);HideForMarker();
        }
        // A building site stays marked while the player stands on it to build.
        void MarkPoint(Vector3 pos,string name,int entity=0,bool stays=false){
            StopTravel();CloseMarker();
            pin=pos;pinPlanet=new WeakReference(GameMain.localPlanet);pinName=name;pinEntity=entity;
            pinStays=stays;pinNear=false;pinEnd=Time.unscaledTime+(stays?300:600);
        }
        bool PinValid(){
            if(pinPlanet==null)return false;
            if(!World.Playing||GameMain.localPlanet==null||pinPlanet.Target!=GameMain.localPlanet||
                GameMain.mainPlayer==null||Time.unscaledTime>pinEnd)return false;
            if(pinEntity<=0)return true;
            var f=GameMain.localPlanet.factory;
            return f!=null&&pinEntity<f.entityCursor&&f.entityPool[pinEntity].id==pinEntity&&
                (f.entityPool[pinEntity].pos-pin).sqrMagnitude<=1;
        }
        void MarkerTick(){
            if(pinPlanet==null)return;
            if(!PinValid()){pinPlanet=null;CloseMarker();return;}
            bool near=Vector3.Distance(GameMain.mainPlayer.position,pin)<(pinNear?ArriveRange+5:ArriveRange);
            // Leave time to pick the machine out of its neighbours.
            if(near&&!pinNear&&!pinStays)pinEnd=Mathf.Min(pinEnd,Time.unscaledTime+20);
            pinNear=near;
            if(pinFailed)return;
            // The on-screen label still works if a game update changes these.
            try{DrawMarker();}
            catch(Exception ex){pinFailed=true;CloseMarker();Logger.LogWarning("Marker visuals unavailable: "+ex.Message);}
        }
        // A closed gizmo returns to the pool and loses its tag, so a line the
        // game has since taken for itself is never touched.
        bool Mine(GizmoBase gizmo){return gizmo!=null&&ReferenceEquals(gizmo.relateObject,this);}
        LineGizmo PinLine(Vector3 from,Vector3 to,float width,float alpha,bool curved){
            var line=LineGizmo.Create(1,from,to);
            line.relateObject=this;line.autoRefresh=true;line.multiplier=1.5f;line.alphaMultiplier=alpha;
            line.width=width;line.color=Configs.builtin.gizmoColors[4];line.spherical=curved;line.Open();
            return line;
        }
        void DrawMarker(){
            var player=GameMain.mainPlayer;
            if(player.controller==null||!player.controller.modelVisible){CloseMarker();return;}
            var up=pin.normalized;
            if(!Mine(pinBeam))pinBeam=PinLine(pin,pin+up*BeamHeight,1.2f,.6f,false);
            if(!Mine(pinRing)){
                pinRing=CircleGizmo.Create(4,pin+up*.4f,pinEntity>0?4:7);
                pinRing.relateObject=this;pinRing.color=Configs.builtin.gizmoColors[4];pinRing.multiplier=2;
                pinRing.fadeInScale=1.8f;pinRing.fadeInTime=.3f;pinRing.rotateSpeed=-60;pinRing.Open();
            }
            if(pinNear){
                if(Mine(pinGuide))pinGuide.Close();
                pinGuide=null;return;
            }
            // Follow the ground, a straight line would run through the planet.
            // Meet the beam above the roofs so that buildings do not hide it.
            var from=player.position;var to=pin+up*8;
            if(!Mine(pinGuide))pinGuide=PinLine(from,to,.6f,.45f,true);
            pinGuide.startPoint=from;pinGuide.endPoint=to;
        }
        void OnGUI(){
            if(pinPlanet==null||visible||!ready||Event.current.type!=EventType.Repaint||VFInput.inFullscreenGUI||!PinValid())return;
            var cam=GameCamera.main;if(cam==null)return;
            float scale=Mathf.Max(.8f,Screen.height/1080f);
            var middle=new Vector2(Screen.width*.5f,Screen.height*.5f);
            Vector3 seen=cam.WorldToScreenPoint(pin+pin.normalized*8);
            // GUI coordinates run downwards. Points behind are mirrored.
            var aim=new Vector2(seen.x-middle.x,middle.y-seen.y);
            if(seen.z<0)aim=-aim;
            float w=middle.x-190*scale,h=middle.y-110*scale;
            bool away=seen.z<0||Mathf.Abs(aim.x)>w||Mathf.Abs(aim.y)>h;
            if(away){
                if(aim.sqrMagnitude<1)aim=Vector2.up;
                aim*=Mathf.Min(w/Mathf.Max(.01f,Mathf.Abs(aim.x)),h/Mathf.Max(.01f,Mathf.Abs(aim.y)));
            }
            var at=middle+aim;
            var old=GUI.color;var matrix=GUI.matrix;
            if(pinStyle==null)pinStyle=new GUIStyle{alignment=TextAnchor.MiddleCenter,font=font};
            pinStyle.normal.textColor=Color.white;
            try{
                if(away){
                    GUI.color=Teal;pinStyle.fontSize=Mathf.RoundToInt(34*scale);
                    GUIUtility.RotateAroundPivot(Mathf.Atan2(aim.x,-aim.y)*Mathf.Rad2Deg,at);
                    GUI.Label(new Rect(at.x-30*scale,at.y-30*scale,60*scale,60*scale),"▲",pinStyle);
                    GUI.matrix=matrix;
                    // Keep the label between the arrow and the middle.
                    at+=(middle-at).normalized*70*scale;
                }else if(pinFailed){
                    GUI.color=Teal;
                    GUI.DrawTexture(new Rect(at.x-18*scale,at.y-2*scale,36*scale,4*scale),Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(at.x-2*scale,at.y-18*scale,4*scale,36*scale),Texture2D.whiteTexture);
                }
                string text=pinName+"    "+(pinNear?"就在附近":Vector3.Distance(GameMain.mainPlayer.position,pin).ToString("0")+" 米");
                pinStyle.fontSize=Mathf.RoundToInt(19*scale);
                float width=pinStyle.CalcSize(new GUIContent(text)).x+40*scale,height=38*scale;
                var box=new Rect(at.x-width/2,at.y-(away?height/2:height+16*scale),width,height);
                GUI.color=new Color(.03f,.07f,.12f,.88f);GUI.DrawTexture(box,Texture2D.whiteTexture);
                GUI.color=Teal;GUI.DrawTexture(new Rect(box.x,box.y,4*scale,height),Texture2D.whiteTexture);
                GUI.color=Color.white;GUI.Label(box,text,pinStyle);
                if(resumeScan){
                    pinStyle.fontSize=Mathf.RoundToInt(14*scale);
                    var hint=new Rect(box.x,box.yMax+2*scale,width,22*scale);
                    GUI.color=new Color(.03f,.07f,.12f,.7f);GUI.DrawTexture(hint,Texture2D.whiteTexture);
                    GUI.color=Color.white;GUI.Label(hint,toggle.Value+" 返回诊断",pinStyle);
                }
            }finally{GUI.color=old;GUI.matrix=matrix;}
        }
        void CloseMarker(){
            if(Mine(pinGuide))pinGuide.Close();
            if(Mine(pinBeam))pinBeam.Close();
            if(Mine(pinRing))pinRing.Close();
            pinGuide=pinBeam=null;pinRing=null;
        }
    }
}
