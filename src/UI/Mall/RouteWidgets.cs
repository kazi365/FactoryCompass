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
                // An empty group says nothing, so its heading is left out too.
                if(items.Count==0)continue;
                string title=direct?"原矿与流体 · 直采":"外部输入 · 需要送进来";
                bands.Add(new List<Action<RectTransform>>{host=>Label(host,title,2,2,limit-4,20,12,Mute)});
                var band=new List<Action<RectTransform>>();
                bands.Add(band);
                int used=0;
                foreach(var item in items){
                    var row=item;
                    int id=row.Item;
                    string name=World.Name(id);
                    string rate=(direct||width<440?"":row.Level+"级 · ")+row.Quantity;
                    bool second=row.Source!=null||row.Cancel!=null;
                    // Leave a gap, a miss on either button changes the plan.
                    int action=(row.Transport==null?4:second?42:35)+(row.Source!=null?27:row.Cancel!=null?24:0);
                    // A Chinese unit such as 件/批 needs two full-width glyphs.
                    int right=rate.Sum(c=>c>127?13:8)+4;
                    int w=Math.Min(limit,27+Math.Min(width<440?74:118,name.Length*13)+right+action);
                    if(used>0&&used+w>limit){
                        band=new List<Action<RectTransform>>();bands.Add(band);used=0;
                    }
                    int x=used;used+=w+4;
                    band.Add(host=>{
                        bool focused=focus==id;
                        var chip=Border(host,x,1,w,27,focused?Selected:C(0x1a3049),focused?Teal:NoEdge,5);
                        Icon(chip,id,4,4,17);
                        Label(chip,name,23,0,w-action-right-25,25,12,Ice);
                        Right(chip,rate,w-action-right-2,0,right,25,12,Mute);
                        ActionOn(chip,row.Focus);HintOn(chip,row.Tip);
                        if(row.Transport!=null)row.Transport(chip,w-action);
                        if(row.Source!=null)RouteSource(chip,w-27,2,row.Source);
                        else if(row.Cancel!=null)HintOn(ButtonAt(chip,"×",w-23,1,20,23,row.Cancel,3,14),"改回自制");
                    });
                }
            }
            // Keep the controls at the same baseline when switching targets.
            const int pitch=29,height=4*pitch;
            Rows(tree,key,9,72,width-18,height,bands.Count,pitch,(host,i)=>{
                foreach(var draw in bands[i])draw(host);
            },false);
            Tile(tree,10,75+height,width-20,1,LineC);
            return 79+height;
        }
        void RouteSource(RectTransform host,int x,int y,Action<RectTransform> open){
            var button=Round(host,x,y+1,24,19,C(0x274764),4);
            // Drawn arrows look the same with every installed font.
            Stroke(button,12,7,11,1.4f,0,Ice);Stroke(button,15.5f,5.4f,5,1.4f,-42,Ice);
            Stroke(button,12,12,11,1.4f,0,Ice);Stroke(button,8.5f,13.6f,5,1.4f,-42,Ice);
            ActionOn(button,()=>open(button));
            HintOn(button,"换配方或来源");
        }
        void RouteTools(RectTransform tree,int y,int width,int tab,bool descending,Action<int> select,
            Action sort,Action expand,string extra,Action onExtra,Action<int> preset){
            int span=width-18,view=(span-98)/2;
            int x=12+2*view;
            TabStrip(tree,9,y,2*view,27,new[]{"按等级","配方树"},tab,select);
            if(tab==1)HintOn(ButtonAt(tree,"展开",x,y,45,27,expand,5,12),"展开全部收起的分支");
            else HintOn(ButtonAt(tree,descending?"高→低":"低→高",x,y,45,27,sort,5,12),"切换等级顺序。"+LevelHelp);
            HintOn(ButtonAt(tree,extra,x+48,y,47,27,onExtra,tab==2?1:5,12),
                extra=="合计"?"只看要送进来的材料，每种一行":"切换每分钟或每秒");
            if(preset==null){
                Label(tree,"循环产线只算净消耗，内部回流不用外供",12,y+29,span-6,25,12,Mute);
                return;
            }
            int third=(span-6)/3;
            ButtonAt(tree,"全部自制",9,y+30,third,24,()=>preset(0),5,12);
            HintOn(ButtonAt(tree,"2级全外供",12+third,y+30,third,24,()=>preset(2),5,12),
                "2级材料都从外面送来，更高级的自己做。"+LevelHelp);
            HintOn(ButtonAt(tree,"2、3级全外供",15+third*2,y+30,span-2*third-6,24,()=>preset(3),5,12),
                "2级和3级材料都从外面送来，更高级的自己做。"+LevelHelp);
        }
        const string LevelHelp="1级是原矿和流体，每多加工一步加一级。";
        void RouteLevel(RectTransform host,int level,Action<bool> apply){
            int w=(int)host.sizeDelta.x;
            Label(host,level+"级材料",4,13,66,24,13,Ice,TextAnchor.MiddleLeft,true);
            int end=apply!=null?w-154:w-4;
            if(end>78)Tile(host,72,25,end-72,1,LineC);
            if(apply==null)return;
            ButtonAt(host,"本级自制",w-148,13,72,24,()=>apply(false),5,12);
            ButtonAt(host,"本级外供",w-73,13,72,24,()=>apply(true),5,12);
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
            var cell=Border(host,0,1,w,CraftPitch-3,highlight?Selected:outside?C(0x1b3450):C(0x14273c),
                highlight?Teal:NoEdge,6);
            ActionOn(cell,r.Focus);
            int x=5;
            if(r.Depth>=0){
                x+=Math.Min(w>400?156:24,r.Depth*(w>400?15:6));
                if(r.Fold!=null)ButtonAt(cell,r.Folded?"+":"−",x,4,19,19,r.Fold,0,13);
                else{
                    Tile(cell,x+9,0,1,r.Last?13:CraftPitch-5,LineC);
                    Tile(cell,x+10,13,8,1,LineC);
                }
                x+=21;
            }
            Icon(cell,r.Id,x,3,19);x+=22;
            bool narrow=w<=300;
            int right=r.Supply!=null?narrow?54:84:64;
            string name=World.Name(r.Id);
            int end=w>540?w/3:w-right;
            int textWidth=Math.Min(name.Length*15+5,end-x-(r.Source!=null?28:3));
            Label(cell,name,x,1,textWidth,20,14,highlight?Teal:Ice);
            if(r.Source!=null)RouteSource(cell,x+textWidth,0,r.Source);
            if(r.Supply!=null&&narrow)
                HintOn(ButtonAt(cell,outside?"外供":"自制",w-50,6,44,27,()=>r.Supply(!outside),outside?1:3,12),
                    outside?"现在从外面送来，点击改成自制":"现在自己做，点击改成从外面送来");
            else if(r.Supply!=null){
                // The filled half is where the material comes from now.
                ButtonAt(cell,"自制",w-82,6,37,27,()=>{if(outside)r.Supply(false);},outside?3:1,12);
                ButtonAt(cell,"外供",w-43,6,37,27,()=>{if(!outside)r.Supply(true);},outside?1:3,12);
            }else Right(cell,r.State,w-right,0,right-7,38,12,r.Target?Ice:outside?Blue:Mute);
            int available=end-x-4;
            int note=w<=540&&!string.IsNullOrEmpty(r.Total)&&available>=142?Math.Min(115,available/2):0;
            Label(cell,r.Caption,x,21,available-note,17,12,highlight?Ice:Mute);
            if(note>0)Right(cell,r.Total,w-right-note-4,21,note,17,12,Ghost);
            return cell;
        }
        void RouteFooter(RectTransform tree,int width,string count,Action cancel,Action undo,Action reset){
            Tile(tree,10,555,width-22,1,LineC);
            if(cancel!=null)ButtonAt(tree,"取消定位",10,561,82,27,cancel,0,12);
            else{
                bool rare=planner.Preference==RoutePreference.Rare;
                HintOn(ButtonAt(tree,"优先稀有矿",10,561,82,27,()=>PreferRare(!rare),rare?1:5,12),
                    "有稀有矿配方时先用稀有矿，产线和超市都按这个来    ·    "+count);
                if(width>380)Label(tree,count,102,560,width-272,29,12,Mute);
            }
            if(undo!=null)ButtonAt(tree,"撤销",width-162,561,60,27,undo,0,12);
            HintOn(ButtonAt(tree,"恢复自动",width-98,561,86,27,reset,5,12),"清掉手动改过的自制、外供和配方，重新自动选择");
        }
        void PreferRare(bool on){
            planner.Preference=on?RoutePreference.Rare:RoutePreference.Standard;
            if(MallGoals){ComputePlan(true);return;}
            lineUi.LastSources.Clear();Schedule();
        }
        bool CapacityHeader(RectTransform tree,string time,bool online){
            int wide=(int)tree.sizeDelta.x-276;
            if(!online){
                Center(tree,"进入存档后可用",10,205,256+wide,34,15,Ice,true);
                Center(tree,"会比较这条路线的需求和本星多出来的产量",9,240,258+wide,28,12,Mute);
                return false;
            }
            Title(tree,"本星能供多少",13,46,114+wide,30,14);
            ButtonAt(tree,"资源盘点",130+wide,48,76,27,OpenResourceSurvey,5,12);
            var refresh=ButtonAt(tree,"刷新",211+wide,48,53,27,RefreshProduction,5,12);
            if(!string.IsNullOrEmpty(time))HintOn(refresh,"这些数读取于 "+time);
            Label(tree,"按近 1 分钟统计，每分钟件数。供应点有货、产量比消耗多，才算能供。",13,78,251+wide,48,12,Mute,
                TextAnchor.MiddleLeft,false,true);
            return true;
        }
        // One line says what is needed and what the planet has to spare.
        RectTransform CapacityRow(RectTransform row,int i,int id,LocalFeed feed,double need,string status){
            int w=(int)row.sizeDelta.x;
            var r=Round(row,0,0,w,68,C(0x203650,.45f),6);
            Icon(r,id,6,4,18);
            Label(r,World.Name(id),29,2,w-101,20,13,Ice);
            Right(r,status,w-68,2,59,20,12,Mute);
            double gap=feed.Gap(need);
            bool covers=gap<1e-7,some=feed.Available>0;
            Label(r,"要 "+CompactRate(need)+(covers?"，本星够供":some?"，本星能供 "+CompactRate(feed.Available)+"，差 "+CompactRate(gap):
                "，本星没有富余"),9,22,w-18,19,12,covers?Teal:status=="外供"?Gold:Ice);
            string actual=feed.Measured?"现产 "+CompactRate(feed.Made)+"，现耗 "+CompactRate(feed.Used):"";
            if(feed.Net>0&&feed.Stock==0)actual+="，供应点没货";
            if(actual!="")Label(r,actual,9,42,w-86,20,12,Mute);
            return r;
        }
        void CapacityFooter(RectTransform tree,string message,Action undo){
            int wide=(int)tree.sizeDelta.x-276;
            Tile(tree,12,555,252+wide,1,LineC);
            if(undo!=null)ButtonAt(tree,"撤销",203+wide,562,60,26,undo,0,12);
            Label(tree,undo==null?message:"已调整合成路线",13,560,undo==null?251+wide:184+wide,30,12,Mute);
        }
    }
}
