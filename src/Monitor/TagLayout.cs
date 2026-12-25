using System.Collections.Generic;
using UnityEngine;

namespace FactoryCompass {
    // How much of a label is on the screen.
    internal enum TagForm {Hidden,Small,Full}
    internal sealed class TagState {
        internal TagForm Form;
        // Hidden for want of room, not because its spot is off the screen.
        internal bool Crowded;
        internal float Shrunk=-99;
        internal void Hide(){Form=TagForm.Hidden;Crowded=false;}
    }
    // Tells a view that turns from one that stands still, at any frame rate.
    internal sealed class TagTurn {
        // Quaternion.Angle says 0 for less than 0.16 degrees, and at 170 frames
        // a second a turn of 24 degrees a second stays below that in every
        // frame. So the turn is added up over this many seconds.
        const float Span=.1f;
        Quaternion from;
        float since=-99;
        // When the view was last seen turning.
        internal float Last=-99;
        internal void See(Quaternion view,float now){
            if(Quaternion.Angle(view,from)>TagLayout.Turning*Mathf.Max(Span,now-since))Last=now;
            else if(now-since<Span)return;
            from=view;since=now;
        }
    }
    // Places labels over spots in the world, in GUI coordinates that run
    // downwards. Free of game state so that the offline checks can use it.
    internal static class TagLayout {
        // While the view turns, neighbours touch and part again many times a
        // second. A label that gave way waits until the view has been still for
        // so long. Slower than `Turning`, in degrees a second, counts as still:
        // a walk round the planet turns the view as well.
        internal const float Rest=.5f,Turning=8;
        // Room that a label needs around it before it shows more than now.
        const float Spare=10,SpareSmall=6;

        static bool Free(List<Rect> taken,Rect box,float room){
            foreach(var other in taken)
                if(box.xMin<other.xMax+room&&box.xMax>other.xMin-room&&box.yMin<other.yMax+room&&box.yMax>other.yMin-room)return false;
            return true;
        }
        // Call it from the nearest spot to the farthest. A label hangs over its
        // spot and nowhere else, so it moves with the machine and never jumps.
        // Without room for all of it only the small form is shown, then none.
        // `scale`: pixels for one unit of the spare room, `more`: the screen may
        // take one more label, `turned`: when the view was last seen turning.
        internal static TagForm Place(List<Rect> taken,TagState state,Vector2 spot,Vector2 full,Vector2 small,float gap,Vector2 screen,float scale,
            bool more,float now,float turned,out Rect box){
            var was=state.Form;var form=full==small?TagForm.Small:TagForm.Full;
            bool waits=now-state.Shrunk<=Rest||now-turned<=Rest&&(was==TagForm.Small||state.Crowded),crowded=false;
            box=new Rect();
            for(;form>TagForm.Hidden;form--){
                var size=form==TagForm.Full?full:small;
                var at=new Rect(spot.x-size.x/2,spot.y-gap-size.y,size.x,size.y);
                if(at.xMin<0||at.xMax>screen.x||at.yMin<0||spot.y>screen.y)continue;
                if(!more||(was>=form?!Free(taken,at,0):waits||!Free(taken,at,scale*(form==TagForm.Full?Spare:SpareSmall)))){crowded=true;continue;}
                taken.Add(box=at);break;
            }
            if(form<was&&crowded)state.Shrunk=now;
            state.Form=form;state.Crowded=form==TagForm.Hidden&&crowded;
            return form;
        }
        // Full size next to the player, smaller further away.
        internal static float Scale(float away,float reach){
            return Mathf.Lerp(1,.72f,Mathf.Clamp01((away-25)/Mathf.Max(1,reach-25)));
        }
    }
}
