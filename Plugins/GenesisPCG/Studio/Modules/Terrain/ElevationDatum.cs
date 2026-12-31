using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using P=System.Windows.Point;

partial class Studio {
    // All stored heights, edits and Unreal payloads remain absolute centimetres.
    double zeroCm;
    P? datumPoint;
    bool settingDatum;
    double LocalZ(double cm)=>(cm-zeroCm)/100;
    void InitDatum(){
        Btn("ZeroAuto").Click+=(s,e)=>Run(()=>{HidePanel();SetAreaDatum(new Rect(World(new P()),World(new P(board.ActualWidth,board.ActualHeight))),true);});
        Btn("ZeroWorld").Click+=(s,e)=>{HidePanel();SetDatum(0,"World");};
        foreach(var name in new[]{"ZeroPoint","ZeroArea"})Btn(name).Click+=(s,e)=>{
            Tool(name);Report(name=="ZeroArea"?"Select two opposite corners for local zero.":"Click a point to set local zero.");
        };
        El<CheckBox>("ShowSpots").Click+=(s,e)=>board.InvalidateVisual();
        ResetDatum();
    }
    void ResetDatum(){SetDatum(0,"World");}
    void AutoDatumOnLoad(){
        if(ground==null)return;
        try{SetAreaDatum(new Rect(ground.x,ground.y,ground.dx,ground.dy),true);}
        catch(Exception ex){Report("Using world Z. "+ex.Message);}
    }
    void UpdateElevationInfo(){
        spotTerrain=null;
        if(ground==null)return;
        Label("TerrainInfo").Text=$"{ground.dx/100:0.#} × {ground.dy/100:0.#} m   /   {ground.w} × {ground.h} samples\nZ   {LocalZ(ground.min):0.0} – {LocalZ(ground.max):0.0} m";
    }
    void SetDatum(double cm,string kind,P? point=null){
        datumPoint=point;
        var water=El<TextBox>("WaterLevel");
        settingDatum=true;
        try{
            if(El<CheckBox>("ProtectLowland").IsChecked==true&&double.TryParse(water.Text,out var old))
                water.Text=(old+(zeroCm-cm)/100).ToString("0.########");
            zeroCm=cm;
        }finally{settingDatum=false;}
        El<TextBox>("LevelM").Text="0";
        string text=kind=="World"?"World Z":$"{kind} zero  ·  World Z {cm/100:0.00} m";
        Label("ZeroReadout").Text=Label("ZeroInfo").Text=text;
        Label("Coordinates").Text="";
        UpdateElevationInfo();chart?.InvalidateVisual();board.InvalidateVisual();
        if(ground!=null){UpdateInfo();Report(text+"   ·   Level target set to 0 m");}
    }
    void PickDatum(P p){
        if(ground==null||double.IsNaN(ground.Height(p)))throw new Exception("Pick a valid point on the terrain.");
        if(mode=="ZeroPoint")SetDatum(ground.Height(p),"Point",p);
        else if(draft.Count==0){draft.Add(p);Report("Select the opposite corner.");return;}
        else SetAreaDatum(new Rect(draft[0],p),false);
        Tool("Select");
    }
    void SetAreaDatum(Rect bounds,bool auto){
        if(ground==null)throw new Exception("Capture terrain first.");
        int w=ground.w,h=ground.h;
        var siteMask=auto?Analyze(false,true):null;
        var candidates=new bool[w*h];
        var values=new List<int>();
        for(int i=0;i<candidates.Length;i++){
            if(ground.z[i]<-1e30||!bounds.Contains(ground.x+(i%w)*ground.dx/(w-1),ground.y+(i/w)*ground.dy/(h-1)))continue;
            if(!auto)values.Add(i);
            else candidates[i]=SuitabilityClass(siteMask,i)==0;
        }
        if(auto){
            var queue=new int[w*h];
            int tail=0;
            void Visit(int k){if(candidates[k]){candidates[k]=false;queue[tail++]=k;}}
            for(int i=0;i<queue.Length;i++){
                if(!candidates[i])continue;
                tail=0;Visit(i);
                for(int n=0;n<tail;n++){
                    int k=queue[n];
                    if(k%w!=0)Visit(k-1);
                    if(k%w<w-1)Visit(k+1);
                    if(k>=w)Visit(k-w);
                    if(k<queue.Length-w)Visit(k+w);
                }
                if(tail<=values.Count)continue;
                values.Clear();
                for(int n=0;n<tail;n++)values.Add(queue[n]);
            }
        }
        if(values.Count==0)throw new Exception(auto?"No green area in view. Use Zero → Set zero.":"Select a larger area with valid elevations.");
        values.Sort((a,b)=>ground.z[a].CompareTo(ground.z[b]));int count=values.Count;
        double median=((double)ground.z[values[(count-1)/2]]+ground.z[values[count/2]])/2;
        var centre=new P(values.Average(i=>(double)(i%w)),values.Average(i=>(double)(i/w)));
        double best=double.MaxValue;int mark=values[count/2];
        foreach(int i in values){
            if(Math.Abs(ground.z[i]-median)>Math.Max(1,Math.Abs(ground.z[values[count/2]]-median)))continue;
            double distance=(new P(i%w,i/w)-centre).LengthSquared;
            if(distance<best){best=distance;mark=i;}
        }
        SetDatum(median,auto?"Auto":"Area",new P(ground.x+mark%w*ground.dx/(w-1),ground.y+mark/w*ground.dy/(h-1)));
    }

