using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        // Use the finished graph and the same measured snapshot as its planner.
        // A manual choice, or an ingredient pinned further upstream, can
        // already require local production without the other target.
        int IndependentNotice(RectTransform tree,int width,int bottom,SupplyChain result,
            Dictionary<int,LocalFeed> feeds,IEnumerable<int> pins,HashSet<int> outside,
            Func<int,bool> editable,Action<int> supply){
            if(!AtWorkspace||Target==null||result==null||feeds==null||feeds.Count==0||
                workspace.Feed==SupplyPreset.Raw)return bottom;
            var other=workspace.IndependentInputs(Target.Inventory,new int[0],outside);
            if(other.Count==0)return bottom;
            var keep=new HashSet<int>(pins);
            if(Target.Inventory)keep.UnionWith(workspace.Shelves.Select(t=>t.Item));
            result.KeepConsumers(keep,outside);
            var skipped=new List<int>();
            foreach(var n in result.Steps){
                LocalFeed feed;
                if(!n.IsFinal&&n.Recipe!=null&&n.Import==0&&other.Contains(n.Id)&&!keep.Contains(n.Id)&&
                    feeds.TryGetValue(n.Id,out feed)&&feed.Covers(n.Input)&&editable(n.Id))skipped.Add(n.Id);
            }
            if(skipped.Count==0)return bottom;
            var ticket=new WorkspaceTicket(workspace);
            const int pitch=46;
            int height=Math.Min(2,skipped.Count)*pitch;
            int w=width-20-(skipped.Count>2?9:0);
            Rows(tree,"independent-supply",9,bottom-height,width-20,height,skipped.Count,pitch,(host,i)=>{
                int id=skipped[i];
                var cell=Round(host,0,2,w,pitch-4,AmberBg,4);
                string message="因独立生产，未使用本星现有的 "+World.Name(id)+"，可设为外供";
                Label(cell,message,7,0,w-84,pitch-4,12,Gold);
                var button=ButtonAt(cell,"设为外供",w-72,6,66,30,delegate{
                    if(AtWorkspace&&workspace.Accepts(ticket))supply(id);
                },1,12);
                HintOn(button,message);
            },false);
            return bottom-height;
        }
    }
}
