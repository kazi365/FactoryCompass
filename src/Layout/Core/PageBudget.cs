using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // Compare actual exported envelopes, never the square enclosing the
        // old pages on a virtual canvas. Integer arithmetic rounds down.
        internal static bool WithinPageBudget(int compactArea,int newArea){
            return compactArea>0 && newArea>0 && 4L*newArea<=5L*compactArea;
        }

        // Largest unobstructed rectangle in the projected footprint. Towers
        // occupy their bodies, not their exclusion radii. A power pole in the
        // middle of an empty yard must not make the yard disappear.
        internal static int EmptyYard(BlueprintData page){
            int w=page.dragBoxSize_x,h=page.dragBoxSize_y;
            if(w<=0||h<=0||w>950||h>156)return int.MaxValue;
            return LargestYard(GroundTaken(page),w,h,4)[0];
        }
        // Rows and columns from which on a piece of bare ground counts.
        internal const int WideYard=7;
        // Bare ground with machines or belts all round it: the largest yard
        // and all of them. Nothing else can be built there. A yard at the
        // rim is left out, it is open to the outside.
        internal static int[] RingedYards(BlueprintData page,int least){
            return ShutYards(GroundTaken(page),page.dragBoxSize_x,page.dragBoxSize_y,least);
        }
        internal static int[] ShutYards(bool[] floor,int w,int h,int least){
            int most=0,sum=0;
            for(;;){
                var yard=LargestYard(floor,w,h,least);
                if(yard[0]==0)return new[]{most,sum};
                int x=yard[1],y=yard[2],across=yard[3],tall=yard[0]/across;
                if(x>0&&y>0&&x+across<w&&y+tall<h){most=Math.Max(most,yard[0]);sum+=yard[0];}
                for(int j=y;j<y+tall;j++)for(int i=x;i<x+across;i++)floor[j*w+i]=true;
            }
        }
        static bool[] GroundTaken(BlueprintData page){
            int w=page.dragBoxSize_x,h=page.dragBoxSize_y;
            var floor=new bool[w*h];
            foreach(var b in page.buildings){
                if(GridPiece(b))continue;
                bool arm=Stock.IsArm(b.itemId),turn=TurnedBody(b);
                int dx=BodyPadding(b,!turn),dy=BodyPadding(b,turn);
                int x=(int)Math.Round(b.localOffset_x),y=(int)Math.Round(b.localOffset_y);
                int toX=arm?(int)Math.Round(b.localOffset_x2):x;
                int toY=arm?(int)Math.Round(b.localOffset_y2):y;
                for(int j=Math.Max(0,Math.Min(y,toY)-dy);j<=Math.Min(h-1,Math.Max(y,toY)+dy);j++)
                    for(int i=Math.Max(0,Math.Min(x,toX)-dx);i<=Math.Min(w-1,Math.Max(x,toX)+dx);i++)
                        floor[j*w+i]=true;
            }
            return floor;
        }
        // Its size, left end, lower end and width.
        static int[] LargestYard(bool[] floor,int w,int h,int least){
            // A narrow service aisle is not a tower-sized void. Pop each
            // histogram column once per row, including the right sentinel.
            var best=new int[4];
            var height=new int[w+1];
            var stack=new int[w+1];
            for(int y=0;y<h;y++){
                int count=0;
                for(int x=0;x<=w;x++){
                    if(x<w)height[x]=floor[y*w+x]?0:height[x]+1;
                    while(count>0 && height[stack[count-1]]>height[x]){
                        int rows=height[stack[--count]];
                        int cols=count==0?x:x-1-stack[count-1];
                        if(rows>=least && cols>=least && rows*cols>best[0])
                            best=new[]{rows*cols,x-cols,y-rows+1,cols};
                    }
                    stack[count++]=x;
                }
            }
            return best;
        }
        internal static bool NoLargeYard(BlueprintData page){
            return 10L*EmptyYard(page)<=(long)page.dragBoxSize_x*page.dragBoxSize_y;
        }
    }
}
