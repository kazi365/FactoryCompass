using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {
        static string RatesText(Dictionary<int,double> entries){
            return string.Join("  ",entries.Select(x=>World.Name(x.Key)+" "+x.Value.ToString("0.##")).ToArray());
        }
        // Every row of the form shares these three columns.
        void FormRow(RectTransform host,string name,float y,string note,int noteWidth=387){
            Label(host,name,20,y,82,32,13,Ice);
            if(note!="")Label(host,note,330,y,noteWidth,32,12,Mute);
        }
        void LogisticsPanel(RectTransform host,int h,bool ready){
            bool towers=lineUi.StationMode!=0;
            if(towers&&lineUi.Detail==LogisticsDetail.Ports){
                StationTrades(host,h);
                return;
            }
            Title(host,"进料和出货",20,10,300,28,14);
            FormRow(host,"进料方式",46,lineUi.Ports.Count>0?PortSummary():
                ready&&lineUi.Displayed.Pick.Modular?SplitSummary(lineUi.Displayed):
                towers?(lineUi.DockSide!=1?"同种材料满带时，会自动叠成集装再进塔":""):
                lineUi.BeltOnly?"只用传送带进料":
                AtWorkspace&&workspace.Feed==SupplyPreset.Box?"用配送箱，也可以逐项指定":"自动选，需要时才用物流塔",towers?277:387);
            TransportSelector(host,104,46,212,32,true);
            if(towers){
                ButtonAt(host,"塔内供需",627,47,90,30,delegate{lineUi.Detail=LogisticsDetail.Ports;Top("ports90");Dirty();},0,13);
                FormRow(host,"对接方式",84,"");
                Options(host,104,84,613,32,new[]{"进出都走塔","塔进料，成品走带","带进料，成品进塔"},lineUi.DockSide,k=>{lineUi.DockSide=k;Schedule();},13);
            }else{
                FormRow(host,"成品出口",84,"只改成品传送带的出法，仓库和物流塔要自己接");
                ChoiceList(host,104,84,212,32,new[]{"直出","分两路","集装","自动"},lineUi.CalcOutlet,k=>{
                    if(k==1&&!World.Item(GameIds.Splitter)||k==2&&!World.Item(GameIds.Piler)){Alert("出货设备尚未解锁");return;}
                    lineUi.CalcOutlet=k;Schedule();
                });
            }
            bool choice=!lineUi.BeltOnly&&(World.Item(GameIds.PLS)||World.Item(GameIds.ILS));
            FormRow(host,"半成品",122,!choice?(lineUi.BeltOnly?"只用传送带时，半成品本来就不进塔":"物流塔还没有解锁，半成品只走传送带"):
                lineUi.ClosedLine?"只走图里的传送带，起步快，别的工厂抢不走，占地大一些":"大单分段做，靠物流塔互送，更省地，放不下时可以试试");
            Options(host,104,122,212,32,new[]{"不进塔","可以进塔"},choice&&!lineUi.ClosedLine?1:0,k=>{
                if(!choice){if(k==1)Alert(lineUi.BeltOnly?"现在只用传送带进料，先把进料方式换成自动或物流塔":"物流塔还没有解锁");return;}
                lineUi.ClosedLine=k==0;Schedule();
            },13);
            Tile(host,20,164,697,1,LineC);
            // The power bill and the drones matter for every plan, so they are
            // on the page itself.
            if(ready)FacilityPanel(Box(host,"Facilities",0,166,host.sizeDelta.x,h-166),h-166,lineUi.Displayed.Pick,null);
            else Center(host,"出图以后，这里显示耗电和每座塔要配的运输机",20,270,697,40,14,Mute);
        }
        static string FacilityPower(ChainSheets q,bool total=true){
            string parts=q.Power<=0?"分拣和物流 "+Num(q.AuxiliaryMW)+" MW，没有记录设备功率":
                q.AuxiliaryMW>0?"生产设备 "+Num(q.Power)+" MW，分拣和物流 "+Num(q.AuxiliaryMW)+" MW":"全部是生产设备";
            return total?"共 "+Num(q.TotalMW)+" MW，"+parts:parts;
        }
        // Pass no close action on a page that already has its own way back.
        void FacilityPanel(RectTransform host,int h,ChainSheets set,Action close){
            var f=set.Facilities;var p=f.Profile;f.Staffed();
            int width=(int)host.sizeDelta.x;
            if(close!=null)ButtonAt(host,"返回",20,12,64,30,close,5,13);
            Title(host,"总功率 "+Num(set.TotalMW)+" MW",close!=null?98:20,8,300,30,16);
            var total=Box(host,"Total",close!=null?98:20,8,300,30);Fill(total,Color.clear,true);
            HintOn(total,(f.TowerMW>0||f.DispenserMW>0?"按设备满负荷、物流塔和配送器同时充电估算，平时会低一些":"按设备满负荷估算，平时会低一些")+
                (set.CourierMW>0?"    ·    生产设备里含配送飞行 "+Num(set.CourierMW)+" MW":""));
            // Name only the parts that draw power.
            double x=20;
            var parts=new[]{new{Name="生产设备",MW=set.Power},new{Name="分拣器",MW=f.SorterMW},new{Name="喷涂机",MW=f.CoaterMW},
                new{Name="集装机",MW=f.PilerMW},new{Name="配送器",MW=f.DispenserMW},new{Name="物流塔",MW=f.TowerMW}};
            var drawing=parts.Where(e=>e.MW>0).ToArray();
            foreach(var part in drawing.Length>1?drawing:drawing.Take(0)){
                string text=part.Name+"  "+Num(part.MW);
                int w=26+text.Sum(c=>c>127?13:8);
                if(x+w>width-20)break;
                Center(Round(host,(float)x,42,w,28,C(0x203650,.5f),6),text,6,0,w-12,27,12,Ice);
                x+=w+8;
            }
            bool alone=drawing.Length<2;
            int line=alone?44:80;
            Tile(host,20,line,width-40,1,LineC);
            if(f.Towers.Count==0){
                Center(host,"这份方案没有物流塔，不用配运输机和运输船",20,h/2-10,width-40,40,14,Mute);
                return;
            }
            Title(host,"每座塔至少放多少",20,line+6,260,28,14);
            Right(host,(World.Playing?"按存档科技":"按已解锁曲速")+"，运输机每次 "+p.DroneCarry+" 件，运输船每次 "+p.ShipCarry+" 件",290,line+6,width-310,28,12,Mute);
            Rows(host,"facility",20,line+38,width-40,h-line-84,f.Towers.Count,58,(row,i)=>{
                var t=f.Towers[i];
                float w=row.sizeDelta.x;
                var card=Round(row,0,0,w,54,C(0x203650,.45f),6);
                Label(card,(t.Item==GameIds.PLS?"行星塔 ":"星际塔 ")+t.Number+(set.Level.Count>1?"（第 "+t.Page+" 张）":""),12,2,180,28,13,Ice);
                string need=t.Local<=0?"":t.NoDrone?"运输机参数读不到":"运输机 "+t.Crew+" 架";
                if(t.Remote>0)need+=(need==""?"":"    ")+(t.NoWarp?"曲速没解锁，跨星系没算":
                    "运输船 "+t.Ships5+" 艘（5 光年）或 "+t.Ships10+" 艘（10 光年）    翘曲器每分钟 "+Num(t.WarperRate)+" 个");
                Right(card,need,196,2,w-208,28,13,t.NoWarp?Gold:Ice);
                string note=(t.Local>0||t.Remote>0?"每分钟":"")+(t.Local>0?"同星 "+Num(t.Local)+" 件":"")+(t.Remote>0?(t.Local>0?"、":"")+"星际 "+Num(t.Remote)+" 件":"");
                if(t.Busy.Count>0)note+="    "+string.Join("、",t.Busy.Take(3).ToArray())+(t.Busy.Count>3?" 等 "+t.Busy.Count+" 个":"")+"塔口快满";
                if(t.MissingWarper)note+="    没留翘曲器槽";
                if(f.Crowded(t))note+="    超出泊位，请分塔或让对面派一部分";
                Label(card,note,12,28,w-24,22,12,f.Alert(t)?Gold:Mute);
            });
            Label(host,"运输机按塔距估算，图外的塔按 "+(int)TowerTrips.Away+" 米算。建好后可以在跟进小窗里一次补齐。",20,h-38,width-40,28,12,Mute);
        }
        void StationTrades(RectTransform host,int h){
            ButtonAt(host,"返回",20,12,64,30,delegate{lineUi.Detail=LogisticsDetail.None;Dirty();},5,13);
            Title(host,"塔内供需",98,10,150,34,16);
            Tile(host,20,54,697,1,LineC);
            if(!HasLayout){
                Center(host,"出图以后，可以在这里设置每种物料",20,190,697,40,14,Mute);
                return;
            }
            var outputs=new HashSet<int>(lineUi.Displayed.Pick.SideOutlets.Values);
            outputs.UnionWith(lineUi.Displayed.Pick.Surplus.Keys);outputs.Add(lineUi.Product);
            var ids=lineUi.Displayed.Pick.NetInlets.Keys.Concat(outputs).Distinct().Where(i=>lineUi.Displayed.Pick.Modular||(outputs.Contains(i)?lineUi.DockSide!=1:lineUi.DockSide!=2)).ToList();
            Rows(host,"ports90",20,63,697,h-123,ids.Count,38,(r,i)=>{
                int id=ids[i],mode;lineUi.Trades.TryGetValue(id,out mode);
                Icon(r,id,4,5,23);Label(r,World.Name(id),36,1,170,32,13,Ice);
                Label(r,id==lineUi.Product?"成品，供应":outputs.Contains(id)?"副产，每分钟 "+PlantBalance.At(lineUi.Displayed.Pick.Surplus,id).ToString("0.##"):"原料，需求",212,1,136,32,12,Mute);
                if(lineUi.StationMode==2)Options(r,354,2,325,30,new[]{"同星和星际","只同星","只星际"},mode,k=>{lineUi.Trades[id]=k;Schedule();},12);
                else Label(r,"只走同星运输",354,1,211,32,12,Mute);
            });
            Label(host,"塔口已经接好，供需也设好了。运输机、运输船和对面的货源要自己准备。每座塔最多接 6 个口，不够会自动加塔。",20,h-52,697,42,12,Mute,TextAnchor.MiddleLeft,false,true);
        }
    }
}
