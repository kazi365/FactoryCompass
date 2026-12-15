using System;
using System.Linq;
using System.Collections.Generic;

namespace FactoryCompass {
    internal sealed partial class Layout {
        internal static void OnTop(BlueprintBuilding upper,BlueprintBuilding lower,float step) {
            upper.localOffset_z=upper.localOffset_z2=lower.localOffset_z+step;
            upper.inputObj=lower;upper.tempInputObjIdx=lower.index;
            upper.inputFromSlot=upper.outputFromSlot=15;upper.inputToSlot=upper.outputToSlot=14;
        }
        // Ports are in the blueprint grid. Refineries are rotated so oil arrives on the north face.
        static End Socket(BlueprintBuilding m,int slot,float x,float y){
            return new End{B=m,Slot=slot,X=m.localOffset_x+x,Y=m.localOffset_y+y};
        }
        BlueprintData ProcessRow(List<Request> order,StripInfo info,int extra){
            var q=order[0];bool lab=q.Kind==2,chem=q.Kind==3,atom=q.Kind==4,oil=q.Kind==5;
            int pitch=lab?(q.Input.Length>3?9:6):chem?8:atom?(extra==0?10:14):extra>0?12:8;
            int first=oil?2:3;
            var lanes=q.Input.Select((id,j)=>new Track(id,j<3?first+j:-3-(j-3))).ToArray();
            int x=0;
            for(int k=0;k<order.Count;){
                var m=Machine(order[k++],x,0);
                if(oil)m.yaw=m.yaw2=90;
                if(lab){
                    var prior=m;
                    for(int floor=1;floor<Math.Min(LayoutLimits.LabLevels,s.LabDepth)&&k<order.Count&&order[k].FixedMachine==m.itemId;floor++){
                        var top=Machine(order[k++],x,0);OnTop(top,prior,3);prior=top;
                    }
                }
                for(int i=0;i<lanes.Length;i++){
                    var t=new Tap(m,i<3?0:2,new[]{0,-1,1}[i%3]);
                    if(chem)t.Port=Socket(m,i,.796f*(i-1),1.67f);
                    if(atom)t.Port=Socket(m,i,-.796f*(i+1),1.83f);
                    if(oil)t.Port=Socket(m,3+i,.796f*(1-i),.875f);
                    t.X=(int)Math.Round(t.Port.X);lanes[i].To.Add(t);
                }
                if(lab&&q.Input.Length>3)Output(m,q,1,5);
                else {
                    var port=chem?Socket(m,5,0,-.716f):atom?Socket(m,7,-1.59f,-1.83f):oil?Socket(m,1,0,-.875f):new End(m,2,0);
                    var box=Store(x+(atom?-2:0),lab||atom?-5:-4,q.Product,false,info.Delivery&&s.SupplyOutputs);
                    Arm(port,new End(box,0,0),q.Product);
                }
                if(extra>0){
                    var port=oil?Socket(m,7,-2.865f,0):atom?Socket(m,4,-3.82f,0):new End(m,3,0);
                    var bin=Store(x-(oil?6:atom?7:4),0,extra,false,false);
                    Arm(port,new End(bin,1,0),extra);
                }
                x+=pitch;
            }
            info.Feeds=lanes.OrderByDescending(t=>t.Y).Select(t=>t.Item).ToArray();
            int left=extra>0?-10:-6;
            for(int j=0;j<lanes.Length;j++){
                var t=lanes[j];int start=info.Delivery?left-4*(j%3):-4;
                int cy=t.Y<0?-7:first+4;
                Intake(t,start,info.Delivery,cy);
            }
            shortLinks=s.Variant%2==1;
            foreach(var line in tracks)DrawWire(line.T,line.First,line.Last,true);
            PowerStrip();
            return Finish(order,info.Delivery);
        }
        internal static Draft Process(List<Request> all,Stock source,bool bots,int extra){
            var d=new Draft();var used=source.Fresh();
            for(int next=0;next<all.Count;){
                int count=Math.Min(all.Count-next,all[0].Kind==2?8*Math.Max(1,Math.Min(LayoutLimits.LabLevels,source.LabDepth)):6);
                for(;;){
                    var trial=source.Fresh();trial.Used=new Dictionary<int,int>(used.Used);
                    var info=new StripInfo{Orders=all.GetRange(next,count),Delivery=bots,Form=6};
                    var bp=new Layout(trial).ProcessRow(info.Orders,info,extra);
                    if(source.Limit>0&&bp.buildings.Length>source.Limit){
                        if(--count==0)throw new InvalidOperationException("专用工序超过本档蓝图件数，请换传送带或升级蓝图。");
                        continue;
                    }
                    used=trial;next+=count;d.Pages.Add(bp);d.Delivery.Add(bots);d.Strips.Add(info);break;
                }
            }
            d.Bill=used.Used;return d;
        }
    }
}
