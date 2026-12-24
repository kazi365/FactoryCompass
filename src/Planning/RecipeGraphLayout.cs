using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class RecipeGraph {
        // A card, or the line of a material that passes this column.
        sealed class Spot {
            internal Node Owner;
            internal bool Pass;
            internal float Place;
            internal float Size {get{return Pass?PassSize:Owner.Size;}}
            internal readonly List<Spot> Before=new List<Spot>(),After=new List<Spot>();
        }
        const float PassSize=.24f;
        internal float Height {get;private set;}

        // One line runs from every card to its farthest user, and the other
        // users branch off. Order the columns so that few lines cross, then
        // move cards level with their neighbours.
        void Arrange(){
            var columns=Enumerable.Range(0,Columns).Select(i=>new List<Spot>()).ToArray();
            var cards=new Dictionary<Node,Spot>();
            foreach(var n in Nodes){
                var card=new Spot{Owner=n};
                cards[n]=card;columns[n.Level-1].Add(card);
            }
            var lines=new Dictionary<Node,Spot[]>();
            foreach(var n in Nodes){
                var users=n.Out.Where(l=>!l.Back).ToArray();
                if(users.Length==0)continue;
                int far=users.Max(l=>l.To.Level);
                var line=new Spot[far-n.Level];
                line[0]=cards[n];
                for(int c=n.Level+1;c<far;c++){
                    var pass=new Spot{Owner=n,Pass=true};
                    columns[c-1].Add(pass);
                    Join(line[c-n.Level-1],pass);
                    line[c-n.Level]=pass;
                }
                foreach(var l in users)Join(line[l.To.Level-n.Level-1],cards[l.To]);
                lines[n]=line;
            }
            Number(columns);
            var best=columns.Select(c=>c.ToArray()).ToArray();int least=Crossings(columns);
            for(int round=0;round<24&&least>0;round++){
                bool east=round%2==0;
                for(int k=1;k<Columns;k++){
                    int c=east?k:Columns-1-k;
                    var next=columns[c].Select((s,i)=>new{S=s,I=i,At=Middle(east?s.Before:s.After,s.Place)}).OrderBy(v=>v.At).ThenBy(v=>v.I).Select(v=>v.S).ToList();
                    columns[c].Clear();columns[c].AddRange(next);
                    for(int i=0;i<next.Count;i++)next[i].Place=i;
                }
                int now=Crossings(columns);
                if(now>=least)continue;
                least=now;best=columns.Select(c=>c.ToArray()).ToArray();
            }
            for(int c=0;c<Columns;c++){columns[c].Clear();columns[c].AddRange(best[c]);}
            foreach(var c in columns){
                float y=0;
                foreach(var s in c){s.Place=y+s.Size*.5f;y+=s.Size;}
            }
            for(int round=0;round<16;round++){
                bool east=round%2==0;
                for(int k=0;k<Columns;k++)Settle(columns[east?k:Columns-1-k]);
            }
            float top=columns.Where(c=>c.Count>0).Min(c=>c[0].Place-c[0].Size*.5f);
            foreach(var c in columns)foreach(var s in c){
                s.Place-=top;Height=Math.Max(Height,s.Place+s.Size*.5f);
            }
            foreach(var n in Nodes)n.Place=cards[n].Place;
            // Neighbours that send lines get different colours.
            foreach(var c in columns){
                int tone=0;
                foreach(var s in c)if(!s.Pass&&s.After.Count>0)s.Owner.Tone=(tone++)+s.Owner.Level;
            }
            foreach(var l in Links){
                Spot[] line;
                l.Path=l.Back||!lines.TryGetValue(l.From,out line)?new float[0]:
                    line.Skip(1).Take(l.To.Level-l.From.Level-1).Select(s=>s.Place).ToArray();
            }
        }
        static void Join(Spot a,Spot b){a.After.Add(b);b.Before.Add(a);}
        static void Number(List<Spot>[] columns){
            foreach(var c in columns)for(int i=0;i<c.Count;i++)c[i].Place=i;
        }
        static float Middle(List<Spot> near,float own){return near.Count==0?own:near.Average(s=>s.Place);}
        static int Crossings(List<Spot>[] columns){
            Number(columns);
            int sum=0;
            foreach(var c in columns){
                var ends=c.SelectMany(s=>s.After.Select(t=>new[]{s.Place,t.Place})).ToArray();
                for(int i=0;i<ends.Length;i++)for(int j=0;j<i;j++)
                    if((ends[i][0]-ends[j][0])*(ends[i][1]-ends[j][1])<0)sum++;
            }
            return sum;
        }
        // Every spot wants the middle of its neighbours. Spots that would
        // overlap share the average of their wishes.
        static void Settle(List<Spot> column){
            var start=new List<float>();var mass=new List<float>();var size=new List<int>();
            float below=0;
            for(int i=0;i<column.Count;i++){
                var s=column[i];
                float wish=(Middle(s.Before,s.Place)+Middle(s.After,s.Place))*.5f-below-s.Size*.5f;
                below+=s.Size;
                float weight=s.Pass?.4f:1;int count=1;
                while(start.Count>0&&start[start.Count-1]>wish){
                    int k=start.Count-1;
                    wish=(wish*weight+start[k]*mass[k])/(weight+mass[k]);weight+=mass[k];count+=size[k];
                    start.RemoveAt(k);mass.RemoveAt(k);size.RemoveAt(k);
                }
                start.Add(wish);mass.Add(weight);size.Add(count);
            }
            float y=0;int at=0;
            for(int k=0;k<start.Count;k++)for(int n=0;n<size[k];n++,at++){
                column[at].Place=start[k]+y+column[at].Size*.5f;y+=column[at].Size;
            }
        }
    }
}