    Terrain spotTerrain;
    Rect spotBounds;
    readonly List<(P point,string text,int rank)> spots=new List<(P,string,int)>();
    void PaintSpots(DrawingContext dc){
        if(ground==null||view=="Prepared"||El<CheckBox>("ShowSpots").IsChecked!=true)return;
        double w=board.ActualWidth,h=board.ActualHeight;
        if(w<190||h<150)return;
        var visible=new Rect(World(new P()),World(new P(w,h)));
        if(spotTerrain!=ground||spotBounds!=visible){
            spotTerrain=ground;spotBounds=visible;spots.Clear();
            int nx=ground.w,ny=ground.h;
            double dx=ground.dx/(nx-1),dy=ground.dy/(ny-1);
            int x0=Math.Max(0,(int)Math.Ceiling((visible.Left-ground.x)/dx)),x1=Math.Min(nx-1,(int)Math.Floor((visible.Right-ground.x)/dx));
            int y0=Math.Max(0,(int)Math.Ceiling((visible.Top-ground.y)/dy)),y1=Math.Min(ny-1,(int)Math.Floor((visible.Bottom-ground.y)/dy));
            int cols=Math.Max(1,(int)(w/180)),rows=Math.Max(1,(int)(h/145));
            var peaks=Enumerable.Repeat(-1,cols*rows).ToArray();
            int hi=-1,lo=-1;var z=ground.z;
            for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){
                int k=y*nx+x;
                if(z[k]<-1e30)continue;
                if(hi<0||z[k]>z[hi])hi=k;
                if(lo<0||z[k]<z[lo])lo=k;
                int cell=(y-y0)*rows/(y1-y0+1)*cols+(x-x0)*cols/(x1-x0+1);
                if(peaks[cell]<0||z[k]>z[peaks[cell]])peaks[cell]=k;
            }
            void Place(int k,int rank){
                if(k<0)return;
                var p=Screen(new P(ground.x+k%nx*dx,ground.y+k/nx*dy));
                var label=new P(Math.Max(60,Math.Min(w-60,p.X)),Math.Max(73,Math.Min(h-69,p.Y)));
                if(label.X<110&&label.Y>h-200)label.X=114;
                if(rank==0&&spots.Any(a=>Math.Abs(a.point.X-label.X)<137&&Math.Abs(a.point.Y-label.Y)<88))return;
                if(rank!=0&&spots.Any(a=>Math.Abs(a.point.X-label.X)<108&&Math.Abs(a.point.Y-label.Y)<26))label.Y+=label.Y>h/2?-26:26;
                spots.Add((label,(rank==1?"High  ":rank==-1?"Low  ":"")+LocalZ(z[k]).ToString("+0.#;-0.#;0")+" m",rank));
            }
            Place(hi,1);if(lo!=hi)Place(lo,-1);
            if(datumPoint.HasValue&&visible.Contains(datumPoint.Value)){
                var marker=Screen(datumPoint.Value);
                if(marker.X>55&&marker.X<w-55&&marker.Y>78&&marker.Y<h-64&&
                   !spots.Any(a=>Math.Abs(a.point.X-marker.X)<110&&Math.Abs(a.point.Y-marker.Y)<28))
                    spots.Add((marker,"Zero  0 m",2));
            }
            if(hi>=0&&z[hi]-z[lo]>1)foreach(int k in peaks.Where(k=>k>=0&&k!=hi&&k!=lo).OrderByDescending(k=>z[k]))Place(k,0);
        }
        foreach(var s in spots){
            double width=s.rank==0?71:s.rank==2?68:106;
            dc.DrawRoundedRectangle(Hue("#D6162023"),null,new Rect(s.point.X-width/2,s.point.Y-10,width,20),4,4);
            TextAt(dc,s.text,new P(s.point.X-width/2+7,s.point.Y-8),s.rank==2?Brushes.Aquamarine:s.rank==1?Brushes.Gold:s.rank==-1?Brushes.LightSkyBlue:Brushes.White,11);
        }
    }
}
