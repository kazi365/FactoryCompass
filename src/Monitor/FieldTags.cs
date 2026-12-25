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
        sealed class FieldTag {
            // Foot tells the parts apart, Top is where the label hangs.
            internal Vector3 Foot,Top;
            internal readonly List<TagRow> Rows=new List<TagRow>();
            internal Observation Stop;
            internal float Away,Ran=-99;
            internal RectTransform Body,Stem;
            internal Vector2 Size;
            internal bool Brief;
        }
        // A stopped machine is told by its picture, an inlet by its rate.
        const float TagReach=120,TagDetail=55,StopDetail=22;
        const int TagLimit=14;
        readonly List<FieldTag> siteTags=new List<FieldTag>(),stopTags=new List<FieldTag>(),nearTags=new List<FieldTag>();
        readonly List<Rect> tagBoxes=new List<Rect>();
        FactoryScan taggedScan;
        RectTransform tagRoot;
        Canvas tagCanvas;
        float nextTags;
        int siteTagKey;

        void DropTags(List<FieldTag> tags){
            foreach(var t in tags)if(t.Body!=null)Destroy(t.Body.gameObject);
            tags.Clear();nextTags=0;
        }
        void CloseTags(){
            DropTags(siteTags);DropTags(stopTags);nearTags.Clear();taggedScan=null;
            if(tagRoot!=null)Destroy(tagRoot.gameObject);
            tagRoot=null;tagCanvas=null;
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
            siteTagKey=key;DropTags(siteTags);
            if(w==null)return;
            var f=w.Watch.Factory;var towers=new Dictionary<int,FieldTag>();
            Func<int,Vector3,FieldTag> tag=(id,pos)=>{
                FieldTag t;
                if(towers.TryGetValue(id,out t))return t;
                int model=id>0?f.entityPool[id].modelIndex:f.prebuildPool[-id].modelIndex;
                t=new FieldTag{Foot=pos,Top=TagTop(pos,model)};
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
                if(Time.unscaledTime>=nextTags){nextTags=Time.unscaledTime+.25f;PickTags();}
                DrawTags(cam);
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
            foreach(var t in siteTags.Concat(stopTags))if(t.Body!=null&&!nearTags.Contains(t))t.Body.gameObject.SetActive(false);
            // The nearest one is drawn last, over the others.
            foreach(var t in nearTags)if(t.Body!=null)t.Body.SetAsFirstSibling();
        }
        void DrawTags(Camera cam){
            if(tagRoot==null){
                tagRoot=Box(transform,"Factory Compass Field Labels",0,0,10,10);
                tagCanvas=tagRoot.gameObject.AddComponent<Canvas>();
                tagCanvas.renderMode=RenderMode.ScreenSpaceOverlay;tagCanvas.sortingOrder=29380;
            }
            if(!tagCanvas.enabled)tagCanvas.enabled=true;
            float ui=Mathf.Clamp(Mathf.Min(Screen.width/1920f,Screen.height/1080f),.7f,2.4f);
            tagCanvas.scaleFactor=ui;
            // Clear of the window in the corner and of the game's own bar.
            tagBoxes.Clear();
            if(followCard!=null&&followCanvas.enabled)
                tagBoxes.Add(new Rect(followCard.anchoredPosition.x*ui,-followCard.anchoredPosition.y*ui,followCard.sizeDelta.x*ui,followCard.sizeDelta.y*ui));
            var screen=new Vector2(Screen.width,Screen.height-100*ui);
            var eye=cam.transform.position;
            float ground=Mathf.Min(GameMain.localPlanet.realRadius,GameMain.mainPlayer.position.magnitude)-.5f;
            bool pinned=pinPlanet!=null&&PinValid();int shown=0;
            foreach(var t in nearTags){
                bool fits=false;
                Vector3 edge;
                if(shown<TagLimit&&!(pinned&&(t.Foot-pin).sqrMagnitude<4)&&!MarkerView.Beyond(eye,t.Top,ground,out edge)){
                    var p=cam.WorldToScreenPoint(t.Top);
                    if(p.z>0){
                        ShapeTag(t,t.Away>(t.Stop!=null?StopDetail:TagDetail)+(t.Brief?-4:4));
                        float size=TagLayout.Scale(t.Away,TagReach);Rect box;
                        var spot=new Vector2(p.x,Screen.height-p.y);
                        fits=TagLayout.Place(tagBoxes,spot,t.Size*size*ui,10*ui*size,70*ui,screen,out box);
                        if(fits){
                            shown++;
                            t.Body.localScale=new Vector3(size,size,1);
                            t.Body.anchoredPosition=new Vector2(box.x/ui,-box.y/ui);
                            t.Stem.sizeDelta=new Vector2(2,Mathf.Max(0,spot.y-box.yMax)/(ui*size));
                        }
                    }
                }
                if(t.Body!=null&&t.Body.gameObject.activeSelf!=fits)t.Body.gameObject.SetActive(fits);
            }
        }
        void ShapeTag(FieldTag t,bool brief){
            if(t.Body!=null&&t.Brief==brief)return;
            if(t.Body!=null)Destroy(t.Body.gameObject);
            t.Brief=brief;
            const int line=26,text=15;
            var rows=t.Rows;
            // Far away: all pictures in one line, and the word they share.
            string word=brief?rows.Select(r=>r.Word).FirstOrDefault(w=>w!="")??"":"";
            float wide=brief?rows.Count(r=>r.Item>0)*25+(word==""?0:BarText(word,text,false)+4):
                rows.Max(r=>(r.Item>0?27:0)+BarText(r.Text,text,false));
            t.Size=new Vector2(Mathf.Ceil(wide)+22,(brief?1:rows.Count)*line+4);
            var body=t.Body=Box(tagRoot,"Label",0,0,t.Size.x,t.Size.y);
            t.Stem=Tile(body,t.Size.x/2-1,t.Size.y,2,8,Gold);
            Round(body,0,0,t.Size.x,t.Size.y,C(0x0b1624,.9f),5);
            Round(body,0,0,4,t.Size.y,Gold,2);
            float x=12,y=2;
            foreach(var r in rows){
                if(r.Item>0)MapIcon(body,r.Item,x,y+2,22);
                if(brief){if(r.Item>0)x+=25;continue;}
                BarLabel(body,r.Text,x+(r.Item>0?27:0),y,wide+4,line-1,text,Ice,false);
                y+=line;
            }
            if(word!="")BarLabel(body,word,x+2,y,wide+4,line-1,text,Gold,false);
        }
    }
}
