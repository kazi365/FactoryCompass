using System.Collections.Generic;
using UnityEngine;

namespace FactoryCompass {
    // Where a local target goes on screen, in GUI coordinates that run
    // downwards. Free of game state so that the offline checks can use it.
    internal static class MarkerView {
        internal static Vector3 Corner(Vector3 half,int i){
            return new Vector3((i&1)==0?-half.x:half.x,(i&2)==0?-half.y:half.y,(i&4)==0?-half.z:half.z);
        }
        internal static Vector3[] BoxCorners(Bounds box){
            if(box.size.sqrMagnitude==0)return null;
            var points=new Vector3[8];
            for(int i=0;i<8;i++)points[i]=box.center+Corner(box.extents,i);
            return points;
        }
        // A logistics tower is a narrow stem with a wide, round deck. Keep the
        // outer convex profile in (height, radius), then circumscribe each ring.
        // Called once when selecting a tower, never from the repaint path.
        internal static Vector3[] TowerOutline(Vector3[] vertices){
            var radii=new Dictionary<float,float>();
            foreach(var v in vertices){
                float y=Mathf.Max(0,v.y),r2=v.x*v.x+v.z*v.z,old;
                if(!radii.TryGetValue(y,out old)||r2>old)radii[y]=r2;
            }
            if(radii.Count<2)return null;
            var heights=new List<float>(radii.Keys);
            heights.Sort();
            var profile=new List<Vector2>();
            foreach(float y in heights){
                var next=new Vector2(y,Mathf.Sqrt(radii[y]));
                while(profile.Count>=2){
                    int last=profile.Count-1;
                    var a=profile[last]-profile[last-1];var b=next-profile[last];
                    if(a.x*b.y<a.y*b.x)break;
                    profile.RemoveAt(last);
                }
                profile.Add(next);
            }
            const int sides=20;
            var points=new Vector3[profile.Count*sides];
            for(int i=0;i<sides;i++){
                float angle=(2*i+1)*Mathf.PI/sides;
                var radial=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))/Mathf.Cos(Mathf.PI/sides);
                for(int j=0;j<profile.Count;j++)
                    points[j*sides+i]=Vector3.up*profile[j].x+radial*profile[j].y;
            }
            return points;
        }
        // The planet hides a far target. Past the horizon, give the point on
        // the horizon in its direction.
        internal static bool Beyond(Vector3 eye,Vector3 at,float ground,out Vector3 edge){
            edge=at;
            float high=eye.magnitude,far=at.magnitude;
            if(ground<=0||high<=ground||far<1)return false;
            float reach=Mathf.Acos(ground/high),rise=far>ground?Mathf.Acos(ground/far):0;
            if(Vector3.Angle(eye,at)*Mathf.Deg2Rad<=reach+rise)return false;
            var up=eye/high;var ahead=at-up*Vector3.Dot(at,up);
            // Straight through the planet, every direction is equally short.
            if(ahead.sqrMagnitude<1)ahead=Vector3.Cross(up,Mathf.Abs(up.y)<.9f?Vector3.up:Vector3.right);
            edge=(up*Mathf.Cos(reach)+ahead.normalized*Mathf.Sin(reach))*ground;
            return true;
        }
        // A distant machine is only a few pixels wide, and a tower next to the
        // player is larger than the screen. Keep all four corners in sight.
        internal static Rect Outline(Vector2 low,Vector2 high,float pad,float least,Vector2 screen){
            var middle=(low+high)*.5f;
            float w=Mathf.Max(least,high.x-low.x+2*pad)*.5f,h=Mathf.Max(least,high.y-low.y+2*pad)*.5f;
            return Rect.MinMaxRect(
                Mathf.Round(Mathf.Max(middle.x-w,pad)),Mathf.Round(Mathf.Max(middle.y-h,pad)),
                Mathf.Round(Mathf.Min(middle.x+w,screen.x-pad)),Mathf.Round(Mathf.Min(middle.y+h,screen.y-pad)));
        }
        // How far a label moves from the arrow at the screen edge to clear it. A
        // label is much wider than high, so one distance cannot suit all sides.
        internal static float Clearance(Vector2 way,float width,float height,float room){
            return Mathf.Min((width*.5f+room)/Mathf.Max(.001f,Mathf.Abs(way.x)),(height*.5f+room)/Mathf.Max(.001f,Mathf.Abs(way.y)));
        }
        // The text at the target must not cover the small window, which has
        // buttons. It leaves it the shortest way that stays on the screen.
        internal static Rect Beside(Rect label,Rect block,float gap,Vector2 screen){
            if(block.width<=0||!label.Overlaps(block))return label;
            var best=label;float way=float.MaxValue;
            foreach(var to in new[]{new Vector2(block.xMax+gap,label.y),new Vector2(block.xMin-gap-label.width,label.y),
                new Vector2(label.x,block.yMax+gap),new Vector2(label.x,block.yMin-gap-label.height)}){
                float far=(to-label.position).sqrMagnitude;
                if(far>=way||to.x<0||to.y<0||to.x+label.width>screen.x||to.y+label.height>screen.y)continue;
                way=far;best=new Rect(to,label.size);
            }
            return best;
        }
        // Above the outline, or below it when the top of the screen is too
        // close. Inside only when the outline fills the screen.
        internal static float LabelTop(Rect frame,float anchor,float height,float gap,float screen){
            float top=Mathf.Min(anchor,frame.yMin-gap)-height;
            if(top>=gap)return top;
            top=frame.yMin-gap-height;
            if(top>=gap*.5f)return top;
            top=frame.yMax+gap;
            return top+height<=screen-gap?top:frame.yMin+gap;
        }
    }
}
