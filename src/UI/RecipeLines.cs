using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    // The lines of the structure picture. One trunk leaves every material and
    // branches to its users, in one colour of its own.
    public sealed class RecipeLines:MaskableGraphic {
        internal sealed class Wire {
            internal RecipeGraph.Link Link;
            internal Color Tone;
            internal Vector2[] Points;
        }
        internal readonly List<Wire> Wires=new List<Wire>();
        // The material under the pointer. Its own lines stand out, the rest of
        // its chain stays, all others fade. The cards follow in the same way.
        internal RecipeGraph.Trace Trace {get;private set;}
        internal Action<RecipeGraph.Trace> Lit;
        float until;
        internal void Show(RecipeGraph.Trace trace){
            // Crossing the gap between two cards must not flash.
            until=trace==null&&Trace!=null?Time.unscaledTime+.12f:0;
            if(trace!=null)Light(trace);
        }
        void Light(RecipeGraph.Trace trace){
            if(Trace==trace)return;
            Trace=trace;SetVerticesDirty();
            if(Lit!=null)Lit(trace);
        }
        void Update(){
            if(until>0&&Time.unscaledTime>=until){until=0;Light(null);}
        }
        // An even curve that leaves and arrives level.
        internal static void Bend(List<Vector2> path,Vector2 from,Vector2 to){
            const int steps=12;
            float reach=(to.x-from.x)*.5f;
            for(int i=path.Count==0?0:1;i<=steps;i++){
                float t=i/(float)steps,s=1-t;
                path.Add(s*s*s*from+3*s*s*t*new Vector2(from.x+reach,from.y)+3*s*t*t*new Vector2(to.x-reach,to.y)+t*t*t*to);
            }
        }
        protected override void OnPopulateMesh(VertexHelper mesh){
            mesh.Clear();
            for(int pass=0;pass<3;pass++)foreach(var wire in Wires){
                int rank=Trace==null?1:Trace.Rank(wire.Link);
                if(rank!=pass)continue;
                var tone=wire.Tone;
                tone.a=rank==2?1:rank==1?.62f:.09f;
                float width=rank==2?3:1.6f;
                for(int i=1;i<wire.Points.Length;i++)SiteGlobe.Stroke(mesh,wire.Points[i-1],wire.Points[i],width,tone);
            }
        }
    }
}
