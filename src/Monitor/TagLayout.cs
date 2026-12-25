using System.Collections.Generic;
using UnityEngine;

namespace FactoryCompass {
    // Places labels over spots in the world, in GUI coordinates that run
    // downwards. Free of game state so that the offline checks can use it.
    internal static class TagLayout {
        // Call it from the nearest spot to the farthest. A label that would
        // cover a nearer one moves up. When that takes it away from its spot,
        // or off the screen, it is left out.
        internal static bool Place(List<Rect> taken,Vector2 spot,Vector2 size,float gap,float lift,Vector2 screen,out Rect box){
            box=new Rect(Mathf.Round(spot.x-size.x/2),Mathf.Round(spot.y-gap-size.y),size.x,size.y);
            if(box.xMin<0||box.xMax>screen.x||spot.y>screen.y||spot.y<0)return false;
            float least=box.y-lift;
            for(int tries=0;tries<=taken.Count;tries++){
                float up=box.y;
                foreach(var other in taken)
                    if(box.xMin<other.xMax+gap/2&&box.xMax>other.xMin-gap/2&&box.yMin<other.yMax&&box.yMax>other.yMin)
                        up=Mathf.Min(up,other.yMin-size.y-1);
                if(up==box.y)break;
                box.y=up;
                if(box.y<least)return false;
            }
            if(box.y<0)return false;
            taken.Add(box);return true;
        }
        // Full size next to the player, smaller further away.
        internal static float Scale(float away,float reach){
            return Mathf.Lerp(1,.72f,Mathf.Clamp01((away-25)/Mathf.Max(1,reach-25)));
        }
    }
}
