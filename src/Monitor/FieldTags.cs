using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    // Small labels in the world: what the parts of a new building site still
    // need, and why machines stand still after the panel made way for a look
    // at them. The marker of a located target has its own, larger label.
    public sealed partial class Assistant {
        sealed class TagRow {
            internal int Item;
            // Far away there is only room for the picture and the short word.
            internal string Text="",Word="";
        }
        sealed class TagFace {
            internal RectTransform Body;
            internal Vector2 Size;
        }
        sealed class FieldTag {
            // Foot tells the parts apart, Top is where the label hangs.
            internal Vector3 Foot,Top;
            internal readonly List<TagRow> Rows=new List<TagRow>();
            internal Observation Stop;
            internal float Away,Ran=-99;
            // Both forms are kept, a crowded label changes often.
            internal TagFace Full,Small;
            internal TagState State=new TagState();
            internal bool Far;
        }
        // A stopped machine is told by its picture, an inlet by its rate.
        const float TagReach=120,TagDetail=55,StopDetail=22;
        const int TagLimit=14;
        // Off the screen, where a label waits that does not fit.
        static readonly Vector2 TagAside=new Vector2(-9999,0);
        readonly List<FieldTag> siteTags=new List<FieldTag>(),stopTags=new List<FieldTag>(),nearTags=new List<FieldTag>();
        readonly List<Rect> tagBoxes=new List<Rect>();
        FactoryScan taggedScan;
        RectTransform tagRoot;
        Canvas tagCanvas;
        float nextTags,tagTurned=-99;
        Quaternion tagView;
        int siteTagKey,tagFrame=-1;
        bool tagHook;

        void DropTags(List<FieldTag> tags){
            foreach(var t in tags)foreach(var face in new[]{t.Full,t.Small})if(face!=null)Destroy(face.Body.gameObject);
            // A click can close the site after the labels of the frame were picked.
            tags.Clear();nearTags.Clear();nextTags=0;
        }
        void CloseTags(){
            DropTags(siteTags);DropTags(stopTags);taggedScan=null;
            if(tagRoot!=null)Destroy(tagRoot.gameObject);
            tagRoot=null;tagCanvas=null;
            if(tagHook){tagHook=false;Canvas.willRenderCanvases-=PlaceTags;}
        }
        static Vector3 TagTop(Vector3 pos,int model){
            var m=LDB.models.Select(model);var d=m==null?null:m.prefabDesc;
            float high=d==null||d.isBelt?1.2f:Mathf.Clamp(d.selectCenter.y+d.selectSize.y*.5f,1.2f,40);
            return pos+pos.normalized*high;
        }
        // After every look at the site.
        void TagSite(){
            var w=follow;int key=0;
            if(w!=null){
                foreach(var g in w.Watch.Gates)if(!g.Fed)key=key*31+g.At.Id*8+g.Slot;
                foreach(var c in w.Watch.State.Carriers)key=(key*31+c.Entity)*31+c.Item*100+c.Lack;
            }
            if(key==siteTagKey)return;
            // One place less to look after is no reason for the others to change.
            var before=siteTags.ToList();
            siteTagKey=key;DropTags(siteTags);
            if(w==null)return;
            var f=w.Watch.Factory;var towers=new Dictionary<int,FieldTag>();
            Func<int,Vector3,FieldTag> tag=(id,pos)=>{
                FieldTag t;
                if(towers.TryGetValue(id,out t))return t;
                int model=id>0?f.entityPool[id].modelIndex:f.prebuildPool[-id].modelIndex;
                t=new FieldTag{Foot=pos,Top=TagTop(pos,model)};
                var same=before.FirstOrDefault(o=>o.Foot==pos);
                if(same!=null){t.State=same.State;t.Far=same.Far;}
                towers[id]=t;siteTags.Add(t);return t;
            };
            foreach(var g in w.Watch.Gates)if(!g.Fed)tag(g.At.Id,g.At.Pos).Rows.Add(new TagRow{Item=g.Item,Text=GateText(g)});
            foreach(var c in w.Watch.State.Carriers)if(c.Lack>0&&c.Entity<f.entityCursor&&f.entityPool[c.Entity].id==c.Entity)
                tag(c.Entity,f.entityPool[c.Entity].pos).Rows.Add(new TagRow{Item=c.Item,Text="缺 "+c.Lack,Word="缺"});
        }
        // Once, when the player goes to look at what the diagnosis found.
        void TagStops(){
            DropTags(stopTags);
            var scan=taggedScan=resumeScan?diagnosticsUi.Scan:null;
            if(scan==null||scan.Factory==null)return;
            var f=scan.Factory;
            foreach(var g in scan.Observations.Where(o=>o.Hits>=3&&o.Kind!=Fault.Other&&o.Kind!=Fault.Grid&&!IsSurplus(o)).GroupBy(o=>o.Entity)){
                if(g.Key<=0||g.Key>=f.entityCursor||f.entityPool[g.Key].id!=g.Key)continue;
                var first=g.OrderBy(o=>o.Kind).ThenBy(o=>o.Item).First();
                var e=f.entityPool[g.Key];
                var t=new FieldTag{Foot=e.pos,Top=TagTop(e.pos,e.modelIndex),Stop=first};
                foreach(var o in g.Where(o=>o.Kind==first.Kind).OrderBy(o=>o.Item).Take(3))t.Rows.Add(StopRow(o));
                stopTags.Add(t);
            }
        }
        static TagRow StopRow(Observation o){
            string name=World.Name(o.Item);
            switch(o.Kind){
                case Fault.Unpowered:return new TagRow{Text=o.Value<1?"没通电":"供电不足",Word=o.Value<1?"没通电":"供电不足"};
                case Fault.Blocked:return new TagRow{Item=o.Item,Text=name+"堵住了",Word="堵"};
                case Fault.Drone:return new TagRow{Item=o.Item,Text="没有运输机送"+name,Word="缺机"};
                case Fault.Vessel:return new TagRow{Item=o.Item,Text="没有运输船送"+name,Word="缺船"};
                case Fault.Range:return new TagRow{Item=o.Item,Text=name+"太远，飞不到",Word="太远"};
                default:return new TagRow{Item=o.Item,Text="缺"+name,Word="缺"};
            }
        }
        // The findings are from the moment the panel closed. What runs again
        // since then loses its label without a new diagnosis.
        static bool StillStopped(PlanetFactory f,Observation o){
            if(o.Entity>=f.entityCursor||f.entityPool[o.Entity].id!=o.Entity)return false;
            var e=f.entityPool[o.Entity];
            if(o.Kind==Fault.Unpowered)return FactoryScan.Power(f,e.powerConId)<DiagnosticClosedLoop.GridThreshold;
            if(e.assemblerId>0)return !f.factorySystem.assemblerPool[e.assemblerId].replicating;
            if(e.labId>0)return !f.factorySystem.labPool[e.labId].replicating;
            if(e.fractionatorId>0)return !f.factorySystem.fractionatorPool[e.fractionatorId].isWorking;
            if(e.powerGenId>0)return f.powerSystem.genPool[e.powerGenId].fuelCount==0&&f.powerSystem.genPool[e.powerGenId].fuelEnergy<=0;
            var s=e.stationId>0?f.transport.stationPool[e.stationId]:null;
            if(s!=null)return o.Kind==Fault.Warper?s.warperCount<=0:o.Kind==Fault.Drone?s.idleDroneCount+s.workDroneCount<=0:
                o.Kind!=Fault.Vessel||s.idleShipCount+s.workShipCount<=0;
            var d=e.dispenserId>0?f.transport.dispenserPool[e.dispenserId]:null;
            return d==null||d.storage==null||d.storage.GetItemCount(d.filter)<=0;
        }

        void TagTick(){
            if(resumeScan&&!visible){if(taggedScan!=diagnosticsUi.Scan)TagStops();}
            else if(taggedScan!=null){DropTags(stopTags);taggedScan=null;}
            if(siteTags.Count+stopTags.Count==0){if(tagRoot!=null)CloseTags();return;}
            var cam=ScreenTaken()||GameMain.localPlanet==null||GameMain.mainPlayer==null?null:GameCamera.main;
            if(cam==null){if(tagCanvas!=null)tagCanvas.enabled=false;return;}
            try{
                if(tagRoot==null){
                    tagRoot=Box(transform,"Factory Compass Field Labels",0,0,10,10);
                    tagCanvas=tagRoot.gameObject.AddComponent<Canvas>();
                    tagCanvas.renderMode=RenderMode.ScreenSpaceOverlay;tagCanvas.sortingOrder=29380;
                }
                if(!tagHook){tagHook=true;Canvas.willRenderCanvases+=PlaceTags;}
                if(Time.unscaledTime>=nextTags){nextTags=Time.unscaledTime+.25f;PickTags();}
                tagFrame=Time.frameCount;
            }catch(Exception ex){Logger.LogWarning("Field labels: "+ex);CloseTags();}
        }
        // The game moves its camera in LateUpdate. Labels placed before that
        // would trail their machines by a frame while the player turns. This
        // runs after the pictures and texts of the frame have been built, so
        // it only moves labels. One switched on here would be blank at first.
        void PlaceTags(){
            if(tagFrame!=Time.frameCount)return;
            try{
                var cam=GameCamera.main;
                if(cam!=null)DrawTags(cam);
            }catch(Exception ex){Logger.LogWarning("Field labels: "+ex);CloseTags();}
        }
        void PickTags(){
            nearTags.Clear();
            var here=GameMain.localPlanet.factory;var me=GameMain.mainPlayer.position;
            if(taggedScan!=null&&taggedScan.Factory==here)foreach(var t in stopTags){
                t.Away=(t.Foot-me).magnitude;
                if(t.Away>TagReach)continue;
                // A short pause between two batches is no reason to blink.
                if(!StillStopped(here,t.Stop))t.Ran=Time.unscaledTime;
                if(Time.unscaledTime-t.Ran>4)nearTags.Add(t);
            }
            if(follow!=null&&follow.Watch.Factory==here)foreach(var t in siteTags){
                t.Away=(t.Foot-me).magnitude;
                if(t.Away<=TagReach&&!nearTags.Any(o=>(o.Foot-t.Foot).sqrMagnitude<.25f))nearTags.Add(t);
            }
            nearTags.Sort((a,b)=>a.Away.CompareTo(b.Away));
            if(nearTags.Count>2*TagLimit)nearTags.RemoveRange(2*TagLimit,nearTags.Count-2*TagLimit);
            foreach(var t in siteTags.Concat(stopTags))if(!nearTags.Contains(t)){t.State.Hide();KeepTag(t,false);}
            foreach(var t in nearTags){
                t.Far=t.Away>(t.Stop!=null?StopDetail:TagDetail)+(t.Far?-4:4);
                if(t.Small==null)t.Small=ShapeTag(t.Rows,true);
                if(t.Full==null&&!t.Far)t.Full=ShapeTag(t.Rows,false);
                KeepTag(t,true);
            }
        }
        void DrawTags(Camera cam){
            if(!tagCanvas.enabled)tagCanvas.enabled=true;
            float ui=Mathf.Clamp(Mathf.Min(Screen.width/1920f,Screen.height/1080f),.7f,2.4f);
            tagCanvas.scaleFactor=ui;
            // Clear of the window in the corner, of the text at the located
            // target and of the game's own bar.
            tagBoxes.Clear();
            var window=FollowArea();
            if(window.width>0)tagBoxes.Add(window);
            if(Time.frameCount-pinFrame<=2)tagBoxes.Add(pinLabel);
            var screen=new Vector2(Screen.width,Screen.height-100*ui);
            var eye=cam.transform.position;
            float ground=Mathf.Min(GameMain.localPlanet.realRadius,GameMain.mainPlayer.position.magnitude)-.5f;
            bool pinned=pinPlanet!=null&&PinValid();int shown=0;
            float now=Time.unscaledTime;var view=cam.transform.rotation;
            if(Quaternion.Angle(view,tagView)>TagLayout.Turning*Time.unscaledDeltaTime)tagTurned=now;
            tagView=view;
            foreach(var t in nearTags){
                bool tried=false;
                Vector3 edge;
                if(!(pinned&&(t.Foot-pin).sqrMagnitude<4)&&!MarkerView.Beyond(eye,t.Top,ground,out edge)){
                    var p=cam.WorldToScreenPoint(t.Top);
                    if(p.z>0){
                        float size=TagLayout.Scale(t.Away,TagReach);Rect box;
                        var spot=new Vector2(p.x,Screen.height-p.y);
                        var small=t.Small.Size*size*ui;
                        tried=true;
                        var form=TagLayout.Place(tagBoxes,t.State,spot,t.Far?small:t.Full.Size*size*ui,small,10*ui*size,screen,ui,
                            shown<TagLimit,now,tagTurned,out box);
                        if(form!=TagForm.Hidden){
                            shown++;
                            var face=form==TagForm.Full?t.Full:t.Small;
                            face.Body.localScale=new Vector3(size,size,1);
                            // Whole pixels keep the text sharp. Only here, or
                            // neighbours would touch and part by rounding.
                            face.Body.anchoredPosition=new Vector2(Mathf.Round(box.x)/ui,-Mathf.Round(box.y)/ui);
                        }
                    }
                }
                if(!tried)t.State.Hide();
                if(t.Full!=null&&t.State.Form!=TagForm.Full)t.Full.Body.anchoredPosition=TagAside;
                if(t.State.Form!=TagForm.Small)t.Small.Body.anchoredPosition=TagAside;
            }
        }
        static void KeepTag(FieldTag t,bool near){
            foreach(var face in new[]{t.Full,t.Small})
                if(face!=null&&face.Body.gameObject.activeSelf!=near)face.Body.gameObject.SetActive(near);
        }
        TagFace ShapeTag(List<TagRow> rows,bool brief){
            const int line=26,text=15;
            // Far away: all pictures in one line, and the word they share.
            string word=brief?rows.Select(r=>r.Word).FirstOrDefault(w=>w!="")??"":"";
            float wide=brief?rows.Count(r=>r.Item>0)*25+(word==""?0:BarText(word,text,false)+4):
                rows.Max(r=>(r.Item>0?27:0)+BarText(r.Text,text,false));
            var face=new TagFace{Size=new Vector2(Mathf.Ceil(wide)+22,(brief?1:rows.Count)*line+4)};
            var body=face.Body=Box(tagRoot,"Label",TagAside.x,-TagAside.y,face.Size.x,face.Size.y);
            Tile(body,face.Size.x/2-1,face.Size.y,2,10,Gold);
            Round(body,0,0,face.Size.x,face.Size.y,C(0x0b1624,.9f),5);
            Round(body,0,0,4,face.Size.y,Gold,2);
            float x=12,y=2;
            foreach(var r in rows){
                if(r.Item>0)MapIcon(body,r.Item,x,y+2,22);
                if(brief){if(r.Item>0)x+=25;continue;}
                BarLabel(body,r.Text,x+(r.Item>0?27:0),y,wide+4,line-1,text,Ice,false);
                y+=line;
            }
            if(word!="")BarLabel(body,word,x+2,y,wide+4,line-1,text,Gold,false);
            return face;
        }
    }
}
