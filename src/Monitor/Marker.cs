using System;
using UnityEngine;

namespace FactoryCompass {
    // Unity dispatches IMGUI even if the handler would immediately return.
    // Keep it off the always-active plugin and use explicit rectangles only.
    public sealed class PinLabel : MonoBehaviour {
        internal Assistant Owner;
        void OnGUI(){
            if(Owner!=null&&Owner.isActiveAndEnabled)Owner.DrawPin();
        }
    }
    // A target on this planet. The game's navigation only accepts planets,
    // drops and enemies, so reuse its line and ring visuals. They belong to a
    // shared pool and are never saved.
    public sealed partial class Assistant {
        const float ArriveRange=15,BeamHeight=40;
        // Orange is the target's colour on the globe as well. It stands out from
        // the cyan grid lines, the sky and the sand. The game's shader brightens
        // a tint, so its lines start from a deeper shade.
        static readonly Color PinTone=C(0xff8a1f),PinShade=C(0x050a12,.85f),PinTint=new Color(1f,.4f,.06f);
        Vector3 pin;
        int pinEntity;
        float pinEnd;
        bool pinStays,pinNear,pinFailed;
        string pinName="";
        WeakReference pinPlanet;
        LineGizmo pinGuide,pinBeam;
        CircleGizmo pinRing;
        GUIStyle pinStyle;
        PinLabel pinUI;
        readonly Rect[] pinBars=new Rect[9];
        // Where the text at the target was drawn last. Labels keep off it.
        Rect pinLabel;
        int pinFrame=-9;
        Vector3[] pinTower,pinShip;

