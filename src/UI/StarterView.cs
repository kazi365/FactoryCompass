using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        const int StarterHeight=232;
        List<StarterSet> StarterSets(){
            int limit=!World.Playing||World.Limit<0?int.MaxValue:World.Limit;
            return StarterSet.For(World.Stage(),limit,UnlockedProduct,id=>ShelfRestriction(id)=="");
        }
        // One card for each part of the game. A row adds one goal, the button all of them.
        void StarterCards(Transform host,float x,float y,float w){
            const int gap=14,side=16;
            float each=(w-2*gap)/3,inner=each-2*side;
            var sets=StarterSets();
            for(int i=0;i<sets.Count;i++){
                var set=sets[i];
                var card=Round(host,x+i*(each+gap),y,each,StarterHeight,Panel,9);
                Title(card,set.Name,side,12,120,32,18);
                if(!set.Open)Right(card,"未解锁",side+120,12,inner-120,32,13,Ghost);
                else if(set.Now&&World.Playing)Right(card,"适合现在",side+120,12,inner-120,32,13,Teal);
                float at=52;
                foreach(var g in set.Goals){
                    var goal=g;bool line=goal.Item>0,usable=goal.Open||line,locked=set.Open&&!goal.Open;
                    var row=Round(card,side,at,inner,36,goal.Open?Strip:C(0x1a2c41,.6f),6);
                    at+=41;
                    if(line){
                        Icon(row,goal.Item,7,6,24);
                        Label(row,World.Name(goal.Item),38,0,inner-108,36,13,goal.Open?Ice:Ghost);
                    }else{
                        Label(row,"超市",8,0,36,36,13,goal.Open?Ice:Ghost);
                        float step=Math.Min(29,(inner-(locked?104:50))/goal.Shelves.Length);
                        for(int k=0;k<goal.Shelves.Length;k++)Icon(row,goal.Shelves[k],46+k*step,18-Math.Min(24,step)/2,Math.Min(24,step));
                    }
                    if(line||locked)Right(row,locked?"未解锁":goal.Rate+"/分",inner-68,0,60,36,13,goal.Open?Mute:Ghost);
                    HintOn(row,(line?World.Name(goal.Item):string.Join("、",goal.Shelves.Select(id=>World.Name(id)).ToArray()))+
                        (goal.Open?"    ·    只加这一项":usable?"    ·    尚未解锁，可先试算":"    ·    尚未解锁"));
                    if(usable)ActionOn(row,()=>UseStarter(new[]{goal}));
                }
                ButtonAt(card,set.Open?"添加这组":"先试算",side,StarterHeight-52,inner,38,()=>UseStarter(set.Taken),set.Now?2:0,14);
            }
        }
        void UseStarter(IEnumerable<StarterGoal> goals){
            StartWorkspace();
            var added=new List<ProductionTarget>();
            foreach(var goal in goals){
                foreach(int id in goal.Shelves)added.Add(workspace.Add(id,StackFor(id),true));
                if(goal.Item==0)continue;
                // A row that is on the list already keeps the rate it was given.
                bool known=workspace.Find(goal.Item,false)!=null;
                var row=workspace.Add(goal.Item,StackFor(goal.Item));
                if(!known)row.Rate=goal.Rate.ToString();
                added.Add(row);
            }
            if(added.Count>0)workspace.Select(added[0]);
            ShowTarget();
        }
    }
}
