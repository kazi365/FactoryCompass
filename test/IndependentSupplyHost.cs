using System;
using System.Collections.Generic;
using UnityEngine;

// Exercise the live notice and its click handler against a generated graph.
// No Unity objects are created in this host.
namespace FactoryCompass {
    static class World {
        internal static string Name(int id){return "材料"+id;}
    }
    public sealed partial class Assistant {
        readonly ProductionWorkspace workspace;
        ProductionTarget Target {get{return workspace.Selected;}}
        const bool AtWorkspace=true;
        const int AmberBg=1,Gold=2;
        readonly List<Action> buttons=new List<Action>();
        readonly List<string> labels=new List<string>();
        internal Assistant(ProductionWorkspace state){workspace=state;}
        static void Check(bool value,string reason){if(!value)throw new Exception(reason);}
        static RectTransform Round(RectTransform p,int x,int y,int w,int h,int color,int radius){return null;}
        void Label(RectTransform p,string text,int x,int y,int w,int h,int size,int color){labels.Add(text);}
        object ButtonAt(RectTransform p,string caption,int x,int y,int w,int h,Action action,int tone,int size){
            Check(caption=="设为外供"&&action!=null,"missing one-click action");
            buttons.Add(action);return action;
        }
        static void HintOn(object button,string message){}
        static void Rows(RectTransform p,string key,int x,int y,int w,int h,int count,int pitch,
            Action<RectTransform,int> draw,bool keyboard){
            Check(y>260&&h==Math.Min(count,2)*pitch,"route notice viewport");
            for(int i=0;i<count;i++)draw(null,i);
        }
        internal void CheckNotice(SupplyChain graph,int item,bool expected){
            var imported=new HashSet<int>();var pins=new HashSet<int>();
            var feed=new LocalFeed{Measured=true,Made=3600,Stock=10};
            var local=new Dictionary<int,LocalFeed>{{item,feed}};
            int bottom=Target.Inventory?494:552;
            Func<bool> offered=delegate{
                buttons.Clear();labels.Clear();
                int end=IndependentNotice(null,326,bottom,graph,local,pins,imported,id=>true,id=>imported.Add(id));
                Check(end==bottom-buttons.Count*46&&buttons.Count<=1&&buttons.Count==labels.Count,"notice layout");
                return buttons.Count==1;
            };
            Check(offered()==expected,"supply notice must match actual graph and target kind");
            if(!expected)return;
            Check(labels[0]=="因独立生产，未使用本星现有的 "+World.Name(item)+"，可设为外供","notice text");
            var old=buttons[0];
            workspace.ChangeContext();old();Check(imported.Count==0,"stale notice crossed contexts");
            feed.Measured=false;Check(!offered(),"nominal supply only");
            feed.Measured=true;feed.Stock=0;Check(!offered(),"no pickup");
            feed.Stock=1;feed.Used=feed.Made-graph.Nodes[item].Input/2;Check(!offered(),"insufficient net production");
            feed.Used=0;pins.Add(item);Check(!offered(),"explicit production already pinned");
            pins.Clear();workspace.Feed=SupplyPreset.Raw;Check(!offered(),"raw supply already pinned");
            workspace.Feed=SupplyPreset.Auto;
            Check(offered(),"action restored");
            buttons[0]();
            Check(imported.SetEquals(new[]{item})&&!offered(),"one click changes only the suggested item");
        }
    }
}
