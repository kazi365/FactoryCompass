using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        // Both projections share the same columns. Each owns its scroll keys,
        // source choices, units and callbacks.
        const int RouteLeft=1108,RouteExpandedLeft=354,CraftPitch=44;
        sealed class RouteChip {
            internal int Item,Level;
            internal string Quantity,Tip;
            internal Action Focus,Cancel;
            internal Action<RectTransform> Source;
            internal Action<RectTransform,int> Transport;
        }
        int RouteInlets(RectTransform tree,int width,string key,List<RouteChip> inputs,int focus){
            int limit=width-28;
            var bands=new List<List<Action<RectTransform>>>();
            foreach(bool direct in new[]{false,true}){
                var items=inputs.Where(r=>(r.Level==1)==direct).ToList();
                string title=direct?"1级 · 原矿与流体直采":"外部输入";
                var tone=direct?Blue:Gold;
                bands.Add(new List<Action<RectTransform>>{host=>
                    Label(host,title+"  ·  "+items.Count,2,2,limit-4,20,12,items.Count>0?tone:Ghost,TextAnchor.MiddleLeft,items.Count>0)});
                if(items.Count==0)continue;
                var band=new List<Action<RectTransform>>();
                bands.Add(band);
                int used=0;
                foreach(var item in items){
                    var row=item;
                    int id=row.Item;
                    string name=World.Name(id);
                    string rate=(direct||width<440?"":"L"+row.Level+" · ")+row.Quantity;
                    int action=(row.Transport!=null?25:4)+(row.Source!=null?27:row.Cancel!=null?22:0);
                    // A Chinese unit such as 件/批 needs two full-width glyphs.
                    int right=rate.Sum(c=>c>127?13:8)+4;
                    int w=Math.Min(limit,27+Math.Min(width<440?74:118,name.Length*13)+right+action);
                    if(used>0&&used+w>limit){
                        band=new List<Action<RectTransform>>();bands.Add(band);used=0;
                    }
                    int x=used;used+=w+4;
                    band.Add(host=>{
                        bool focused=focus==id;
                        var chip=Border(host,x,1,w,23,focused?Selected:direct?C(0x13263b):AmberBg,
                            focused?Teal:direct?LineC:AmberLine,4);
                        Icon(chip,id,4,2,17);
                        Label(chip,name,23,0,w-action-right-25,21,12,Ice);
                        Right(chip,rate,w-action-right-2,0,right,21,12,tone);
                        ActionOn(chip,row.Focus);HintOn(chip,row.Tip);
                        if(row.Transport!=null)row.Transport(chip,w-action);
                        if(row.Source!=null)RouteSource(chip,w-27,0,row.Source);
                        else if(row.Cancel!=null)HintOn(ButtonAt(chip,"×",w-23,1,20,19,row.Cancel,6,14),"改回自制");
                    });
                }
            }
            // Keep the controls at the same baseline when switching targets.
            const int height=4*25;
            Rows(tree,key,9,72,width-18,height,bands.Count,25,(host,i)=>{
                foreach(var draw in bands[i])draw(host);
            },false);
            Tile(tree,10,75+height,width-20,1,LineC);
            return 79+height;
        }
        void RouteSource(RectTransform host,int x,int y,Action<RectTransform> open){
            var button=Border(host,x,y,25,21,C(0x10253a),CyanLine,3);
            Center(button,"⇄",0,0,23,19,15,Teal);
            ActionOn(button,()=>open(button));
            HintOn(button,"切换配方或直采来源");
        }
        void RouteTools(RectTransform tree,int y,int width,int tab,bool descending,Action<int> select,
            Action sort,Action expand,string extra,Action onExtra,Action<int> preset){
            int span=width-18,view=(span-98)/2;
            int x=12+2*view;
            TabStrip(tree,9,y,2*view,27,new[]{"按等级","配方树"},tab,select);
            if(tab==1)ButtonAt(tree,"展开",x,y,45,27,expand,0,12);
            else HintOn(ButtonAt(tree,descending?"高→低":"低→高",x,y,45,27,sort,0,12),"切换等级顺序");
            var other=ButtonAt(tree,extra,x+48,y,47,27,onExtra,tab==2?1:0,12);
            if(extra=="合计")HintOn(other,"进料合计 · 查看全部外部入口用量");
            if(preset==null){
                Label(tree,"专线按净消耗计入，内部回流无需外供",12,y+29,span-6,25,12,Mute);
                return;
            }
            int third=(span-6)/3;
            ButtonAt(tree,"全部自制",9,y+30,third,24,()=>preset(0),5,12);
            ButtonAt(tree,"2级全外供",12+third,y+30,third,24,()=>preset(2),5,12);
            ButtonAt(tree,"≤3级全外供",15+third*2,y+30,span-2*third-6,24,()=>preset(3),5,12);
        }
        void RouteLevel(RectTransform host,int level,Action<bool> apply){
            int w=(int)host.sizeDelta.x;
            var tag=Border(host,2,10,44,22,Selected,CyanLine,3);
            Center(tag,level+"级",0,0,42,20,12,Teal,true);
            int end=apply!=null?w-154:w-4;
            if(end>54)Tile(host,52,21,end-52,1,LineC);
            if(apply==null)return;
            ButtonAt(host,"本级自制",w-148,9,72,24,()=>apply(false),5,12);
            ButtonAt(host,"本级外供",w-73,9,72,24,()=>apply(true),5,12);
        }
        sealed class RouteEntry {
            internal int Id,Depth=-1;
            internal bool Highlight,Outside,Target,Last,Folded;
            internal string State,Caption,Total;
            internal Action Focus,Fold;
            internal Action<bool> Supply;
            internal Action<RectTransform> Source;
        }
        RectTransform RouteRow(RectTransform host,RouteEntry r){
            int w=(int)host.sizeDelta.x;
            bool highlight=r.Highlight,outside=r.Outside;
            var cell=Border(host,0,1,w,CraftPitch-3,highlight?Selected:outside?C(0x231d14):C(0x112438),
                highlight?Teal:outside?AmberLine:C(0x1c3752,.8f),4);
            ActionOn(cell,r.Focus);
            int x=5;
            if(r.Depth>=0){
                x+=Math.Min(w>400?156:24,r.Depth*(w>400?15:6));
                if(r.Fold!=null)ButtonAt(cell,r.Folded?"+":"−",x,4,19,19,r.Fold,3,13);
                else{
                    Tile(cell,x+9,0,1,r.Last?13:CraftPitch-5,LineC);
                    Tile(cell,x+10,13,8,1,LineC);
                }
                x+=21;
            }
            Icon(cell,r.Id,x,3,19);x+=22;
            int right=r.Supply!=null?84:64;
            string name=World.Name(r.Id);
            int end=w>540?w/3:w-right;
            int textWidth=Math.Min(name.Length*15+5,end-x-(r.Source!=null?28:3));
            Label(cell,name,x,1,textWidth,20,14,highlight?Teal:outside?Gold:Ice);
            if(r.Source!=null)RouteSource(cell,x+textWidth,0,r.Source);
            if(r.Supply!=null){
                ButtonAt(cell,"自制",w-82,6,37,27,()=>{if(outside)r.Supply(false);},outside?4:0,12);
                ButtonAt(cell,"外供",w-43,6,37,27,()=>{if(!outside)r.Supply(true);},outside?6:4,12);
            }else Right(cell,r.State,w-right,0,right-7,38,12,r.Target?Teal:outside?Gold:Blue);
            int available=end-x-4;
            int note=w<=540&&!string.IsNullOrEmpty(r.Total)&&available>=142?Math.Min(115,available/2):0;
            Label(cell,r.Caption,x,21,available-note,17,12,highlight?Ice:outside?Gold:Mute);
            if(note>0)Right(cell,r.Total,w-right-note-4,21,note,17,12,Ghost);
            return cell;
        }
        void RouteFooter(RectTransform tree,int width,string count,Action cancel,Action undo,Action reset){
            Tile(tree,10,555,width-22,1,LineC);
            if(cancel!=null)ButtonAt(tree,"取消定位",10,561,82,27,cancel,1,12);
            else Label(tree,count,11,560,width-181,29,12,Mute);
            if(undo!=null)ButtonAt(tree,"撤销",width-162,561,60,27,undo,1,12);
            ButtonAt(tree,"恢复自动",width-98,561,86,27,reset,0,12);
        }
        bool CapacityHeader(RectTransform tree,string title,bool online){
            int wide=(int)tree.sizeDelta.x-276;
            if(World.Playing){
                ButtonAt(tree,"资源盘点",118+wide,48,83,28,OpenResourceSurvey,0,12);
                ButtonAt(tree,"刷新",207+wide,48,57,28,RefreshProduction,1,12);
            }
            Label(tree,title,13,47,102+wide,30,12,Blue);
            if(!online){
                Center(tree,"进入存档后读取本星产能",10,187,256+wide,40,15,Ice,true);
                Center(tree,"记录实际产耗、可接余量与缺口",9,228,258+wide,31,12,Mute);
                Center(tree,"主菜单预览不计入本星供料",9,264,258+wide,30,12,Mute);
                return false;
            }
            Label(tree,"需求 / 可接 / 缺口    ·    每分钟",12,79,250+wide,24,12,Ice);
            Label(tree,"供应点有货时，按实产减实耗估算",12,103,254+wide,23,12,Mute);
            return true;
        }
        RectTransform CapacityRow(RectTransform row,int i,int id,LocalFeed feed,double need,string status){
            int w=(int)row.sizeDelta.x;
            var r=Round(row,0,0,w,68,i%2==0?Strip:Side,6);
            Icon(r,id,5,4,18);
            Label(r,World.Name(id),27,1,w-119,21,13,Ice);
            Right(r,status,w-88,1,78,21,12,feed.Covers(need)?Teal:Blue);
            double gap=feed.Gap(need);
            Label(r,CompactRate(need)+"  /  "+CompactRate(feed.Available)+"  /  "+CompactRate(gap),
                9,22,w-83,21,12,gap>.000001?Gold:Teal);
            string actual=feed.Measured?"产 "+CompactRate(feed.Made)+"   耗 "+CompactRate(feed.Used):"暂无产耗记录";
            if(feed.Net>0&&feed.Stock==0)actual+="   无货源";
            Label(r,actual,9,43,w-86,22,11,Mute);
            return r;
        }
        void CapacityFooter(RectTransform tree,string message,Action undo){
            int wide=(int)tree.sizeDelta.x-276;
            Tile(tree,12,555,252+wide,1,LineC);
            if(undo!=null)ButtonAt(tree,"撤销调整",177+wide,562,86,26,undo,1,12);
            Label(tree,undo==null?message:"已调整合成路线",13,560,undo==null?251+wide:158+wide,30,12,Mute);
        }
    }
}
