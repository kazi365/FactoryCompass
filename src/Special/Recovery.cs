using System;
using System.Collections.Generic;
using System.Linq;
namespace FactoryCompass {
    internal sealed partial class Layout {
        // The same filter occupies the same side and slot on every station.
        // A parallel bank needs one terminal per material, regardless of station count.
        public BlueprintData Salvage(int[] wanted,int stations,bool shared,int reserve){
            if(wanted==null||wanted.Length<1||wanted.Length>6||wanted.Distinct().Count()!=wanted.Length||
                wanted.Any(x=>!(x>=GameIds.DarkFogMatrix&&x<=GameIds.EnergyShard||x>=GameIds.IronOre&&x<=1499)))
                throw new InvalidOperationException("选择 1 到 6 种不同的掉落物");
            if(stations<1||stations>4||reserve!=0&&reserve!=1&&reserve!=4)
                throw new InvalidOperationException("检查基站数量与预留格数");
            const int pitch=8;
            var bases=new BlueprintBuilding[stations];
            for(int j=0;j<stations;j++){
                var collect=bases[j]=Piece(s.Take(new[]{GameIds.AnalysisBase}),0,j*pitch);
                if(reserve>0){
                    collect.parameters=new int[110];collect.parameters[1]=9;
                    for(int i=0;i<wanted.Length;i++)
                        for(int k=0;k<reserve;k++)collect.parameters[10+i*reserve+k]=wanted[i];
                }
                // Keep the gap between stations clear for power and the sides for sorting.
                Piece(s.Take(new[]{GameIds.TeslaTower}),0,j*pitch-4);
            }
            for(int i=0;i<wanted.Length;i++){
                int d=i%2==0?-1:1,offset=1-i/2;
                int slot=d==1?1-offset:7+offset;
                int x=d*(3+i/2);
                var lane=new Dictionary<int,BlueprintBuilding>();
                if(shared){
                    BlueprintBuilding last=null;
                    for(int y=offset-1;y<=(stations-1)*pitch+3;y++)
                        lane[y]=last=FeedCell(last,x,y);
                    last.parameters=new[]{wanted[i],0};
                }
                for(int j=0;j<stations;j++){
                    int y=j*pitch+offset;
                    var pickup=Socket(bases[j],slot,d*1.75f,offset*.796f);
                    if(shared){
                        Arm(pickup,new End{B=lane[y],Slot=-1,X=x,Y=pickup.Y},wanted[i]);
                    }else{
                        var last=FeedCell(null,d*3,y);
                        Arm(pickup,new End{B=last,Slot=-1,X=d*3,Y=pickup.Y},wanted[i]);
                        for(int n=4;n<=6;n++)last=FeedCell(last,n*d,y);
                        last.parameters=new[]{wanted[i],0};
                    }
                }
            }
            Piece(s.Take(new[]{GameIds.TeslaTower}),0,(stations-1)*pitch+4);
            var bp=Finish(new List<Request>{new Request(GameIds.AnalysisBase,0,0,new[]{wanted[0]},new[]{1})},false);
            bp.icon0=GameIds.AnalysisBase;bp.icon1=wanted[0];bp.layout=(EIconLayout)20;
            bp.shortDesc="黑雾回收 "+stations+" 站"+(shared?"共线":"独立")+" · "+wanted.Length+" 种";
            bp.desc=(shared?"按上沿图标接走同种共线的材料。":"从每站两侧分别接出。")+"接通电网，确认自动拾取及拾取范围。"+
                string.Join("、",wanted.Select(s.Name).ToArray())+"。"+(reserve>0?"每站每种预留 "+reserve+" 格。":"")+
                "基站预留格和分拣器只负责存放及出货，请另设拾取过滤，及时清理其他物品。";
            return bp;
        }
    }
}
