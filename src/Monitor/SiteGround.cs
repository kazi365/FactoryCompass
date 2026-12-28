using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    // Something that stands in the way: half extents along its own right and
    // forward. Without directions it is round.
    internal struct SiteBody {
        internal Vector3 At,Right,Forward;
        internal float X,Z,Gap;
        internal void Put(SiteSearch map){
            if(Right.sqrMagnitude>0)map.Block(At,Right,Forward,X,Z,Gap);
            else map.Block(At,X,Gap);
        }
    }
    // Kind: 0 any node, 1 wind turbine, 2 geothermal station.
    internal struct PowerSpot {
        internal Vector3 At;
        internal float Reach;
        internal byte Kind;
        internal static byte KindOf(bool wind,bool geothermal){return (byte)(geothermal?2:wind?1:0);}
    }
    // A node of the plan, at its offset in cells.
    internal struct SheetNode {
        internal float X,Y,Reach;
        internal byte Kind;
        // BuildTool_BlueprintPaste.CheckBuildConditions leaves accumulators out.
        internal static SheetNode[] Of(BlueprintData bp,Func<int,PrefabDesc> model){
            var nodes=new List<SheetNode>();
            foreach(var b in bp.buildings){
                var d=model(b.itemId);
                if(d!=null&&d.isPowerNode&&!d.isAccumulator)
                    nodes.Add(new SheetNode{X=b.localOffset_x,Y=b.localOffset_y,Reach=d.powerConnectDistance,Kind=PowerSpot.KindOf(d.windForcedPower,d.geothermal)});
            }
            return nodes.ToArray();
        }
    }

    // The ground of a planet, copied in small steps on the main thread. The
    // map made from it, and every search on that map, belong on a worker.
    internal sealed class SiteGround {
        internal readonly List<SiteBody> Bodies=new List<SiteBody>();
        internal readonly List<PowerSpot> Nodes=new List<PowerSpot>();
        internal PlanetRawData Heights;
        readonly int segments;
        readonly float radius,range;
        readonly Vector3 middle;
        readonly bool everywhere;
        float dry;
        internal SiteGround(int segments,float radius,Vector3 around,float range,bool everywhere){
            this.segments=segments;this.radius=radius;this.everywhere=everywhere;
            this.range=everywhere?radius*3.2f:range;middle=around.normalized*radius;
        }
        // The pools grow while this goes on, so they are fetched every time.
        // What is built meanwhile is left to the game's own check.
        internal IEnumerable<int> Read(PlanetFactory f,Func<int,Vector2> size,Func<int,PrefabDesc> model){
            float far=(range+16)*(range+16);int n=0;
            for(int i=1;f.entityPool!=null&&i<Math.Min(f.entityCursor,f.entityPool.Length);i++){
                if((n++&63)==0)yield return 0;
                var e=f.entityPool[i];
                if(e.id==i&&(e.pos-middle).sqrMagnitude<far)Add(e.pos,e.rot,size(e.modelIndex));
            }
            for(int i=1;f.prebuildPool!=null&&i<Math.Min(f.prebuildCursor,f.prebuildPool.Length);i++){
                if((n++&63)==0)yield return 0;
                var p=f.prebuildPool[i];
                if(p.id!=i||(p.pos-middle).sqrMagnitude>=far)continue;
                Add(p.pos,p.rot,size(p.modelIndex));
                var d=model(p.modelIndex);
                if(d!=null&&d.isPowerNode)Nodes.Add(new PowerSpot{At=p.pos,Reach=d.powerConnectDistance,Kind=PowerSpot.KindOf(d.windForcedPower,d.geothermal)});
            }
            for(int i=1;f.veinPool!=null&&i<Math.Min(f.veinCursor,f.veinPool.Length);i++){
                if((n++&63)==0)yield return 0;
                var v=f.veinPool[i];
                if(v.id==i&&(v.pos-middle).sqrMagnitude<far)Bodies.Add(new SiteBody{At=v.pos,X=v.type==EVeinType.Oil?2.4f:1.2f});
            }
            for(int i=1;f.enemyPool!=null&&i<Math.Min(f.enemyCursor,f.enemyPool.Length);i++){
                if((n++&63)==0)yield return 0;
                var e=f.enemyPool[i];
                Vector3 pos=e.pos;
                if(e.id==i&&!e.dynamic&&!e.isSpace&&(pos-middle).sqrMagnitude<far)Bodies.Add(new SiteBody{At=pos,X=4,Gap=2});
            }
            for(int i=1;f.ruinPool!=null&&i<Math.Min(f.ruinCursor,f.ruinPool.Length);i++){
                if((n++&63)==0)yield return 0;
                var r=f.ruinPool[i];
                if(r.id==i&&(r.pos-middle).sqrMagnitude<far)Bodies.Add(new SiteBody{At=r.pos,X=4,Gap=1});
            }
            var power=f.powerSystem;
            for(int i=1;power!=null&&power.nodePool!=null&&i<Math.Min(power.nodeCursor,power.nodePool.Length);i++){
                if((n++&63)==0)yield return 0;
                var node=power.nodePool[i];
                if(node.id!=i)continue;
                byte kind=0;
                if(node.entityId>0&&node.entityId<f.entityPool.Length){
                    int gen=f.entityPool[node.entityId].powerGenId;
                    if(gen>0&&gen<power.genPool.Length&&power.genPool[gen].id==gen)
                        kind=PowerSpot.KindOf(power.genPool[gen].wind,power.genPool[gen].geothermal);
                }
                Nodes.Add(new PowerSpot{At=node.powerPoint,Reach=node.connectDistance,Kind=kind});
            }
        }
        internal static SiteBody Body(Vector3 pos,Quaternion rot,Vector2 size){
            return new SiteBody{At=pos,Right=rot*Vector3.right,Forward=rot*Vector3.forward,X=size.x,Z=size.y};
        }
        void Add(Vector3 pos,Quaternion rot,Vector2 size){Bodies.Add(Body(pos,rot,size));}
        // PlanetRawData.QueryModifiedHeight reads these fields and nothing
        // else. Foundations change the two copied ones, the rest never moves.
        internal void Terrain(PlanetRawData data,float dryAbove){
            dry=dryAbove;
            Heights=new PlanetRawData(0){precision=data.precision,vertices=data.vertices,indexMap=data.indexMap,
                indexMapPrecision=data.indexMapPrecision,indexMapDataLength=data.indexMapDataLength,
                indexMapFaceStride=data.indexMapFaceStride,indexMapCornerStride=data.indexMapCornerStride,
                heightData=(ushort[])data.heightData.Clone(),modData=data.modData==null?null:(byte[])data.modData.Clone()};
        }
        // Null once nobody waits for it any more.
        internal SiteSearch Map(Func<bool> stop){
            if(stop())return null;
            var map=new SiteSearch(segments,radius,middle,range){Everywhere=everywhere};
            for(int i=0;i<Bodies.Count;i++){
                if((i&255)==0&&stop())return null;
                Bodies[i].Put(map);
            }
            if(Heights!=null)map.Ground(way=>Heights.QueryModifiedHeight(way)<dry,stop);
            return stop()?null:map;
        }
    }

    // Clicks on the globe while a worker still looks for the last one. One
    // map takes one question at a time, and only the latest wish counts.
    internal sealed class SiteClicks {
        Vector3? next;
        bool stale;
        // The player waits for an answer that will be used.
        internal bool Waiting {get{return Busy&&!stale||next.HasValue;}}
        internal bool Busy {get;private set;}
        // True when the question can be asked at once.
        internal bool Ask(Vector3 way){
            if(Busy){next=way;return false;}
            Busy=true;stale=false;return true;
        }
        // A place from the list was chosen: what is still on its way is old.
        internal void Forget(){next=null;stale=true;}
        // True when the answer still counts. Otherwise there may be another
        // question to ask.
        internal bool Answer(out Vector3? again){
            again=next;next=null;Busy=false;
            return !again.HasValue&&!stale;
        }
    }
    // Sheets of a plan that do not stand yet. A finished plan can be built
    // once more, then all of them count.
    internal static class SheetsLeft {
        internal static int[] Of(int total,ICollection<int> done,ref bool again){
            var left=Enumerable.Range(0,total).Where(i=>!done.Contains(i)).ToArray();
            if(left.Length==0&&again)return Enumerable.Range(0,total).ToArray();
            again=false;return left;
        }
    }

    internal sealed class SitePick {
        internal SiteOption Option;
        // Metres to the nearest grid. NaN without a pole in the plan,
        // infinite where the planet has no grid.
        internal float Gap;
    }

    // The places on offer for one plan.
    internal static class SiteChoices {
        // Far enough apart to be a real choice, at most a good part of the
        // way to the horizon for a sheet that goes round half the planet.
        static float Apart(SiteSearch map,Footprint size){
            return Mathf.Clamp(Math.Max(size.Width,size.Height)*1.4f,map.Radius*.45f,map.Radius*.9f);
        }
        internal static List<SitePick> Offer(SiteSearch map,Footprint size,BlueprintData plan,SheetNode[] nodes,
            List<PowerSpot> world,double[] area,int count,SiteTiles tiles){
            map.Low=area==null?0:area[0];map.High=area==null?90:area[1];
            float apart=Apart(map,size);
            var found=map.Find(size,1,true,count,plan,new SiteWish{Apart=apart,Tiles=tiles,Accept=v=>Spaced(map,size,v,nodes,world)});
            if(found.Count<count){
                var dry=found.ToArray();
                found.AddRange(map.Find(size,1,false,count-dry.Length,plan,new SiteWish{Apart=apart,
                    Accept=v=>v.Wet>0&&dry.All(q=>(q.Center-v.Center).magnitude>=apart)&&Spaced(map,size,v,nodes,world)}));
            }
            return found.Select(v=>Rate(map,v,nodes,world)).ToList();
        }
        // The place closest to a click. The player sees water and land, so a
        // click out at sea means a place with foundations.
        internal static SitePick Near(SiteSearch map,Footprint size,BlueprintData plan,SheetNode[] nodes,List<PowerSpot> world,Vector3 way){
            map.Low=0;map.High=90;
            Func<SiteOption,bool> accept=v=>Spaced(map,size,v,nodes,world);
            var found=map.Find(size,1,true,1,plan,new SiteWish{From=way,Accept=accept,Within=Math.Max(40,Math.Max(size.Width,size.Height))});
            if(found.Count==0)found=map.Find(size,1,false,1,plan,new SiteWish{From=way,Accept=accept,Fill=.02f});
            return found.Count==0?null:Rate(map,found[0],nodes,world);
        }
        static SitePick Rate(SiteSearch map,SiteOption v,SheetNode[] nodes,List<PowerSpot> world){
            return new SitePick{Option=v,Gap=nodes.Length==0?float.NaN:Gap(map,v,nodes,world)};
        }
        // PowerSystem.OnNodeAdded links two nodes within the longer of their
        // reaches, measured between their places on the ground.
        static float Gap(SiteSearch map,SiteOption v,SheetNode[] nodes,List<PowerSpot> world){
            float best=float.PositiveInfinity;
            var at=nodes.Select(n=>map.Part(v,n.X,n.Y)).ToArray();
            foreach(var w in world){
                var there=w.At.normalized;
                for(int i=0;i<at.Length;i++){
                    float gap=(at[i]-there).magnitude*map.Radius-Math.Max(nodes[i].Reach,w.Reach);
                    if(gap<best)best=gap;
                }
                if(best<=0)return 0;
            }
            return best;
        }
        // BuildTool_BlueprintPaste.CheckBuildConditions: 3.5 m between two
        // nodes, 10.5 m between wind turbines, 12 m between geothermal ones.
        static bool Spaced(SiteSearch map,Footprint size,SiteOption v,SheetNode[] nodes,List<PowerSpot> world){
            if(nodes.Length==0||world.Count==0)return true;
            var middle=v.Center.normalized;
            // Half the diagonal at the widest cells, and the longest spacing.
            float round=(Mathf.Sqrt(size.Width*size.Width+size.Height*size.Height)*.7f+12.2f)/map.Radius;
            Vector3[] at=null;
            foreach(var w in world){
                var there=w.At.normalized;
                if((there-middle).sqrMagnitude>round*round)continue;
                if(at==null)at=nodes.Select(n=>map.Part(v,n.X,n.Y)).ToArray();
                for(int i=0;i<at.Length;i++){
                    float least=nodes[i].Kind!=w.Kind||w.Kind==0?3.6f:w.Kind==1?10.6f:12.1f;
                    if((at[i]-there).sqrMagnitude*map.Radius*map.Radius<least*least)return false;
                }
            }
            return true;
        }
    }
}
