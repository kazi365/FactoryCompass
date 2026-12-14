using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {

        static int MaxStationStack(){return World.Playing?Math.Max(1,Math.Min(4,GameMain.history.stationPilerLevel)):4;}
        void ConfigureLine(Stock s){
            s.Narrow=lineUi.FormMode==4;s.SelfSpray=lineUi.CoatFeed&&planner.Spray!=0;
            s.Reverse=lineUi.ReverseLine;s.SiteWidth=lineUi.SiteW;s.SiteHeight=lineUi.SiteH;
            s.Dock=lineUi.StationMode;s.DockSide=lineUi.StationMode==0?0:lineUi.DockSide;s.Trade=new Dictionary<int,int>(lineUi.Trades);
            int maxStack=MaxStationStack();
            s.StationStack=lineUi.StationMode==0?1:lineUi.DockStack==0?(World.Playing?maxStack:1):Math.Min(maxStack,lineUi.DockStack);
            s.DockWarper=lineUi.StationMode==2&&lineUi.DockWarper;
            s.Fractionate=lineUi.Product==GameIds.Deuterium&&lineUi.Fractionate;
            s.LoopRecipe=!s.Fractionate&&lineUi.LoopRecipe>0&&planner.Loops.ContainsKey(lineUi.LoopRecipe)&&planner.Loops[lineUi.LoopRecipe].Out.Contains(lineUi.Product)?lineUi.LoopRecipe:0;
            s.RowPolicy=lineUi.FormMode;s.Cluster=lineUi.FormMode==2;
            if(lineUi.FormMode==3){s.RowSpan=32;s.RowPolicy=1;}
            s.PreferHistory=lineUi.LikeHistory;
            if(!lineUi.LikeHistory)return;
            var list=patterns.Where(p=>p.Machines>0&&p.Sequence.Contains(lineUi.Product))
                .OrderByDescending(p=>stars.Contains(p.Source.Key)).ThenBy(p=>p.Density).Take(12).ToList();
            if(list.Count==0)return;
            s.RefCount=list.Count;
            Func<Pattern,double> weight=p=>stars.Contains(p.Source.Key)?5:1;
            Func<Func<Pattern,double>,double> avg=fn=>list.Sum(p=>weight(p)*fn(p))/list.Sum(weight);
            s.RefBelts=avg(p=>p.Belts/(double)p.Machines);
            s.RefPiles=avg(p=>p.Piles/(double)p.Machines);
            s.RefForks=avg(p=>p.Forks/(double)p.Machines);
            s.RefDirect=avg(p=>p.Direct/(double)p.Machines);
            s.RefArea=avg(p=>p.Density);
            s.RefPitch=(int)Math.Round(avg(p=>p.Pitch));s.RefRun=(int)Math.Round(avg(p=>p.Run));

            var order=list[0].Sequence.ToArray();s.Pattern=i=>{int n=Array.IndexOf(order,i);return n<0?10000+i:n;};
        }
    }
}
