using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // A ring of latitude whose rows all have the same number of cells round
    // the planet. Rows count from the equator, south is negative. A cell is
    // always as tall, but its width follows the latitude: it shrinks towards
    // the pole and jumps back at the next ring.
    internal sealed class LatitudeBand {
        internal readonly int Low,High,Around,Segments;
        internal LatitudeBand(int low,int high,int around,int segments){Low=low;High=high;Around=around;Segments=segments;}
        internal int Rows {get{return High-Low+1;}}
        internal bool Middle {get{return Low<=0&&High>=0;}}
        // Rows of its two edges, nearest and farthest from the equator.
        internal int Near {get{return Middle?0:Math.Min(Math.Abs(Low),Math.Abs(High));}}
        internal int Far {get{return Math.Max(Math.Abs(Low),Math.Abs(High));}}
        internal double Degrees(double row){return row*360/(Segments*5);}
        internal double Cell(double row){return Latitude.Cell(row,Around,Segments);}
        internal double Widest {get{return Cell(Near);}}
        internal double Narrowest {get{return Cell(Far);}}
    }

    // Neighbouring bands that hold plans of the same height count as one
    // choice. A plan made for a zone has a place in each of its bands, north
    // and south of the equator.
    internal sealed class LatitudeZone {
        // Bands on the northern half, from the equator to the pole.
        internal readonly LatitudeBand[] Bands;
        internal readonly int Index,Segments;
        // Half the way round the planet is as wide as a plan should get.
        internal readonly int Rows,Columns;
        internal readonly double Widest,Narrowest;
        // The degrees the player asked for. Zero for a whole zone.
        internal readonly int Low,High;
        internal bool Cut {get{return High>0;}}
        internal LatitudeZone(int index,LatitudeBand[] bands,int low=0,int high=0){
            Index=index;Bands=bands;Low=low;High=high;Segments=bands[0].Segments;
            Rows=bands.Min(b=>b.Rows);Columns=bands.Min(b=>b.Around)/2;
            Widest=bands.Max(b=>b.Widest);Narrowest=bands.Min(b=>b.Narrowest);
        }
        internal bool Middle {get{return Bands[0].Middle;}}
        // The fewest cells between two equal bodies side by side, on any row.
        // Half their width and depth in metres: off the equator they turn
        // towards each other, so deep ones need more room.
        internal int Cells(double half,double deep){
            double line=2*Math.PI/(Segments*5);
            return Bands.Max(b=>(int)Math.Ceiling((2*half+.02)/(b.Narrowest*(1-deep*Math.Tan(b.Far*line)*line/Latitude.Row))));
        }
        // Include off-centre pieces and the depth swept as neighbouring
        // meridians converge. Use the same footprint when packing and trimming.
        internal int BodyPitch(int item,bool sideways){
            int x=sideways?1:0,y=1-x;
            double left=double.MaxValue,right=double.MinValue,depth=0;
            foreach(var b in Latitude.Body(item)){
                left=Math.Min(left,b[x]-b[x+2]);
                right=Math.Max(right,b[x]+b[x+2]);
                depth=Math.Max(depth,Math.Abs(b[y])+b[y+2]);
            }
            return right>left?Cells((right-left)*.5,depth):0;
        }
        internal int From {get{var b=Bands[0];return (int)Math.Round(b.Degrees(b.Near));}}
        internal int To {get{var b=Bands[Bands.Length-1];return (int)Math.Round(b.Degrees(b.Far));}}
        internal string Name {get{return From+"–"+To+"°";}}
        // The closest row of the zone, on the same side of the equator.
        internal int Clamp(int row){
            int near=Math.Max(Bands[0].Near,Math.Min(Bands[Bands.Length-1].Far,Math.Abs(row)));
            return row<0?-near:near;
        }
        // Its bands on both sides of the equator, south to north.
        internal LatitudeBand[] Rings(){
            return Bands.Where(b=>!b.Middle).Reverse().Select(b=>new LatitudeBand(-b.High,-b.Low,b.Around,b.Segments)).Concat(Bands).ToArray();
        }
        internal bool Holds(int row){row=Math.Abs(row);return row>=Bands[0].Near&&row<=Bands[Bands.Length-1].Far;}
    }

    internal static class Latitude {
        // The height of a cell in metres. A planet with more segments is
        // larger by the same factor, so this holds for every size.
        internal const double Row=1.2579;
        // Offsets inside a building are metres divided by this.
        internal const double Unit=1.2566371;
        internal const int Stock=200;
        // A lower band has no room for a factory with its towers.
        internal const int LeastRows=15;
        internal static double Cell(double row,int around,int segments){
            return Row*segments*5/around*Math.Cos(row*2*Math.PI/(segments*5));
        }
        static readonly Dictionary<int,LatitudeBand[]> rings=new Dictionary<int,LatitudeBand[]>();
        static readonly Dictionary<int,LatitudeZone[]> zones=new Dictionary<int,LatitudeZone[]>();
        // South to north. The caps are left out, their rows hold no factory.
        internal static LatitudeBand[] Bands(int segments){
            lock(rings){
                LatitudeBand[] all;
                if(rings.TryGetValue(segments,out all))return all;
                var list=new List<LatitudeBand>();
                int limit=segments*5/4-Math.Max(4,segments/20);
                for(int row=-limit;row<=limit;){
                    int around=BlueprintUtils.GetLongitudeSegmentCount(row,segments),end=row;
                    while(end<limit&&BlueprintUtils.GetLongitudeSegmentCount(end+1,segments)==around)end++;
                    list.Add(new LatitudeBand(row,end,around*5,segments));
                    row=end+1;
                }
                return rings[segments]=list.ToArray();
            }
        }
        internal static LatitudeZone[] Zones(int segments){
            var bands=Bands(segments);
            lock(zones){
                LatitudeZone[] all;
                if(zones.TryGetValue(segments,out all))return all;
                var list=new List<LatitudeZone>();
                var next=new List<LatitudeBand>();
                foreach(var band in bands.Where(b=>b.High>=0)){
                    if(next.Count>0&&next[0].Rows!=band.Rows){
                        list.Add(new LatitudeZone(list.Count,next.ToArray()));next.Clear();
                    }
                    if(band.Rows<LeastRows)break;
                    next.Add(band);
                }
                if(next.Count>0)list.Add(new LatitudeZone(list.Count,next.ToArray()));
                return zones[segments]=list.ToArray();
            }
        }
        static readonly Dictionary<long,LatitudeZone> cuts=new Dictionary<long,LatitudeZone>();
        // The best place for plans between two latitudes, north and south
        // alike. A sheet cannot cross from one band to the next, so this is
        // the band with the most rows left. Null when none holds a factory.
        // The same range gives the same object, plans are compared by it.
        internal static LatitudeZone Within(int segments,int low,int high){
            var all=Zones(segments);
            long key=segments*10000L+low*100+high;
            lock(cuts){
                LatitudeZone best;
                if(cuts.TryGetValue(key,out best))return best;
                double line=segments*5/360.0;
                int from=(int)Math.Ceiling(low*line-1e-6),to=(int)Math.Floor(high*line+1e-6);
                foreach(var zone in all){
                    if(zone.Bands.All(b=>b.Near>=from&&b.Far<=to)){
                        if(best==null||zone.Rows>best.Rows)best=zone;
                        continue;
                    }
                    foreach(var band in zone.Bands){
                        int far=Math.Min(band.High,to),near=band.Middle&&from==0?-far:Math.Max(band.Middle?0:band.Low,from);
                        if(far-near+1<LeastRows||best!=null&&far-near+1<=best.Rows)continue;
                        best=new LatitudeZone(zone.Index,new[]{new LatitudeBand(near,far,band.Around,segments)},low,high);
                    }
                }
                return cuts[key]=best;
            }
        }
        internal static int RowAt(int segments,double degrees){return (int)Math.Round(degrees/360*segments*5);}
        // The zone around a row, or the last one before the pole.
        internal static LatitudeZone ZoneAt(int segments,int row){
            var all=Zones(segments);
            return all.FirstOrDefault(z=>z.Holds(row))??all[all.Length-1];
        }

        // Build colliders seen from above, in metres: centre and half size
        // along the building's own right and forward, then the heights where
        // the box begins and ends. The running game is asked for its own boxes.
        // This table, from version 0.10.35, stands in where there is no game.
        static readonly double[][] none=new double[0][];
        static volatile Dictionary<int,double[][]> bodies=new Dictionary<int,double[][]>();
        static void Size(double x,double z,double low,double top,params int[] ids){Size(new[]{new[]{0,0,x,z,low,top}},ids);}
        static void Size(double[][] boxes,params int[] ids){foreach(int id in ids)bodies[id]=boxes;}
        static Latitude(){
            Size(1.91,1.91,-.32,4.68,GameIds.AssemblerI,GameIds.AssemblerII,GameIds.AssemblerIII,GameIds.RecomposingAssembler);
            Size(1.45,1.45,-.5,3.7,GameIds.ArcSmelter,GameIds.PlaneSmelter,GameIds.NegentropySmelter);
            Size(new[]{new[]{-2.5,-.02,1.5,1.52,0,6.6},new[]{.65,.6,3.5,2.2,0,3.6},new[]{3.4,.58,.9,1.25,0,3}},GameIds.ChemicalPlant,GameIds.QuantumChemicalPlant);
            Size(new[]{new[]{.008,-.3,1.753,3.6,-.55,10.35}},GameIds.Refinery);
            Size(new[]{new[]{-.7,-.056,5.15,2.96,1.37,13.03},new[]{-.4,0,4.8,2.78,0,2}},GameIds.ParticleCollider);
            Size(2.25,2.25,0,9,GameIds.Fractionator);
            Size(new[]{new[]{0,0,2.25,2.25,0,1.4},new[]{0,0,2.25,1.5,0,3.94}},GameIds.StorageTank);
            Size(2.8,2.8,.1,3.9,GameIds.MatrixLab,GameIds.SelfEvolutionLab);
            Size(new[]{new[]{0,0,4,2.75,0,26},new[]{0,0,2.75,4,0,26}},GameIds.PLS,GameIds.ILS);
            Size(1.5,1.5,.1,2.5,GameIds.SmallStorage);
            Size(.3,.3,0,5.8,GameIds.TeslaTower);
            Size(new[]{new[]{0,.15,.35,1.75,0,.9},new[]{0,-.6,.35,1,0,2.5}},GameIds.SprayCoater);
            Size(new[]{new[]{.011,0,1.331,1.5,0,6},new[]{0,0,3.45,3.45,6,7}},GameIds.SatelliteSubstation);
            Size(new[]{new[]{-.6,.25,2.05,4.15,-.5,3.5}},GameIds.ThermalPlant,GameIds.FusionPlant);
            Size(new[]{new[]{0,0,2.325,2.325,-.58,10.24},new[]{0,0,4.3,2.9,2.535,10.265},new[]{0,0,2.9,4.3,2.535,10.265}},GameIds.ArtificialStar);
            Size(new[]{new[]{0,0,2.925,2.35,0,10},new[]{0,0,4.7,2.7,4.5,5.5},new[]{0,0,2.7,4.7,4.5,5.5}},GameIds.RayReceiver);
        }
        // An update or a mod may change a building. Then the game's own boxes
        // take the place of the table. Returns the buildings that differ.
        internal static int[] Learn(Func<int,double[][]> read){
            var next=new Dictionary<int,double[][]>(bodies);
            var other=new List<int>();
            foreach(var known in bodies){
                var boxes=read(known.Key);
                if(boxes==null||boxes.Length==0||boxes.Length>4)continue;
                if(boxes.Length==known.Value.Length&&boxes.All(b=>known.Value.Any(o=>!o.Where((v,k)=>Math.Abs(v-b[k])>.006).Any())))continue;
                next[known.Key]=boxes.OrderBy(b=>b[4]).ToArray();other.Add(known.Key);
            }
            bodies=next;
            return other.ToArray();
        }
        internal static double[][] Body(int id){double[][] boxes;return bodies.TryGetValue(id,out boxes)?boxes:none;}
        // Link and cover distance of a power node in metres.
        internal static bool Node(int id,out double link,out double cover){
            link=cover=0;
            switch(id){
                case GameIds.TeslaTower:case GameIds.RayReceiver:link=22.5;cover=10.5;return true;
                case GameIds.SatelliteSubstation:link=53.5;cover=26.5;return true;
                case GameIds.ThermalPlant:case GameIds.FusionPlant:link=11.75;cover=4.5;return true;
                case GameIds.ArtificialStar:link=15;cover=5;return true;
            }
            return false;
        }
    }
}
