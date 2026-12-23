using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // The whole recipe of one product, from ore to the product itself. Every
    // material stands on it once, in the column of its level.
    internal sealed partial class RecipeGraph {
        internal sealed class Node {
            internal int Item,Level;
            // Pieces for one piece of the product.
            internal double Ratio;
            internal Formula Recipe;
            internal Machine Machine;
            // Also made, but nobody on this graph takes it.
            internal bool Spare;
            internal readonly List<Link> In=new List<Link>(),Out=new List<Link>();
            internal bool Raw {get{return Recipe==null;}}
            // Machines at full speed for 60 of the product a minute.
            internal double Machines;
            // Rows from the top to its middle, its height in cards, and which
            // of the line colours it has. Set by the layout.
            internal float Place;
            internal int Tone;
            internal float Size {get{return Math.Max(1,.34f*In.Count);}}
        }
        internal sealed class Link {
            internal Node From,To;
            // Pieces in one run of the recipe.
            internal int Quantity;
            // The places where the line passes the columns between its ends.
            internal float[] Path;
            internal bool Back {get{return From.Level>=To.Level;}}
        }
        internal readonly int Product;
        internal readonly List<Node> Nodes=new List<Node>();
        internal readonly List<Link> Links=new List<Link>();
        internal Node Root {get;private set;}
        internal int Columns {get;private set;}

        internal RecipeGraph(Planner source,int product){
            Product=product;
            // Follow the recipes the player has chosen, but no outside supply:
            // the picture is about where everything comes from.
            var data=new Planner{Recipes=source.Recipes,Machines=source.Machines,Known=source.Known,CanBuild=source.CanBuild,
                Preference=source.Preference,Tier=source.Tier};
            foreach(var p in source.Choices)data.Choices[p.Key]=p.Value;
            foreach(var p in source.ByProduct)data.ByProduct[p.Key]=p.Value;
            foreach(var p in source.ByType)data.ByType[p.Key]=p.Value;
            var plan=data.Calculate(product,60);
            var craft=new CraftPlan(data,plan,product);
            var nodes=new Dictionary<int,Node>();
            Func<int,Node> node=id=>{
                Node n;
                if(!nodes.TryGetValue(id,out n))nodes[id]=n=new Node{Item=id,Level=Math.Max(1,craft.CraftLevel(id))};
                return n;
            };
            Root=node(product);
            foreach(var line in plan.Steps.Values){
                var n=node(line.Product);
                n.Recipe=line.Formula;n.Machine=line.Machine;n.Ratio+=line.Rate/60;n.Machines+=line.Equivalent;
            }
            foreach(var p in plan.Supply)if(p.Value>1e-9)node(p.Key).Ratio+=p.Value/60;
            foreach(var line in plan.Steps.Values)for(int i=0;i<line.Formula.In.Length;i++){
                var link=new Link{From=node(line.Formula.In[i]),To=nodes[line.Product],Quantity=line.Formula.Qty[i]};
                if(link.Quantity<=0)continue;
                link.From.Out.Add(link);link.To.In.Add(link);Links.Add(link);
            }
            // By-products count only where they are left over.
            foreach(var p in plan.Extra)if(p.Value>1e-9&&!nodes.ContainsKey(p.Key)){
                var n=node(p.Key);n.Ratio=p.Value/60;n.Spare=true;
                foreach(var line in plan.Steps.Values)if(line.Formula.Out.Contains(p.Key)&&line.Product!=p.Key)
                    n.Level=Math.Max(n.Level,nodes[line.Product].Level);
            }
            Nodes.AddRange(nodes.Values.OrderBy(n=>n.Level).ThenBy(n=>n.Item));
            Columns=Nodes.Max(n=>n.Level);
            Arrange();
        }
        // Everything that belongs to one material: what it is made from, back
        // to the ore, and where it ends up.
        internal sealed class Trace {
            internal readonly Node Of;
            readonly HashSet<Node> before=new HashSet<Node>(),after=new HashSet<Node>();
            internal Trace(Node of){
                Of=of;
                Walk(of,true);Walk(of,false);
            }
            void Walk(Node at,bool back){
                foreach(var link in back?at.In:at.Out){
                    var next=back?link.From:link.To;
                    if((back?before:after).Add(next))Walk(next,back);
                }
            }
            // A by-product nobody takes hangs on the recipe that leaves it over.
            static bool Leaves(Node maker,Node item){
                return item.Spare&&!maker.Raw&&maker.Recipe.Out.Contains(item.Item);
            }
            // 3 the material itself, 2 a neighbour, 1 further along, 0 not related.
            internal int Rank(Node n){
                if(n==Of)return 3;
                if(Of.In.Any(l=>l.From==n)||Of.Out.Any(l=>l.To==n)||Leaves(n,Of)||Leaves(Of,n))return 2;
                return before.Contains(n)||after.Contains(n)?1:0;
            }
            internal int Rank(Link l){
                if(l.From==Of||l.To==Of)return 2;
                return before.Contains(l.From)&&before.Contains(l.To)||after.Contains(l.From)&&after.Contains(l.To)?1:0;
            }
        }
    }
}
