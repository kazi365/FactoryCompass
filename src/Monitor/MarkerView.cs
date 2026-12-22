using UnityEngine;

namespace FactoryCompass {
    // Where a local target goes on screen, in GUI coordinates that run
    // downwards. Free of game state so that the offline checks can use it.
    internal static class MarkerView {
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
