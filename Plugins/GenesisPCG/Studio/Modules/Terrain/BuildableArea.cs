using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using P=System.Windows.Point;

partial class Studio {
    P[][] buildableContours=Array.Empty<P[]>();

    StreamGeometry greenEdges;
    static int SuitabilityClass(Site t,int i){
        switch(t.mask[i]){
            case 3:return 3;
            case 5:return 4;
            case 4:case 6:return 5;
            default:return t.slope[i]<5?0:t.slope[i]<15?1:2;
        }
    }
    static readonly int[] suitabilityColors={0x42BA85,0xE9CD51,0xE58C36,0xE34854,0x339AC3,0xAE72E5};
    // Edges lie on the exact pixel boundaries used by DrawImage. Walk clockwise
    // with green on the right, turning right first at diagonal contacts.
    P[][] BuildableContours(Site terrain){
        var g=terrain.g;
        return TraceCells(g,i=>g.z[i]>-1e30&&SuitabilityClass(terrain,i)==0,false);
    }
    static P[][] TraceCells(Terrain g,Func<int,bool> Green,bool selection){
        int w=g.w,h=g.h,stride=w+1;
        var edges=new byte[stride*(h+1)];
        double dx=g.dx/(selection?w-1:w),dy=g.dy/(selection?h-1:h),shift=selection?.5:0;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int i=y*w+x,v=y*stride+x;
            if(!Green(i))continue;
            if(y==0||!Green(i-w))edges[v]|=1;
            if(x==w-1||!Green(i+1))edges[v+1]|=2;
            if(y==h-1||!Green(i+w))edges[v+stride+1]|=4;
            if(x==0||!Green(i-1))edges[v+stride]|=8;
        }
        var delta=new[]{1,stride,-1,-stride};
        var rings=new List<P[]>();
        for(int start=0;start<edges.Length;start++)while(edges[start]!=0){
            int d=0,v=start;
            while((edges[v]&(1<<d))==0)d++;
            var ring=new List<P>();
            long twiceArea=0;
            do{
                edges[v]=(byte)(edges[v]&~(1<<d));
                int end=v+delta[d];
                twiceArea+=(v%stride)*(end/stride)-(end%stride)*(v/stride);
                int next=(d+1)%4;
                for(int n=0;n<3&&(edges[end]&(1<<next))==0;n++)next=(next+3)%4;
                if(d!=next||end==start)ring.Add(new P(g.x+(end%stride-shift)*dx,g.y+(end/stride-shift)*dy));
                v=end;d=next;
            }while(v!=start);
            if((selection||twiceArea>0)&&ring.Count>=3)rings.Add(ring.ToArray());
        }
        return rings.ToArray();
    }
    void RasterMap(){
        ground.Raster(view);
        greenEdges=null;
        if(view!="Buildability"||ground.site==null)return;
        buildableContours=BuildableContours(ground.site);
        var path=new StreamGeometry();
        using(var ctx=path.Open())foreach(var ring in buildableContours){
            ctx.BeginFigure(ring[0],false,true);
            for(int i=1;i<ring.Length;i++)ctx.LineTo(ring[i],true,false);
        }
        path.Freeze();greenEdges=path;
    }
    void RefreshBuildableArea(){
        if(ground==null)throw new InvalidOperationException("Capture an area in Unreal first.");
        ViewAs("Buildability");
        Status("Dashed outlines mark low-slope areas. Use District to adopt an outline.");
    }

    // Keep display contours at source resolution. Only the editable zone has a vertex cap.
    static P[] EditableBoundary(P[] ring){
        if(ring.Length<=256)return ring;
        var keep=new SortedSet<int>{0,ring.Length};
        var spans=new List<(int a,int b,int split,double error)>();
        void Split(int a,int b){
            var start=ring[a];var delta=ring[b%ring.Length]-start;
            double max=0;int split=-1;
            for(int i=a+1;i<b;i++){
                var v=ring[i]-start;
                double u=delta.LengthSquared==0?0:Math.Max(0,Math.Min(1,Vector.Multiply(v,delta)/delta.LengthSquared));
                double error=(v-u*delta).LengthSquared;
                if(error>max){max=error;split=i;}
            }
            if(split>=0)spans.Add((a,b,split,max));
        }
        Split(0,ring.Length);
        while(keep.Count<=256&&spans.Count>0){
            int best=0;
            for(int i=1;i<spans.Count;i++)if(spans[i].error>spans[best].error)best=i;
            var span=spans[best];spans.RemoveAt(best);keep.Add(span.split);
            Split(span.a,span.split);Split(span.split,span.b);
        }
        return keep.Take(keep.Count-1).Select(i=>ring[i]).ToArray();
    }
    static double RingSize(P[] ring){
        double sum=0;
        for(int i=1;i<ring.Length-1;i++)sum+=Vector.CrossProduct(ring[i]-ring[0],ring[i+1]-ring[0]);
        return Math.Abs(sum);
    }
    void AdoptBuildableOutline(){
        RefreshBuildableArea();
        var boundary=buildableContours.OrderByDescending(RingSize).Select(EditableBoundary)
            .Select(p=>NewZone("Boundary",p)).FirstOrDefault(Valid);
        if(boundary==null)throw new InvalidOperationException("No simple buildable outline. Draw the city boundary manually.");
        if(zones.Any(z=>z!=LimitZone&&!Outline(boundary,false).FillContains(Outline(z,false))))
            throw new InvalidOperationException("The outline would exclude existing districts. Edit the existing boundary instead.");
        SetZones(new[]{boundary}.Concat(zones.Where(z=>z!=LimitZone)).ToArray());
        Status("Buildable outline adopted. Edit it in Districts before generating streets.");
    }

    void PaintBuildableArea(DrawingContext dc){
        if(ground==null||view!="Buildability"||greenEdges==null)return;
        dc.PushTransform(new MatrixTransform(zoom,0,0,zoom,offset.X,offset.Y));
        dc.DrawGeometry(null,new Pen(Brushes.White,1.3/zoom){DashStyle=DashStyles.Dash},greenEdges);
        dc.Pop();
    }
}
