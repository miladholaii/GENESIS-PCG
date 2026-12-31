using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using P=System.Windows.Point;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class Studio {
    Site proposalBed;
    Shape[] proposal=new Shape[0];
    void ClearCity(){
        proposalBed=null;proposal=new Shape[0];Label("CityStats").Text="";
        model?.InvalidateVisual();Btn("AcceptCity").IsEnabled=false;board.InvalidateVisual();
        if(connected&&planRev!="")UpdateInfo();
    }
    void InitCity(){
        Btn("AnalyzeSite").Click+=(s,e)=>{
            try{
                ClearCity();RefreshBuildableArea();
            }catch(Exception ex){Report(ex.Message);}
        };
        El<ComboBox>("TerrainMode").SelectionChanged+=(s,e)=>ClearCity();
        foreach(var key in new[]{"PlantBeds","Divide","Varied","IranianPatterns","CompactHousing"}){
            var box=El<CheckBox>(key);
            box.Checked+=(s,e)=>ClearCity();box.Unchecked+=(s,e)=>ClearCity();
        }
        Btn("PreviewCity").Click+=(s,e)=>Generate();
        Btn("RandomCity").Click+=(s,e)=>{El<TextBox>("CitySeed").Text=new Random().Next(1000000).ToString();Generate();};
        Btn("CancelCity").Click+=(s,e)=>ClearCity();
        Btn("AcceptCity").Click+=(s,e)=>{
            if(pending==""&&proposal.Length>0)Commit(proposal,null,new string[0],bed:proposalBed);
        };
        Btn("GradeNow").Click+=(s,e)=>{
            if(strokes.Count>0||view=="Prepared"){Report("Finish the terrain preview before grading roads.");return;}
            Design(true);
        };
        Btn("CutCity").Click+=(s,e)=>Excavate();
        foreach(var n in new[]{"CitySeed","BlockSize","Grade","MinRun","Depth","Fill","SmoothPct","StepM","StreetWalk","AlleyWalk","BedSpacing","MedianM"})El<TextBox>(n).TextChanged+=(s,e)=>ClearCity();
        foreach(var n in new[]{"NorthAngle","SunLatitude","SunDay","SolarHour"})El<TextBox>(n).TextChanged+=(s,e)=>board.InvalidateVisual();
        foreach(var n in new[]{"GhostNetwork","ShowDensity","ShowSun"}){
            El<CheckBox>(n).Checked+=(s,e)=>board.InvalidateVisual();El<CheckBox>(n).Unchecked+=(s,e)=>board.InvalidateVisual();
        }
        ClearCity();
    }
    void Excavate(){
        if(ground==null||terrainId==""){Status("Capture terrain first.");return;}
        if(proposal.Length>0){Status("Apply or discard your preview first.");return;}
        if(!double.TryParse(El<TextBox>("Grade").Text,out double grade)||!(grade>=1&&grade<=25)||
           !double.TryParse(El<TextBox>("Depth").Text,out double depth)||!(depth>=.1&&depth<=10)){
            Status("Grade 1–25%, depth 0.1–10 m.");return;
        }
        Send("plan.cut",new D{{"selected",doc.selected},{"capture",terrainId},{"grade",grade},{"depth",depth}});
    }
    void Generate(){
        try{GenerateSite();}catch(Exception ex){ClearCity();Report(ex.Message);}
    }
    void GenerateSite(){
        ClearCity();Mode("Select");
        if(ground==null||terrainId==""){Status("Capture a Landscape or closed boundary first.");return;}
        if(!int.TryParse(El<TextBox>("CitySeed").Text,out int seed)||
           !double.TryParse(El<TextBox>("BlockSize").Text,out double block)||!(block>=22&&block<=150)||
           !double.TryParse(El<TextBox>("Grade").Text,out double grade)||!(grade>=1&&grade<=25)){
            Status("Enter an integer seed, blocks 22–150 m and grade 1–25%.");return;
        }
        var terrain=Analyze();
        double bend=Setting("Curvature",0,100)/100;
        int axes=(int)Setting("MainAxes",1,12);
        double linkage=Setting("Connectivity",0,100);
        double goal=Setting("PopulationGoal",1,10000000);
        double marketDemand=Setting("MarketDemand",0,100);
        double affordable=Setting("AffordableHousing",0,100),premium=Setting("PremiumHousing",0,100);
        if(affordable+premium>100)throw new InvalidOperationException("Affordable and premium housing shares must total at most 100%.");
        block*=Math.Pow(2,(50-Setting("LocalDensity",0,100))/100);
        var prepared=terrain.z.ToArray();
        double Height(P pt){int k=terrain.Index(pt);return k<0||terrain.mask[k]!=0?double.NaN:prepared[k];}
        grade/=100;block*=100;
        bool varied=El<CheckBox>("Varied").IsChecked==true;
        bool iranian=El<CheckBox>("IranianPatterns").IsChecked==true;
        bool compact=El<CheckBox>("CompactHousing").IsChecked==true;
        var rng=new Random(seed);double jitter=Math.Min(.85,(Style()=="Organic"?.39:Style()=="Engineered"?.07:.28)+bend*.52);
        double mainMargin=400+Walk("Street")+47+40,sideMargin=225+Walk("Alley")+47+40;
        double border=Math.Max(mainMargin,sideMargin)+35;
        var allowed=LimitZone==null?null:Outline(LimitZone,false);
        var blocked=zones.Where(z=>z.meta=="Exclude").Select(z=>Outline(z,false)).ToArray();
        var area=allowed?.Bounds??new Rect(ground.x,ground.y,ground.dx,ground.dy);
        if(El<CheckBox>("GrowthByPopulation").IsChecked==true){
            double fraction=Math.Min(1,Math.Sqrt(goal/Setting("TargetDensity",1,5000)*1e8/(area.Width*area.Height)));
            double cx=area.X+area.Width/2,cy=area.Y+area.Height/2;
            area=new Rect(cx-area.Width*fraction/2,cy-area.Height*fraction/2,area.Width*fraction,area.Height*fraction);
        }
        double width=area.Width-2*border,height=area.Height-2*border;
        // Bound actor count on kilometre-scale captures while leaving small plans unchanged.
        block=Math.Max(block,Math.Max(width,height)/17.95);
        double frontage=iranian||compact?Math.Max(850,terrain.sx*1.65):
            allowed==null?1250:Math.Max(1250,Math.Max(terrain.sx*2,block/4));
        if(Math.Min(width,height)<2100||Math.Max(width,height)>block*24){Status("Capture a smaller region or change block size (33 m minimum, 24 blocks per axis).");return;}
        int nx=Math.Max(1,(int)(width/block)),ny=Math.Max(1,(int)(height/block));
        double dx=width/nx,dy=height/ny;
        var node=new P[nx+1,ny+1];
        string gridKey=$"{terrainId}/{area}/{seed}/{nx}/{ny}";
        if(gridKey!=networkGridKey){networkEdits.Clear();networkGridKey=gridKey;}
        P mix(P a,P b,double t)=>a+(b-a)*t;
        double Cost(P a,P b){
            double z=Height(a),d=(b-a).Length/12,c=0;
            for(int i=1;i<=12;i++){
                double next=Height(mix(a,b,i/12.0)),slope=Math.Abs(next-z)/d;
                if(double.IsNaN(slope))return 1e5;
                c+=Math.Pow(Math.Max(0,slope-grade),2)+.08*slope*slope;z=next;
            }
            return c;
        }
        // Shared junctions keep neighboring blocks watertight. Choose low-grade incident edges.
        for(int y=0;y<=ny;y++)for(int x=0;x<=nx;x++){
            P origin=new P(area.X+border+x*dx,area.Y+border+y*dy);
            double best=double.MaxValue;
            for(int k=0;k<12;k++){
                double u=k==0||x==0||x==nx?0:(rng.NextDouble()-.5)*jitter;
                double v=k==0||y==0||y==ny?0:(rng.NextDouble()-.5)*jitter;
                P p=origin+new Vector(u*dx,v*dy);
                double score=.03*(u*u+v*v)+rng.NextDouble()*.008;
                if(x>0)score+=Cost(node[x-1,y],p);
                if(y>0)score+=Cost(node[x,y-1],p);
                if(x<nx)score+=.55*Cost(p,origin+new Vector(dx,0));
                if(y<ny)score+=.55*Cost(p,origin+new Vector(0,dy));
                if(score<best){best=score;node[x,y]=p;}
            }
            if(networkEdits.TryGetValue((x,y),out var moved))node[x,y]=moved;
        }
        var avoid=doc.items.Where(f=>f.Count()>0).Select(f=>{
            var r=Outline(f,false).Bounds;r.Inflate(f.closed?50:f.size/2+50,f.closed?50:f.size/2+50);return r;
        }).ToArray();
        var cells=new HashSet<int>();
        for(int y=0;y<ny;y++)for(int x=0;x<nx;x++){
            Rect box=new Rect(node[x,y],node[x+1,y+1]);box.Union(node[x+1,y]);box.Union(node[x,y+1]);box.Inflate(border-20,border-20);
            if(allowed!=null){
                var blockBox=new System.Windows.Media.RectangleGeometry(box);
                if(!allowed.FillContains(blockBox)||blocked.Any(z=>z.FillContainsWithDetail(blockBox)!=System.Windows.Media.IntersectionDetail.Empty))continue;
            }
            if(avoid.Any(b=>box.IntersectsWith(b)))continue;
            bool ok=true;
            int x0=(int)((box.Left-ground.x)*(ground.w-1)/ground.dx),x1=(int)Math.Ceiling((box.Right-ground.x)*(ground.w-1)/ground.dx);
            int y0=(int)((box.Top-ground.y)*(ground.h-1)/ground.dy),y1=(int)Math.Ceiling((box.Bottom-ground.y)*(ground.h-1)/ground.dy);
            for(int j=y0;j<=y1&&ok;j++)for(int i=x0;i<=x1;i++)
                if(i<0||j<0||i>=ground.w||j>=ground.h||terrain.mask[i+j*ground.w]!=0){ok=false;break;}
            if(ok)cells.Add(y*nx+x);
        }
        int attempts=0;
        var available=cells.ToArray();var forbidden=new HashSet<int>();
        Retry:
        terrain.z=prepared.ToArray();
        cells=new HashSet<int>(available.Where(n=>!forbidden.Contains(n)));
        var city=new HashSet<int>();
        while(cells.Count>0){
            var component=new HashSet<int>();var queue=new Queue<int>();queue.Enqueue(cells.Min());
            while(queue.Count>0){
                int n=queue.Dequeue();if(!cells.Remove(n))continue;component.Add(n);
                if(n%nx>0)queue.Enqueue(n-1);if(n%nx<nx-1)queue.Enqueue(n+1);
                queue.Enqueue(n+nx);queue.Enqueue(n-nx);
            }
            if(component.Count>city.Count)city=component;
        }
        if(city.Count==0){Status("No clear blocks. Use a smaller block size or capture an empty region.");return;}
        bool cell(int x,int y)=>x>=0&&y>=0&&x<nx&&y<ny&&city.Contains(y*nx+x);
        int mx=(int)Math.Round(city.Average(n=>n%nx+.5)),my=(int)Math.Round(city.Average(n=>n/nx+.5));
        HashSet<int> MainRoutes(int center,int count,int size){
            var routes=new HashSet<int>();
            if(count>0)routes.Add(center);
            while(routes.Count<count&&routes.Count<size+1)
                routes.Add(Enumerable.Range(0,size+1).Where(i=>!routes.Contains(i))
                    .OrderByDescending(i=>routes.Min(j=>Math.Abs(i-j))).First());
            return routes;
        }
        var xRoutes=MainRoutes(mx,axes/2,nx);var yRoutes=MainRoutes(my,(axes+1)/2,ny);
        var result=new List<Shape>();
        void Add(IEnumerable<P> pts,bool polygon,string category,double size){
            var f=Create(pts,polygon,false);f.layer=category;f.size=size;result.Add(f);
        }
        void Roads(bool horizontal,int rows,int cols,HashSet<int> mains){
            for(int j=0;j<=rows;j++){
                var line=new List<P>();
                bool main=mains.Contains(j);
                for(int i=0;i<=cols;i++){
                    bool sideA=horizontal?cell(i,j):cell(j,i);
                    bool sideB=horizontal?cell(i,j-1):cell(j-1,i);
                    bool active=(sideA||sideB)&&(horizontal||main||!sideA||!sideB||
                        Math.Abs(((long)seed*73+i*173L+j*293L)%100)<linkage);
                    if(active||line.Count>0)line.Add(horizontal?node[i,j]:node[j,i]);
                    if(!active&&line.Count>0){
                        Add(line,false,main?"Street":"Alley",main?800:450);line.Clear();
                    }
                }
            }
        }
        Roads(true,ny,nx,yRoutes);Roads(false,nx,ny,xRoutes);
        int roads=result.Count;
        foreach(int n in city.OrderBy(n=>n)){
            int x=n%nx,y=n/nx;
            P a=node[x,y],b=node[x+1,y],c=node[x+1,y+1],d=node[x,y+1];
            P at(double u,double v)=>mix(mix(a,b,u),mix(d,c,u),v);
            double Distance(P p,P q,P r)=>Math.Abs(Vector.CrossProduct(q-p,r-p))/(q-p).Length;
            double margin(int i,HashSet<int> routes)=>routes.Contains(i)?mainMargin:sideMargin;
            double l=margin(x,xRoutes)/Math.Min(Distance(a,d,b),Distance(a,d,c));
            double r=1-margin(x+1,xRoutes)/Math.Min(Distance(b,c,a),Distance(b,c,d));
            double top=margin(y,yRoutes)/Math.Min(Distance(a,b,c),Distance(a,b,d));
            double bottom=1-margin(y+1,yRoutes)/Math.Min(Distance(c,d,a),Distance(c,d,b));
            if(r-l<.15||bottom-top<.15)continue;
            bool center=xRoutes.Contains(x)||xRoutes.Contains(x+1)||yRoutes.Contains(y)||yRoutes.Contains(y+1);
            var active=UseAt(at(.5,.5))?.meta;
            bool park=active=="Park"||active==null&&rng.NextDouble()<.12;
            int count=park?1:Math.Max(1,(int)((r-l)*dx/(active=="Luxury"?frontage*1.6:frontage)));
            int rows=park|| (bottom-top)*dy<Math.Max(1900,terrain.sy*3)?1:2;
            count=Math.Min(count,Math.Max(1,Math.Max(1,(1900-roads)/city.Count)/rows));
            for(int i=0;i<count;i++)for(int j=0;j<rows;j++){
                double u=l+(r-l)*i/count+30/dx,v=top+(bottom-top)*j/rows+30/dy;
                double U=l+(r-l)*(i+1)/count-30/dx,V=top+(bottom-top)*(j+1)/rows-30/dy;
                bool variation=!iranian&&varied&&!park&&active!="Luxury"&&active!="Park";
                if(variation&&count>=2){
                    if(i%2==0&&i+1<count)U+=30/dx;
                    if(i%2==1)u-=30/dx;
                }
                var pts=new[]{at(u,v),at(U,v),at(U,V),at(u,V)};
                var heights=pts.Select(p=>Height(p)).ToArray();
                bool green=park||heights.Max()-heights.Min()>850;
                if(allowed!=null&&UseAt(at((u+U)/2,(v+V)/2))?.meta=="Luxury"){
                    var mid=at((u+U)/2,(v+V)/2);
                    pts=pts.Select(p=>mix(p,mid,.22)).ToArray();
                }
                else if(variation&&!green){
                    int kind=(int)(((long)n*37+i*11+j*7+Math.Abs((long)seed))%13);
                    // Trim the outer corner only. Paired row houses keep the entire party edge.
                    if(i%2==1)pts=new[]{pts[1],pts[0],pts[3],pts[2]};
                    if(kind==0&&(count==1||i==count-1&&i%2==0))pts=new[]{pts[0],pts[1],pts[2]};
                    else if(kind==1||kind==2)pts=new[]{mix(pts[0],pts[1],.3),pts[1],pts[2],pts[3],mix(pts[0],pts[3],.38)};
                    else if(kind==3||kind==4)pts[0]=mix(pts[0],pts[3],.26);
                    if(i%2==1)Array.Reverse(pts);
                }
                if(iranian&&active!="Landmark"){
                    long pick=unchecked((long)seed*104729+n*15731L+i*337L+j*997L);
                    bool market=!green&&(active=="Market"||active==null&&center&&Math.Abs(pick%100)<marketDemand);
                    var patterned=PatternLot(pts,j>0,green,market,!green&&(center||Math.Abs(pick%4)==0),
                        pick,p=>!double.IsNaN(Height(p)));
                    if(patterned!=null)result.Add(patterned);
                }else{
                    string layer=green?"Park":center&&rng.NextDouble()<marketDemand/100?"Market":"Housing";
                    if(compact&&layer=="Housing"&&active!="Luxury"&&active!="Landmark"){
                        var axis=b-a;if(axis.Length>1){
                            axis.Normalize();
                            var origin=pts[0];
                            var across=pts.Select(p=>Vector.Multiply(p-origin,axis)).ToArray();
                            double low=across.Min(),widthCm=across.Max()-low;
                            double scale=Math.Min(1,rng.Next(600,801)/Math.Max(1,widthCm));
                            for(int k=0;k<pts.Length;k++)pts[k]+=axis*((low+widthCm/2-across[k])*(1-scale));
                            var normal=new Vector(-axis.Y,axis.X);
                            if(Vector.Multiply(normal,d-a)<0)normal=-normal;
                            if(j>0)normal=-normal;
                            var depth=pts.Select(p=>Vector.Multiply(p-origin,normal)).ToArray();
                            double front=depth.Min(),length=depth.Max()-front;
                            double depthScale=Math.Min(1,(1100+(i*137+n*71+j*53)%401)/Math.Max(1,length));
                            for(int k=0;k<pts.Length;k++)pts[k]+=normal*((front-depth[k])*(1-depthScale));
                        }
                    }
                    Add(pts,true,layer,green?55:rng.Next(1,center?5:3)*310);
                    if(compact&&layer=="Housing"&&!HasFootprintSample(Outline(result.Last(),false)))
                        result.RemoveAt(result.Count-1);
                }
            }
            if(result.Count>2000){Status("Over 2,000 features. Capture a smaller region.");return;}
        }
        if(result.Any(f=>!Valid(f))){Status("Incomplete terrain coverage. Try a smaller region.");return;}
        Bind(result);
        if(allowed!=null){
            foreach(var lot in result.Where(Lot)){
                var pattern=Links(lot).pattern;
                if(pattern==null)ZoneLot(lot);
                else {
                    var link=Links(lot);var district=UseAt(Mid(lot));
                    link.district=district?.id??LimitZone.id;
                    link.zoneUse=district?.meta??(lot.layer=="Market"?"Market":"Residential");
                    lot.meta=codec.Serialize(link);
                }
            }
            foreach(var road in result.Where(Road)){
                var m=Links(road);m.zoneUse="Network";road.meta=codec.Serialize(m);
            }
        }
        if(affordable+premium>0)foreach(var lot in result.Where(f=>f.layer=="Housing")){
            var link=Links(lot);
            var p=Mid(lot);
            double pick=Math.Abs(((long)Math.Round(p.X/10)*104729+(long)Math.Round(p.Y/10)*7919+seed)%100);
            link.housingTarget=pick<affordable?"Affordable":pick<affordable+premium?"Premium":"Standard";
            lot.meta=codec.Serialize(link);
        }
        try{
            proposalBed=Engineer(result.ToArray(),terrain);
        }catch(Conflict conflict){
            if(++attempts>100)throw;
            int before=forbidden.Count;
            foreach(int n in city){
                int xx=n%nx,yy=n/nx;
                var box=new Rect(node[xx,yy],node[xx+1,yy+1]);box.Union(node[xx+1,yy]);box.Union(node[xx,yy+1]);box.Inflate(550,550);
                if(box.Contains(conflict.pos))forbidden.Add(n);
            }
            if(forbidden.Count==before)throw;
            goto Retry;
        }
        RasterMap();
        proposal=result.ToArray();Btn("AcceptCity").IsEnabled=true;
        networkNodes=node;
        Label("CityStats").Text=city.Count+" blocks  /  "+roads+" roads\n"+(result.Count-roads)+" parcels\n"+forbidden.Count+" blocks excluded by limits";
        double capacity=PreviewPopulation(proposal);
        Label("CityStats").Text+=$"\nPopulation target {goal:N0} · capacity {capacity:N0} · shortfall {Math.Max(0,goal-capacity):N0}";
        Label("CityStats").Text+=DemandSummary(goal);
        if(allowed!=null)Label("CityStats").Text+="\n"+Math.Round(dx/100)+" × "+Math.Round(dy/100)+" m blocks\nR "+result.Count(f=>f.layer=="Market")+"   B "+result.Count(IsVilla);
        foreach(var f in proposal)layers[f.layer].IsChecked=true;
        UpdateInfo();board.InvalidateVisual();Status("Preview only. Apply city to create editable Unreal splines.");
    }
}
