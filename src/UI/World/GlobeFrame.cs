using UnityEngine;

namespace FactoryCompass {
    // How the globe is turned, and the way between a place on the ground and
    // a point in the picture.
    internal struct GlobeFrame {
        internal Vector3 Axis,Right,Up;
        internal Vector2 Middle;
        internal float Radius,Zoom;
        internal static Vector3 Normal(float lon,float lat){
            float ring=Mathf.Cos(lat);
            return new Vector3(ring*Mathf.Sin(lon),Mathf.Sin(lat),-ring*Mathf.Cos(lon));
        }
        internal static GlobeFrame Look(float lon,float lat,float zoom,float radius,Vector2 middle){
            var frame=new GlobeFrame{Axis=Normal(lon,lat),Right=new Vector3(Mathf.Cos(lon),0,Mathf.Sin(lon)),
                Middle=middle,Radius=radius,Zoom=zoom};
            frame.Up=Vector3.Cross(frame.Right,frame.Axis);
            return frame;
        }
        internal Vector2 Flat(Vector3 n){return new Vector2(Vector3.Dot(Right,n),Vector3.Dot(Up,n))*Zoom;}
        internal bool Project(Vector3 n,out Vector2 point){
            var offset=Flat(n);
            point=Middle+offset*Radius;
            return Vector3.Dot(Axis,n)>=0&&offset.sqrMagnitude<=1.0001f;
        }
        internal bool Unproject(Vector2 point,out Vector3 n){
            n=Vector3.zero;
            if(Radius<=0)return false;
            var offset=(point-Middle)/Radius;
            if(offset.sqrMagnitude>1.0001f)return false;
            offset/=Zoom;
            n=(Right*offset.x+Up*offset.y+Axis*Mathf.Sqrt(Mathf.Max(0,1-offset.sqrMagnitude))).normalized;
            return true;
        }
    }
}