        void MarkEntity(PlanetFactory f,int id){
            if(!World.Playing||GameMain.localPlanet==null||GameMain.localPlanet.factory!=f||id<=0||id>=f.entityCursor||f.entityPool[id].id!=id){Alert("设备已变化，刷新诊断再定位。");return;}
            MarkPoint(f.entityPool[id].pos,World.Name(f.entityPool[id].protoId)+" #"+id,id);HideForMarker();
        }
        // A building site stays marked while the player stands on it to build.
        void MarkPoint(Vector3 pos,string name,int entity=0,bool stays=false){
            StopTravel();CloseMarker();
            pin=pos;pinPlanet=new WeakReference(GameMain.localPlanet);pinName=name;pinEntity=entity;
            pinStays=stays;pinNear=false;pinEnd=Time.unscaledTime+(stays?300:600);
            pinShip=null;
            pinTower=entity>0&&PinValid()?TowerPoints(GameMain.localPlanet.factory.entityPool[entity]):null;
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
            if(pinUI==null&&!visible){
                pinUI=gameObject.AddComponent<PinLabel>();
                pinUI.useGUILayout=false;pinUI.Owner=this;
            }
            if(pinUI!=null&&pinUI.enabled==visible)pinUI.enabled=!visible;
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
            line.width=width;line.color=PinTint;line.spherical=curved;line.Open();
            return line;
        }
        void DrawMarker(){
            var player=GameMain.mainPlayer;
            if(player.controller==null||!player.controller.modelVisible){CloseMarker();return;}
            var up=pin.normalized;
            if(!Mine(pinBeam))pinBeam=PinLine(pin,pin+up*BeamHeight,1.2f,.85f,false);
            if(!Mine(pinRing)){
                pinRing=CircleGizmo.Create(4,pin+up*.4f,pinEntity>0?4:7);
                pinRing.relateObject=this;pinRing.color=PinTint;pinRing.multiplier=1.5f;
                pinRing.fadeInScale=1.8f;pinRing.fadeInTime=.3f;pinRing.rotateSpeed=-60;pinRing.Open();
            }
            if(pinNear){
                if(Mine(pinGuide))pinGuide.Close();
                pinGuide=null;return;
            }
            // Follow the ground, a straight line would run through the planet.
            // Meet the beam above the roofs so that buildings do not hide it.
            var from=player.position;var to=pin+up*8;
            if(!Mine(pinGuide))pinGuide=PinLine(from,to,.8f,.8f,true);
            pinGuide.startPoint=from;pinGuide.endPoint=to;
        }
        internal void DrawPin(){
            if(pinPlanet==null||visible||!ready||Event.current.type!=EventType.Repaint||VFInput.inFullscreenGUI||!PinValid()||WindowOpen())return;
            var cam=GameCamera.main;if(cam==null)return;
            float scale=Mathf.Max(.8f,Screen.height/1080f);
            var middle=new Vector2(Screen.width*.5f,Screen.height*.5f);
            Vector3 core,edge;var frame=PinFrame(cam,scale,out core);
            // An outline of something past the horizon would lie on empty
            // ground. Point at the horizon on the way there instead.
            float ground=Mathf.Min(GameMain.localPlanet.realRadius,Mathf.Min(pin.magnitude,GameMain.mainPlayer.position.magnitude))-.5f;
            bool beyond=MarkerView.Beyond(cam.transform.position,core,ground,out edge);
            Vector3 seen=cam.WorldToScreenPoint(beyond?edge:core);
            // Points behind the camera are mirrored.
            var aim=new Vector2(seen.x-middle.x,middle.y-seen.y);
            if(seen.z<0)aim=-aim;
            bool away=seen.z<0||Mathf.Abs(aim.x)>middle.x-60*scale||Mathf.Abs(aim.y)>middle.y-60*scale;
            if(away){
                float w=middle.x-190*scale,h=middle.y-110*scale;
                if(aim.sqrMagnitude<1)aim=Vector2.up;
                aim*=Mathf.Min(w/Mathf.Max(.01f,Mathf.Abs(aim.x)),h/Mathf.Max(.01f,Mathf.Abs(aim.y)));
            }
            var at=middle+aim;
            var old=GUI.color;var matrix=GUI.matrix;
            if(pinStyle==null)pinStyle=new GUIStyle{alignment=TextAnchor.MiddleCenter,font=font};
            pinStyle.normal.textColor=Color.white;
            try{
                string text=pinName+"    "+(pinNear?"就在附近":Vector3.Distance(GameMain.mainPlayer.position,pin).ToString("0")+" 米");
                pinStyle.fontSize=Mathf.RoundToInt(19*scale);
                float width=pinStyle.CalcSize(new GUIContent(text)).x+40*scale,height=38*scale,tall=resumeScan?height+24*scale:height,top;
                bool outline=false;
                if(away){
                    PinArrow(at,Mathf.Atan2(aim.x,-aim.y)*Mathf.Rad2Deg,scale);
                    // Keep the label between the arrow and the middle.
                    var way=(middle-at).normalized;
                    at+=way*MarkerView.Clearance(way,width,tall,28*scale);top=at.y-tall/2;
                }else if(beyond){
                    PinArrow(at-new Vector2(0,19*scale),180,scale);
                    top=MarkerView.LabelTop(new Rect(at.x-19*scale,at.y-38*scale,38*scale,38*scale),at.y,tall,6*scale,Screen.height);
                }else{
                    at.x=frame.center.x;
                    var roof=cam.WorldToScreenPoint(pin+pin.normalized*8);
                    top=MarkerView.LabelTop(frame,roof.z>0?Screen.height-roof.y:frame.yMin,tall,22*scale,Screen.height);
                    outline=true;
                }
                float side=12*scale;
                var room=new Rect(Mathf.Clamp(at.x-width/2,side,Mathf.Max(side,Screen.width-width-side)),top,width,tall);
                pinLabel=MarkerView.Beside(room,FollowArea(),8*scale,new Vector2(Screen.width,Screen.height));pinFrame=Time.frameCount;
                if(outline)PinOutline(frame,at.x,pinLabel!=room?-1:top+tall<=frame.yMin?top+tall:top>=frame.yMax?top:-1,scale);
                var box=new Rect(pinLabel.x,pinLabel.y,width,height);
                GUI.color=new Color(.03f,.07f,.12f,.88f);GUI.DrawTexture(box,Texture2D.whiteTexture);
                GUI.color=PinTone;GUI.DrawTexture(new Rect(box.x,box.y,4*scale,height),Texture2D.whiteTexture);
                pinStyle.fontSize=Mathf.RoundToInt(19*scale);
                GUI.color=Color.white;GUI.Label(box,text,pinStyle);
                if(resumeScan){
                    pinStyle.fontSize=Mathf.RoundToInt(14*scale);
                    var hint=new Rect(box.x,box.yMax+2*scale,width,22*scale);
                    GUI.color=new Color(.03f,.07f,.12f,.88f);GUI.DrawTexture(hint,Texture2D.whiteTexture);
                    GUI.color=Color.white;GUI.Label(hint,toggle.Value+" 返回诊断",pinStyle);
                }
            }finally{GUI.color=old;GUI.matrix=matrix;}
        }
        // This is drawn above the game's own windows, so make way for one that
        // the player opens. The beam and the ring stay.
        bool WindowOpen(){
            var ui=UIRoot.instance==null?null:UIRoot.instance.uiGame;
            return ui!=null&&(ui.isAnyFunctionWindowActive||ui.inventoryWindow!=null&&ui.inventoryWindow.active||
                ui.escMenu!=null&&ui.escMenu.active);
        }
        // The tower selection box covers only the shaft. Project a small set of
        // world-space points from its actual model, including the upper deck.
        Vector3[] TowerPoints(EntityData e){
            if(e.stationId<=0)return null;
            var model=LDB.models.Select(e.modelIndex);
            var d=model==null?null:model.prefabDesc;
            if(d==null||!d.isStation||d.isCollectStation||d.isVeinCollector)return null;
            var mesh=d.lodMeshes!=null&&d.lodMeshes.Length>0?d.lodMeshes[0]:null;
            var points=mesh!=null&&mesh.isReadable?MarkerView.TowerOutline(mesh.vertices):null;
            if(points==null)points=MarkerView.BoxCorners(model.meshBounds);
            if(points==null)return null;
            if(d.isStellarStation){
                // The game draws idle vessels separately, outside the tower mesh.
                var ship=LDB.items.Select(ItemProto.kShipId);
                var meshes=ship==null||ship.prefabDesc==null?null:ship.prefabDesc.lodMeshes;
                if(meshes!=null&&meshes.Length>0&&meshes[0]!=null)pinShip=MarkerView.BoxCorners(meshes[0].bounds);
            }
            for(int i=0;i<points.Length;i++)points[i]=e.pos+e.rot*points[i];
            return points;
        }
        static void IncludePoint(Camera cam,Vector3 point,ref Vector2 low,ref Vector2 high){
            var p=cam.WorldToScreenPoint(point);
            if(p.z<=0)return;
            var q=new Vector2(p.x,Screen.height-p.y);
            low=Vector2.Min(low,q);high=Vector2.Max(high,q);
        }
        // Only this station's berths. A departing ship must never pull the frame
        // across the sky, and an empty berth adds no width.
        void IncludeDocked(Camera cam,PlanetFactory f,int id,ref Vector2 low,ref Vector2 high){
            var pool=f.transport==null?null:f.transport.stationPool;
            if(pool==null||id<=0||id>=pool.Length)return;
            var s=pool[id];
            if(s==null||s.entityId!=pinEntity||s.shipDiskPos==null||s.shipDiskRot==null)return;
            int count=Math.Min(s.shipDiskPos.Length,s.shipDiskRot.Length);
            for(int i=0;i<count;i++){
                if(!s.HasIdleShipIndex(i))continue;
                foreach(var corner in pinShip)
                    IncludePoint(cam,s.shipDiskPos[i]+s.shipDiskRot[i]*corner,ref low,ref high);
            }
        }
        Rect PinFrame(Camera cam,float scale,out Vector3 core){
            var turn=Quaternion.identity;var half=Vector3.zero;core=pin;
            var low=new Vector2(float.MaxValue,float.MaxValue);var high=-low;
            if(pinEntity>0){
                var f=GameMain.localPlanet.factory;
                var e=f.entityPool[pinEntity];
                if(pinShip!=null)IncludeDocked(cam,f,e.stationId,ref low,ref high);
                var item=LDB.items.Select(e.protoId);
                if(item!=null&&item.prefabDesc!=null){
                    turn=e.rot;half=item.prefabDesc.selectSize*.5f;
                    core=e.pos+turn*item.prefabDesc.selectCenter;
                }
            }
            if(pinTower!=null){
                foreach(var point in pinTower)IncludePoint(cam,point,ref low,ref high);
            }else for(int i=0;i<8;i++)
                IncludePoint(cam,core+turn*MarkerView.Corner(half,i),ref low,ref high);
            return MarkerView.Outline(low,high,6*scale,48*scale,new Vector2(Screen.width,Screen.height));
        }
        // Four corners round the target, and a stem that ties the label to it
        // unless the label is inside.
        void PinOutline(Rect r,float x,float stem,float scale){
            float t=Mathf.Round(4*scale),n=Mathf.Round(Mathf.Clamp(Mathf.Min(r.width,r.height)*.3f,12*scale,30*scale));
            for(int i=0;i<4;i++){
                bool right=(i&1)!=0,low=(i&2)!=0;
                pinBars[i*2]=new Rect(right?r.xMax-n:r.x,low?r.yMax-t:r.y,n,t);
                pinBars[i*2+1]=new Rect(right?r.xMax-t:r.x,low?r.yMax-n:r.y,t,n);
            }
            x=Mathf.Round(x-t/2);
            pinBars[8]=stem<=r.y?Rect.MinMaxRect(x,stem,x+t,r.y):Rect.MinMaxRect(x,r.yMax,x+t,stem);
            int count=stem<0?8:9;
            // All dark edges first, or one bar's edge would cut into the next.
            float edge=Mathf.Round(2*scale);
            GUI.color=PinShade;
            for(int i=0;i<count;i++){
                var b=pinBars[i];
                GUI.DrawTexture(new Rect(b.x-edge,b.y-edge,b.width+2*edge,b.height+2*edge),Texture2D.whiteTexture);
            }
            GUI.color=PinTone;
            for(int i=0;i<count;i++)GUI.DrawTexture(pinBars[i],Texture2D.whiteTexture);
        }
        void PinArrow(Vector2 at,float angle,float scale){
            var matrix=GUI.matrix;
            GUIUtility.RotateAroundPivot(angle,at);
            pinStyle.fontSize=Mathf.RoundToInt(42*scale);
            for(int i=0;i<5;i++){
                float x=i==4?0:(i&1)==0?-2*scale:2*scale,y=i==4?0:(i&2)==0?-2*scale:2*scale;
                GUI.color=i==4?PinTone:PinShade;
                GUI.Label(new Rect(at.x-30*scale+x,at.y-30*scale+y,60*scale,60*scale),"▲",pinStyle);
            }
            GUI.matrix=matrix;
        }
        void CloseMarker(){
            // Losing the 3D gizmo alone should leave the screen label usable.
            if(pinPlanet==null&&pinUI!=null)pinUI.enabled=false;
            if(Mine(pinGuide))pinGuide.Close();
            if(Mine(pinBeam))pinBeam.Close();
            if(Mine(pinRing))pinRing.Close();
            pinGuide=pinBeam=null;pinRing=null;
        }
    }
}
