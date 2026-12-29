using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    // A box that stands at any angle.
    internal struct MineBox {
        internal Vector3 At,X,Y,Z,Half;
        internal float Round {get{return Half.magnitude;}}
        static float Along(Vector3 n,MineBox b){
            return b.Half.x*Math.Abs(Vector3.Dot(b.X,n))+b.Half.y*Math.Abs(Vector3.Dot(b.Y,n))+b.Half.z*Math.Abs(Vector3.Dot(b.Z,n));
        }
        Vector3 Axis(int i){return i==0?X:i==1?Y:Z;}
        // The planner asks this a hundred thousand times for one field, so
        // nothing is allocated here and no length is worked out. A slanted
        // line between two edges is shorter than one, the gap counts in full.
        static bool Apart(Vector3 n,MineBox a,MineBox b,Vector3 way,float gap){
            return n.sqrMagnitude>1e-6f&&Math.Abs(Vector3.Dot(way,n))>Along(n,a)+Along(n,b)+gap;
        }
        // True when less than `gap` metres are left between the two.
        internal static bool Meet(MineBox a,MineBox b,float gap){
            var way=b.At-a.At;
            float reach=a.Round+b.Round+gap;
            if(way.sqrMagnitude>reach*reach)return false;
            for(int i=0;i<3;i++)if(Apart(a.Axis(i),a,b,way,gap)||Apart(b.Axis(i),a,b,way,gap))return false;
            for(int i=0;i<3;i++)for(int k=0;k<3;k++)if(Apart(Vector3.Cross(a.Axis(i),b.Axis(k)),a,b,way,gap))return false;
            return true;
        }
        internal bool Near(Vector3 point,float reach){
            var d=point-At;
            float x=Math.Max(0,Math.Abs(Vector3.Dot(d,X))-Half.x),y=Math.Max(0,Math.Abs(Vector3.Dot(d,Y))-Half.y),z=Math.Max(0,Math.Abs(Vector3.Dot(d,Z))-Half.z);
            return x*x+y*y+z*z<reach*reach;
        }
    }
    // Where a building stands and which way it faces, on Maths.SphericalRotation.
    internal struct MineSpot {
        internal Vector3 At,Up,Right,Forward;
        internal float Yaw;
        internal static MineSpot Of(Vector3 way,float height,float yaw){
            var up=way.normalized;
            var east=Vector3.Cross(up,Vector3.up).normalized;
            var north=Vector3.Cross(east,up).normalized;
            double turn=yaw*Math.PI/180;
            float c=(float)Math.Cos(turn),s=(float)Math.Sin(turn);
            return new MineSpot{At=up*height,Up=up,Right=east*c-north*s,Forward=north*c+east*s,Yaw=yaw};
        }
        internal Vector3 Place(Vector3 local){return At+Right*local.x+Up*local.y+Forward*local.z;}
        Vector3 Turn(Vector3 local){return Right*local.x+Up*local.y+Forward*local.z;}
        internal MineBox Box(MineBox local){
            return new MineBox{At=Place(local.At),X=Turn(local.X),Y=Turn(local.Y),Z=Turn(local.Z),Half=local.Half};
        }
    }
    // What the planner needs to know about a kind of building, read from the
    // game on the main thread.
    internal sealed class MineModel {
        internal int Item,Model,Period;
        internal bool Large,Oil,Station,Stellar,Ejector,Pole;
        // Sends its ore out of a port in front, onto a belt.
        internal bool Ported;
        internal Vector3 Port;
        // Units of motion a tick, zero for all that is not a belt.
        internal int Speed;
        internal float Link,Cover,Tall,Wide,LandOffset;
        internal long Work;
        internal MineBox[] Boxes=new MineBox[0];
        // A vein is a ball: how high above its place, and how wide.
        internal float BallUp,Ball;
        internal Vector3[] Land=new Vector3[0];
        internal static MineModel Of(int item,int model,PrefabDesc d){
            if(d==null)return null;
            var shapes=d.buildColliders!=null&&d.buildColliders.Length>0?d.buildColliders:new[]{d.buildCollider};
            var ball=(d.colliders??new ColliderData[0]).FirstOrDefault(c=>c.shape==EColliderShape.Sphere);
            bool ported=d.minerPeriod>0&&!d.isVeinCollector&&!d.oilMiner&&d.portPoses!=null&&d.portPoses.Length>0;
            return new MineModel{Item=item,Model=model,Period=d.minerPeriod,Large=d.isVeinCollector,Oil=d.oilMiner,
                Ported=ported,Port=ported?d.portPoses[0].position:Vector3.zero,Speed=d.isBelt?d.beltSpeed:0,
                Station=d.isStation&&!d.isVeinCollector,Stellar=d.isStellarStation,Ejector=d.isEjector,
                Pole=d.isPowerNode,Link=d.powerConnectDistance,Cover=d.powerCoverRadius,Tall=d.cullingHeight,Work=d.workEnergyPerTick,
                Wide=Mathf.Sqrt(d.buildCollider.ext.x*d.buildCollider.ext.x+d.buildCollider.ext.z*d.buildCollider.ext.z),
                LandOffset=d.landOffset,BallUp=ball.pos.y,Ball=ball.radius,Land=d.landPoints??new Vector3[0],
                Boxes=shapes.Where(c=>c.ext.sqrMagnitude>.001f).Select(c=>new MineBox{At=c.pos,X=c.q*Vector3.right,Y=c.q*Vector3.up,Z=c.q*Vector3.forward,
                    // The arm of a sorter is as long as the player made it.
                    Half=d.isInserter?new Vector3(c.ext.x,c.ext.y,c.ext.z+1.5f):c.ext}).ToArray()};
        }
    }
    internal struct MineVein {
        internal int Id,Group,Amount;
        internal EVeinType Type;
        internal Vector3 At;
        internal float BallUp,Ball;
        // How many miners work on it already.
        internal int Miners;
        internal bool Taken {get{return Miners>0;}}
    }
    internal struct MineTower {
        internal Vector3 At;
        internal bool Far;
    }
    internal struct MineNode {
        internal Vector3 At;
        internal float Link,Cover;
        // Part of a grid that something feeds.
        internal bool Live;
    }

    // Everything around one field that a miner or a pole has to respect.
    // BuildTool_BlueprintPaste.CheckBuildConditions is the source of all the
    // distances here, unless another method is named.
    internal sealed class MineGround {
        // Metres kept on top of what the game asks for: a plan passes through
        // rounded offsets on its way into the paste tool.
        internal const float Spare=.06f;
        // How far a line of poles may run to the grid.
        internal const float Longest=240;
        const float Around=70;
        internal readonly int Segments;
        internal readonly float Radius;
        internal readonly Vector3 Middle;
        internal readonly List<MineVein> Veins=new List<MineVein>();
        internal readonly List<MineNode> Nodes=new List<MineNode>();
        internal readonly List<MineBox> Walls=new List<MineBox>();
        // The player's belts from one piece to the next. The game looks at the
        // pieces only, and a leg, a pole or another belt fits in between.
        internal readonly List<MineBox> Runs=new List<MineBox>();
        // Where the game has turned down a part, and which way that faced.
        internal readonly List<KeyValuePair<Vector3,Vector3>> Refused=new List<KeyValuePair<Vector3,Vector3>>();
        internal readonly List<MineTower> Towers=new List<MineTower>();
        internal readonly List<Vector3> Ejectors=new List<Vector3>();
        // Where the player landed, while the capsule still lies there.
        internal Vector3? Capsule;
        internal PlanetRawData Heights;
        float dry,range=Around;
        internal float Height {get{return Radius+.2f;}}
        internal float Range {get{return range;}}
        internal MineGround(int segments,float radius,Vector3 middle){Segments=segments;Radius=radius;Middle=middle.normalized*radius;}

        // Main thread, in steps. What is built meanwhile is left to the
        // game's own check.
        internal IEnumerable<int> Read(PlanetFactory f,Func<int,MineModel> model){
            int n=0;
            var power=f.powerSystem;
            for(int i=1;power!=null&&i<power.netCursor;i++){
                var net=power.netPool[i];
                if(net==null||net.id!=i)continue;
                bool live=net.generators.Count+net.exchangers.Count+net.accumulators.Count>0;
                for(int k=0;k<net.nodes.Count;k++){
                    if((n++&63)==0)yield return 0;
                    if(k>=net.nodes.Count)break;
                    var node=net.nodes[k];
                    Nodes.Add(new MineNode{At=new Vector3(node.x,node.y,node.z),Link=Mathf.Sqrt(node.connDistance2),Cover=Mathf.Sqrt(node.coverRadius2),Live=live});
                }
            }
            float nearest=Gap();
            if(nearest<Longest)range=Math.Max(Around,nearest+30);
            float far=(range+16)*(range+16);
            for(int i=1;f.entityPool!=null&&i<Math.Min(f.entityCursor,f.entityPool.Length);i++){
                if((n++&63)==0)yield return 0;
                var e=f.entityPool[i];
                if(e.id!=i||(e.pos-Middle).sqrMagnitude>=far)continue;
                Add(model(e.modelIndex),e.pos,e.rot);
                if(e.beltId>0)Run(f,i,e.pos);
            }
            for(int i=1;f.prebuildPool!=null&&i<Math.Min(f.prebuildCursor,f.prebuildPool.Length);i++){
                if((n++&63)==0)yield return 0;
                var p=f.prebuildPool[i];
                if(p.id!=i||(p.pos-Middle).sqrMagnitude>=far)continue;
                var m=model(p.modelIndex);
                Add(m,p.pos,p.rot);
                if(m!=null&&m.Speed>0)Run(f,-i,p.pos);
                // It is not in a grid before it is finished.
                if(m!=null&&m.Pole)Nodes.Add(new MineNode{At=p.pos,Link=m.Link,Cover=m.Cover});
            }
            for(int i=1;f.veinPool!=null&&i<Math.Min(f.veinCursor,f.veinPool.Length);i++){
                if((n++&63)==0)yield return 0;
                var v=f.veinPool[i];
                if(v.id!=i||(v.pos-Middle).sqrMagnitude>=far)continue;
                var m=model(v.modelIndex);int planned;worked.TryGetValue(i,out planned);
                Veins.Add(new MineVein{Id=i,Group=v.groupIndex,Type=v.type,Amount=v.amount,At=v.pos,Miners=v.minerCount+planned,
                    BallUp=m==null?0:m.BallUp,Ball=m==null?0:m.Ball});
            }
            for(int i=1;f.enemyPool!=null&&i<Math.Min(f.enemyCursor,f.enemyPool.Length);i++){
                if((n++&63)==0)yield return 0;
                var e=f.enemyPool[i];Vector3 pos=e.pos;
                if(e.id!=i||e.dynamic||e.isSpace||(pos-Middle).sqrMagnitude>=far)continue;
                // PlanetFactory.AddEnemyDataWithComponents: a link between two
                // buildings is as long as the way from one to the other.
                float length=e.dfGConnectorId>0?f.enemySystem.connectors.buffer[e.dfGConnectorId].length:0;
                Solid(e.modelIndex,pos,e.rot,length);
            }
            for(int i=1;f.ruinPool!=null&&i<Math.Min(f.ruinCursor,f.ruinPool.Length);i++){
                if((n++&63)==0)yield return 0;
                var r=f.ruinPool[i];
                if(r.id==i&&(r.pos-Middle).sqrMagnitude<far)Solid(r.modelIndex,r.pos,r.rot,0);
            }
        }
        // PlanetFactory.WriteObjectConn: slot 0 of a belt is its way out. What
        // is not finished yet has a number below zero.
        void Run(PlanetFactory f,int belt,Vector3 from){
            bool leaves;int to,slot;
            f.ReadObjectConn(belt,0,out leaves,out to,out slot);
            if(!leaves||to==0||(to>0?f.entityPool[to].id:-f.prebuildPool[-to].id)!=to)return;
            var at=to>0?f.entityPool[to].pos:f.prebuildPool[-to].pos;
            if((at-from).sqrMagnitude>.01f)Runs.Add(Hop(from,at));
        }
        // Of what the Dark Fog builds and leaves only the boxes made for
        // building count: ColliderPool puts those on layer 17.
        void Solid(int model,Vector3 pos,Quaternion rot,float length){
            var proto=LDB.models.Select(model);
            if(proto==null||proto.prefabDesc==null||proto.prefabDesc.colliders==null)return;
            var spot=new MineSpot{At=pos,Up=rot*Vector3.up,Right=rot*Vector3.right,Forward=rot*Vector3.forward};
            foreach(var c in proto.prefabDesc.colliders){
                if(!c.isForBuild)continue;
                var at=c.pos;var half=c.ext;
                if(length>0){at.z=length/2;half.z=(length-1)/2;}
                if(c.shape!=EColliderShape.Box)half+=Vector3.one*c.radius;
                Walls.Add(spot.Box(new MineBox{At=at,X=c.q*Vector3.right,Y=c.q*Vector3.up,Z=c.q*Vector3.forward,Half=half}));
            }
        }
        internal float Gap(){
            float best=float.PositiveInfinity;
            foreach(var node in Nodes)if(node.Live)best=Math.Min(best,(node.At-Middle).magnitude);
            return best;
        }
        internal void Add(MineModel m,Vector3 pos,Quaternion rot){
            if(m==null)return;
            var spot=new MineSpot{At=pos,Up=rot*Vector3.up,Right=rot*Vector3.right,Forward=rot*Vector3.forward};
            foreach(var box in m.Boxes)Walls.Add(spot.Box(box));
            if(m.Station)Towers.Add(new MineTower{At=pos,Far=m.Stellar});
            if(m.Ejector)Ejectors.Add(pos);
        }
        // A plan for another field that is built first. To this one it stands
        // already, and where that field is joined to the grid this one may join
        // it. Before Read, which looks further when a grid is near.
        internal void Reserve(MinePlan plan,MineModel machine,MineModel pole,MineModel far=null,bool live=true){
            foreach(var m in plan.Miners){
                foreach(var b in machine.Boxes)Walls.Add(m.Spot.Box(b));
                foreach(int id in m.Veins){int n;worked.TryGetValue(id,out n);worked[id]=n+1;}
            }
            Stand(plan.Poles,pole,plan.Powered&&live);Stand(plan.Towers,far,plan.Powered&&live);
            var belts=MineSearch.Along(plan).ToArray();
            Walls.AddRange(belts);Runs.AddRange(belts);
        }
        void Stand(List<MineSpot> spots,MineModel m,bool live){
            foreach(var p in spots){
                foreach(var b in m.Boxes)Walls.Add(p.Box(b));
                Nodes.Add(new MineNode{At=p.At,Link=m.Link,Cover=m.Cover,Live=live});
            }
        }
        readonly Dictionary<int,int> worked=new Dictionary<int,int>();
        internal void Terrain(PlanetRawData data,float dryAbove){dry=dryAbove;Heights=TerrainCopy.Of(data);}

        // From here on a worker owns everything.
        readonly Dictionary<long,List<int>> cells=new Dictionary<long,List<int>>(),runs=new Dictionary<long,List<int>>();
        const float Side=8;
        static long Key(int x,int y,int z){return ((x+512L)*1048576+y+512)*1048576+z+512;}
        static int Cell(float v){return (int)Math.Floor(v/Side);}
        internal void Index(){Sort(Walls,cells);Sort(Runs,runs);}
        static void Sort(List<MineBox> boxes,Dictionary<long,List<int>> cells){
            cells.Clear();
            for(int i=0;i<boxes.Count;i++){
                var b=boxes[i];float r=b.Round+BeltBall;
                for(int x=Cell(b.At.x-r);x<=Cell(b.At.x+r);x++)for(int y=Cell(b.At.y-r);y<=Cell(b.At.y+r);y++)for(int z=Cell(b.At.z-r);z<=Cell(b.At.z+r);z++){
                    List<int> list;long key=Key(x,y,z);
                    if(!cells.TryGetValue(key,out list))cells[key]=list=new List<int>();
                    list.Add(i);
                }
            }
        }
        internal bool OnBelt(MineBox b){return Meets(b,Runs,runs);}
        bool Walled(MineBox b){return Meets(b,Walls,cells);}
        static bool Meets(MineBox b,List<MineBox> boxes,Dictionary<long,List<int>> cells){
            if(cells.Count==0)return false;
            float r=b.Round+Spare;List<int> list;
            for(int x=Cell(b.At.x-r);x<=Cell(b.At.x+r);x++)for(int y=Cell(b.At.y-r);y<=Cell(b.At.y+r);y++)for(int z=Cell(b.At.z-r);z<=Cell(b.At.z+r);z++)
                if(cells.TryGetValue(Key(x,y,z),out list))foreach(int i in list)if(MineBox.Meet(b,boxes[i],Spare))return true;
            return false;
        }
        // PlanetAlgorithm7 puts ore on the bottom of its sea. Foundations next
        // to it lift it (DetermineReforms), so nothing planned before holds.
        internal bool Sunk(MineVein v){return Heights!=null&&v.At.magnitude<Math.Min(dry,Radius)-Spare;}
        internal bool Dry(MineSpot spot,MineModel m){
            if(Heights==null)return true;
            foreach(var point in m.Land)
                if(Heights.QueryModifiedHeight(spot.Place(new Vector3(point.x,0,point.z)))<dry-m.LandOffset+Spare)return false;
            return true;
        }
        // With `fill` the player lays foundations where there is no ground.
        internal bool Free(MineSpot spot,MineModel m,bool fill=false){
            // An extractor has only one place, but may face another way.
            foreach(var r in Refused)if((r.Key-spot.At).sqrMagnitude<4&&(!m.Oil||Vector3.Dot(r.Value,spot.Forward)>.99f))return false;
            if(Capsule.HasValue&&(spot.At-Capsule.Value).magnitude-m.Wide<3.7f+Spare)return false;
            if(m.Large)foreach(var t in Towers)if((t.At-spot.At).magnitude<(t.Far?29:25)+Spare)return false;
            if(m.Tall+.2f>4.9f&&Ejectors.Count>0){
                var from=m.Large?spot.At-spot.Forward*10:spot.At;
                float reach=(m.Large?14.6f:7.2f+m.Wide)+Spare;
                foreach(var e in Ejectors)if((e-from).magnitude<reach)return false;
            }
            foreach(var b in m.Boxes){
                var box=spot.Box(b);
                // ColliderPool puts veins on layer 11. A large miner keeps its
                // legs off them, the arm hangs above. An oil extractor stands
                // on its well, so the game does not look.
                if(!m.Oil)foreach(var v in Veins)
                    if(v.Ball>0&&(v.At-box.At).sqrMagnitude<144&&box.Near(v.At+v.At.normalized*v.BallUp,v.Ball+Spare))return false;
                if(Walled(box)||m.Ported&&OnBelt(box))return false;
            }
            return fill||Dry(spot,m);
        }

        internal enum Reach {Out,In,Edge}
        // Close to the line the game may count differently, because the spot
        // it works with is rounded.
        static Reach Past(float value,float limit){
            return value>limit+.03f?Reach.Out:value<limit-.03f?Reach.In:Reach.Edge;
        }
        // How far in front of the middle of its reach a miner stands, how far
        // from there a vein can be, and how far from the miner itself.
        internal static float Ahead(MineModel m){return m.Large?10:5.7f;}
        internal static float Rough(MineModel m){return m.Large?11:6;}
        internal static float Far(MineModel m){return m.Large?20.5f:9.5f;}
        internal static Reach Covers(MineModel m,MineSpot spot,Vector3 vein){
            if(!m.Large)return Fan(spot,vein);
            var d=vein-(spot.At-spot.Forward*10);
            var a=Past(d.magnitude,10);var b=Past(Math.Abs(Vector3.Dot(d,spot.Forward)),7.75f);var c=Past(Math.Abs(Vector3.Dot(d,spot.Right)),6.25f);
            return a==Reach.Out||b==Reach.Out||c==Reach.Out?Reach.Out:a==Reach.In&&b==Reach.In&&c==Reach.In?Reach.In:Reach.Edge;
        }
        // NearColliderLogic.GetVeinsInAreaNonAlloc looks only in the blocks that
        // hold one of 17 points round the middle. A narrow corner of a block can
        // lie between them, and the game gives no vein from there.
        internal static bool Seen(MineModel m,MineSpot spot,Vector3 vein){
            var middle=spot.At-spot.Forward*(m.Large?10:1.2f);
            return Seen(m,middle,PlanetPhysics.HashPhysBlock(middle),PlanetPhysics.HashPhysBlock(vein));
        }
        internal static bool Seen(MineModel m,Vector3 middle,int home,int block){
            if(home==block)return true;
            var up=middle.normalized;var a=Vector3.Cross(up,Vector3.up).normalized;Vector3 b;
            if(a.sqrMagnitude<.25f){a=Vector3.right;b=Vector3.forward;}
            else b=Vector3.Cross(a,up).normalized;
            float step=((m.Large?18:12)+3)*.5f;
            a*=step;b*=step;
            for(int ring=1;ring<3;ring++)for(int x=-ring;x<=ring;x+=ring)for(int y=-ring;y<=ring;y+=ring)
                if(PlanetPhysics.HashPhysBlock(middle+a*x+b*y)==block)return true;
            return false;
        }
        // A fan behind the machine that begins 1.2 m behind its middle. The
        // height is taken out first, and may be two metres.
        static Reach Fan(MineSpot spot,Vector3 vein){
            var d=vein-(spot.At-spot.Forward*1.2f);
            float rise=Vector3.Dot(d,spot.Up);
            d-=spot.Up*rise;
            float length=d.magnitude;
            var a=Past(length,MinerComponent.kFanRadius);var b=Past(Math.Abs(rise),MinerComponent.kMaxHeightShiftAllow);
            if(a==Reach.Out||b==Reach.Out)return Reach.Out;
            if(length<.1f)return Reach.Edge;
            // Three centimetres turn a vein close by further than one far off.
            float off=-Vector3.Dot(d,spot.Forward)/length-MinerComponent.kFanDot,slack=.002f+.02f/length;
            return off<-slack?Reach.Out:off>slack&&a==Reach.In&&b==Reach.In?Reach.In:Reach.Edge;
        }

        // How high a belt has to run here to pass the veins, in metres above
        // the ground, or -1 when it cannot. The game looks with a ball of half
        // a metre, 0.4 m above the belt or above the ground if that is higher.
        internal const float Highest=2.5f;
        internal float Lift(MineSpot spot){
            float hill=Heights==null?0:Math.Max(0,Heights.QueryModifiedHeight(spot.At)-Height);
            float lift=0;
            foreach(var v in Veins){
                if(v.Ball<=0||(v.At-spot.At).sqrMagnitude>36)continue;
                var ball=v.At+v.At.normalized*v.BallUp-(spot.At+spot.Up*(hill+.4f));
                float up=Vector3.Dot(ball,spot.Up),gap=v.Ball+.5f+Spare,side=gap*gap-(ball-spot.Up*up).sqrMagnitude;
                if(side<=0)continue;
                side=(float)Math.Sqrt(side);
                // Below the ball there is no way through, it lies on the ground.
                if(up+side>0&&up-side<Highest)lift=Math.Max(lift,up+side);
            }
            return lift>Highest?-1:lift;
        }
        // Against buildings a belt is a ball of 0.23 m, 0.2 m above its place.
        internal const float BeltBall=.23f+Spare;
        internal static Vector3 Ball(MineSpot spot,float lift){return spot.At+spot.Up*(lift+.2f);}
        // A belt between two pieces. The game looks at little more than the
        // pieces, but a pole or another belt fits in between.
        internal static MineBox Hop(Vector3 from,Vector3 to){
            var way=to-from;var z=way.normalized;var up=from.normalized;var x=Vector3.Cross(up,z).normalized;
            return new MineBox{At=from+way*.5f+up*.2f,X=x,Y=Vector3.Cross(z,x),Z=z,Half=new Vector3(.23f,.23f,way.magnitude*.5f)};
        }
        // A neighbouring field reserves the whole segment including the
        // joint. Check the same envelope before committing this one.
        internal static MineBox Clearance(Vector3 from,Vector3 to){
            var hop=Hop(from,to);
            hop.Half+=new Vector3(.07f,.07f,.3f);
            return hop;
        }
        internal bool Passes(Vector3 from,Vector3 to){
            var hop=Clearance(from,to);
            return !Walled(hop)&&!OnBelt(hop);
        }
        internal bool Passes(MineSpot spot,float lift){
            foreach(var r in Refused)if((r.Key-spot.At).sqrMagnitude<4)return false;
            var at=Ball(spot,lift);List<int> list;
            if(cells.Count>0&&cells.TryGetValue(Key(Cell(at.x),Cell(at.y),Cell(at.z)),out list))
                foreach(int i in list)if(Walls[i].Near(at,BeltBall))return false;
            return true;
        }
    }

    // The way from places on the planet into the paste tool and back. One cell
    // of plan is enough: BlueprintUtils.RefreshBuildPreview lets a part stand
    // at any broken offset from it, also in another band of latitude.
    internal sealed class MineFrame {
        readonly float lat,lng,stepLat,stepLng,height;
        internal readonly Vector3 Anchor;
        internal MineFrame(Vector3 near,int segments,float radius){
            height=radius+.2f;
            stepLat=BlueprintUtils.GetLatitudeRadPerGrid(segments);
            float a=0,b=0;
            BlueprintUtils.GetLongitudeLatitudeRad(near.normalized,ref b,ref a);
            // The middle of five rows, where no rounding changes the band.
            int band=(int)Math.Floor(a/stepLat/5);
            lat=(band*5+2)*stepLat;
            stepLng=BlueprintUtils.GetLongitudeRadPerGrid(lat,segments);
            lng=(float)Math.Round(b/stepLng)*stepLng;
            Anchor=BlueprintUtils.GetDir(lng,lat);
        }
        internal Vector2 Offset(Vector3 at){
            float a=0,b=0;
            BlueprintUtils.GetLongitudeLatitudeRad(at.normalized,ref b,ref a);
            double turn=b-lng;
            turn-=Math.Round(turn/(2*Math.PI))*2*Math.PI;
            return new Vector2((float)(turn/stepLng),(a-lat)/stepLat);
        }
        // Where the game will really put it.
        internal MineSpot Spot(Vector2 offset,float yaw){
            return MineSpot.Of(BlueprintUtils.GetDir(lng+offset.x*stepLng,lat+offset.y*stepLat),height,yaw);
        }
        internal MineSpot Settle(Vector3 at,float yaw){return Spot(Offset(at),yaw);}
    }
}
