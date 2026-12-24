using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {
        // Pages drawn over the planner. Its preview stays as it is below.
        static bool Overlay(Page p){return p==Page.Enlarge||p==Page.Structure;}
        // Any two of these may run side by side. The cards at both ends name
        // the material, so a colour only keeps neighbouring lines apart.
        static readonly Color[] WireTones={C(0x3f8fe8),C(0x1fa574),C(0xc26bb5)};

        void OpenStructure(int id){
            if(!planner.Recipes.ContainsKey(id)){Alert("该物品没有配方，要靠采集。");return;}
            if(page==Page.Structure){
                if(id==lineUi.StructureItem)return;
                lineUi.StructureTrail.Push(lineUi.StructureItem);
            }else lineUi.StructureTrail.Clear();
            lineUi.StructureItem=id;
            if(page==Page.Structure)Dirty();else Go(Page.Structure);
        }
        // Back walks through the materials looked at before it leaves the page.
        bool CloseStructure(){
            if(page!=Page.Structure||lineUi.StructureTrail.Count==0)return false;
            lineUi.StructureItem=lineUi.StructureTrail.Pop();Dirty();return true;
        }
        static string Times(double n){return "×"+Num(Math.Round(n,3));}
        // The towers have the longest names. A narrow card takes the short
        // ones that the rest of the panel uses.
        static string CardName(int item,bool narrow){
            return narrow&&item==GameIds.PLS?"行星塔":narrow&&item==GameIds.ILS?"星际塔":World.Name(item);
        }

        void StructurePage(){
            int product=lineUi.StructureItem;
            BackKey();
            Icon(body,product,112,14,30);
            Title(body,World.Name(product)+"的配方结构",152,8,420,42,23);
            Tile(body,20,56,WorkWidth-40,1,LineC);
            ButtonAt(body,"规划产线",WorkWidth-232,13,110,33,()=>ToProduct(product),2,14);
            RecipeGraph graph;
            try{graph=new RecipeGraph(planner,product);}
            catch(Exception e){
                Logger.LogWarning(e);
                Center(body,"这个配方画不出结构图，可以直接规划产线",24,280,WorkWidth-48,60,14,Mute);return;
            }
            DrawStructure(graph,20,66,WorkWidth-40,CalcH-66-14);
        }
        // One card of the picture and what changes on it under the pointer.
        sealed class StructureFace {
            internal RectTransform Cell,Ring,Veil;
            // On the picture, from its top left corner.
            internal Rect Area;
            // The number next to the end of each line.
            internal readonly Dictionary<RecipeGraph.Link,Text> Shares=new Dictionary<RecipeGraph.Link,Text>();
        }
        void DrawStructure(RecipeGraph graph,float left,float top,float width,float height){
            const float caption=22,note=26;
            float gap=graph.Columns>8?24:40;
            float pitch=Mathf.Min(256,(width+gap)/graph.Columns),card=Mathf.Min(196,pitch-gap);
            float row=Mathf.Min(68,(height-caption-note)/Mathf.Max(1,graph.Height));
            float wide=pitch*(graph.Columns-1)+card,tall=row*graph.Height;
            var map=Box(body,"Structure",left+(width-wide)*.5f,top,wide,height);
            float start=caption+Mathf.Max(0,(height-caption-note-tall)*.5f);
            var lines=Box(map,"Lines",0,0,wide,height).gameObject.AddComponent<RecipeLines>();
            lines.raycastTarget=false;
            for(int c=1;c<=graph.Columns;c++)
                Center(map,c==1?"原料":c+"级",pitch*(c-1),start-caption,card,caption-2,12,Ghost);
            Func<int,float> x=level=>pitch*(level-1);
            Func<float,float> y=place=>start+row*place;
            var faces=new Dictionary<RecipeGraph.Node,StructureFace>();
            lines.Lit=trace=>LightStructure(map,faces,lines,trace);
            // Lines reach a card spread over its height, in the order in which
            // they come from above.
            foreach(var user in graph.Nodes){
                var feeds=user.In.OrderBy(l=>l.Path.Length>0?l.Path[l.Path.Length-1]:l.From.Place).ToArray();
                float high=row*user.Size-6;
                for(int i=0;i<feeds.Length;i++){
                    var link=feeds[i];
                    float end=y(user.Place)+high*((i+.5f)/feeds.Length-.5f);
                    var path=new List<Vector2>();
                    var from=new Vector2(x(link.From.Level)+card,-y(link.From.Place));
                    for(int k=0;k<link.Path.Length;k++){
                        // Pass a column level, behind its cards' gaps.
                        float at=x(link.From.Level+1+k);
                        var into=new Vector2(at,-y(link.Path[k]));
                        RecipeLines.Bend(path,from,into);
                        from=new Vector2(at+card,into.y);path.Add(from);
                    }
                    RecipeLines.Bend(path,from,new Vector2(x(user.Level),-end));
                    lines.Wires.Add(new RecipeLines.Wire{Link=link,
                        Tone=WireTones[link.From.Tone%WireTones.Length],Points=path.ToArray()});
                }
                var face=new StructureFace{Area=new Rect(x(user.Level),y(user.Place)-high*.5f,card,high)};
                faces[user]=face;
                face.Cell=StructureCard(map,graph,user,faces,lines,face.Area);
                // Next to the end of its line: how many one run takes.
                for(int i=0;i<feeds.Length;i++)
                    face.Shares[feeds[i]]=Label(face.Cell,feeds[i].Quantity.ToString(),1,high*(i+.5f)/feeds.Length-9,19,18,11,Mute,TextAnchor.MiddleCenter);
            }
            Label(map,"× 是做 1 个"+World.Name(graph.Product)+"的总用量，卡片左边是每次生产投入几个",0,start+tall+6,Mathf.Max(wide,560),20,12,Mute);
        }
        RectTransform StructureCard(RectTransform map,RecipeGraph graph,RecipeGraph.Node n,
                Dictionary<RecipeGraph.Node,StructureFace> faces,RecipeLines lines,Rect area){
            bool root=n==graph.Root,open=!root&&!n.Raw;
            float w=area.width,h=area.height;
            var cell=Round(map,area.x,area.y,w,h,root?Selected:n.Raw?C(0x1b3048,.55f):Panel,6);
            float icon=Mathf.Min(w<130?20:26,h-6),at=n.In.Count>0?18:6,text=at+icon+3;
            Icon(cell,n.Item,at,(h-icon)*.5f,icon);
            float line=Mathf.Min(18,h*.5f),lift=(h-2*line)*.5f;
            Label(cell,CardName(n.Item,w<160),text,lift,w-text-1,line,13,root?Teal:Ice,TextAnchor.MiddleLeft,root);
            Label(cell,n.Spare?"多出 "+Num(Math.Round(n.Ratio,3)):Times(n.Ratio),text,lift+line-1,w-text-3,line,12,n.Spare?Gold:root?Ice:Blue);
            DataHint(cell,()=>StructureHint(graph,n),false);
            var hover=cell.GetComponent<ItemHover>();var show=hover.Display;
            RecipeGraph.Trace trace=null;
            hover.Touch=on=>{
                if(!lines)return;
                if(on&&trace==null)trace=new RecipeGraph.Trace(n);
                lines.Show(on?trace:null);
            };
            hover.Display=on=>{
                show(on);
                if(on&&hintOwner==cell&&hintLayer&&lines&&lines.Trace!=null)PlaceClear(map,hintLayer,faces,lines);
            };
            if(open)ActionOn(cell,()=>OpenStructure(n.Item));
            return cell;
        }
        // The material under the pointer, its neighbours and the rest of its
        // chain stay bright. Everything else steps back.
        void LightStructure(RectTransform map,Dictionary<RecipeGraph.Node,StructureFace> faces,RecipeLines lines,RecipeGraph.Trace trace){
            if(!map)return;
            var tones=new Dictionary<RecipeGraph.Node,Color>();
            if(trace!=null)foreach(var wire in lines.Wires)if(trace.Rank(wire.Link)==2)
                tones[wire.Link.From==trace.Of?wire.Link.To:wire.Link.From]=wire.Tone;
            foreach(var pair in faces){
                var face=pair.Value;var area=face.Area;
                int rank=trace==null?1:trace.Rank(pair.Key);
                if(rank>1&&!face.Ring){
                    face.Ring=Round(map,area.x-2,area.y-2,area.width+4,area.height+4,Teal,8);
                    Round(face.Ring,2,2,area.width,area.height,Side,6);
                    face.Ring.SetSiblingIndex(face.Cell.GetSiblingIndex());
                }
                if(rank==0&&!face.Veil){
                    face.Veil=Round(map,area.x-1,area.y-1,area.width+2,area.height+2,C(0x0e1b2b,.74f),7);
                    face.Veil.SetSiblingIndex(face.Cell.GetSiblingIndex()+1);
                }
                if(face.Veil)face.Veil.gameObject.SetActive(rank==0);
                if(face.Ring)face.Ring.gameObject.SetActive(rank>1);
                Color tone;
                if(rank>1)face.Ring.GetComponent<Image>().color=rank==3||!tones.TryGetValue(pair.Key,out tone)?Teal:tone;
                foreach(var share in face.Shares){
                    bool own=trace!=null&&trace.Rank(share.Key)==2;
                    share.Value.color=own?Ice:Mute;
                    share.Value.fontStyle=own?FontStyle.Bold:FontStyle.Normal;
                }
            }
        }
        // Put the details where they hide nothing that belongs to the material,
        // and as close to it as that allows.
        void PlaceClear(RectTransform map,RectTransform overlay,Dictionary<RecipeGraph.Node,StructureFace> faces,RecipeLines lines){
            var trace=lines.Trace;
            var corner=window.InverseTransformPoint(map.TransformPoint(new Vector3(map.rect.xMin,map.rect.yMax,0)))-
                new Vector3(window.rect.xMin,window.rect.yMax,0);
            var own=faces[trace.Of].Area;
            var cards=faces.Select(p=>new KeyValuePair<Rect,float>(p.Value.Area,new[]{.2f,5,60,400}[trace.Rank(p.Key)])).ToList();
            var points=lines.Wires.Where(w=>trace.Rank(w.Link)==2).SelectMany(w=>w.Points.Where((p,i)=>i%2==0)).ToList();
            float width=overlay.rect.width,height=overlay.rect.height,least=float.MaxValue;
            for(float top=62;top<=window.rect.height-height-10;top+=16)for(float left=12;left<=window.rect.width-width-12;left+=16){
                var area=new Rect(left-corner.x-8,top+corner.y-8,width+16,height+16);
                float cost=.05f*(Mathf.Max(0,own.xMin-area.xMax,area.xMin-own.xMax)+Mathf.Max(0,own.yMin-area.yMax,area.yMin-own.yMax));
                foreach(var card in cards)if(card.Key.Overlaps(area))cost+=card.Value;
                if(cost>=least)continue;
                foreach(var p in points)if(p.x>area.xMin&&p.x<area.xMax&&-p.y>area.yMin&&-p.y<area.yMax)cost+=.8f;
                if(cost>=least)continue;
                least=cost;overlay.anchoredPosition=new Vector2(left,-top);
            }
        }
        HintInfo StructureHint(RecipeGraph graph,RecipeGraph.Node n){
            var info=new HintInfo{Title=World.Name(n.Item),Item=n.Item,Status=n.Spare?"副产":n.Raw?"原料":n.Level+"级"};
            if(n!=graph.Root)info.Add(n.Spare?"每个成品会多出":"每个成品要用",Num(Math.Round(n.Ratio,3)));
            if(n.Raw)return info;
            var f=n.Recipe;
            for(int i=0;i<f.In.Length;i++)info.Add(i==0?"每次投入":"",World.Name(f.In[i])+" "+f.Qty[i]);
            for(int i=0;i<f.Out.Length;i++)info.Add(i==0?"每次产出":"",World.Name(f.Out[i])+" "+f.Yield[i]);
            info.Add("每次用时",Num(Math.Round(f.Ticks/60.0/n.Machine.Speed,2))+" 秒");
            info.Add("成品每分钟 60 个",World.Name(n.Machine.Id)+" "+Num(Math.Round(n.Machines,2))+" 台");
            if(n!=graph.Root)info.Action="点一下，只看它的配方结构";
            return info;
        }
    }
}
