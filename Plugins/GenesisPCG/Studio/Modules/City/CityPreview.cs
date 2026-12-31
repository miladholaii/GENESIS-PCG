using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using P=System.Windows.Point;

partial class Studio {
    readonly Dictionary<(int col,int row),P> networkEdits=new Dictionary<(int,int),P>();
    P[,] networkNodes;
    string networkGridKey;
    (int col,int row)? movingNetworkNode;
    Shape[] afterNetwork=Array.Empty<Shape>();
    string afterNetworkToken;

    void OpenCityPreview(){
        CloseContext();HidePanel();
        var body=ContextBody("City preview · network and capacity");
        var grid=new UniformGrid{Columns=3};body.Children.Add(grid);
        StackPanel Column(){var p=new StackPanel{Margin=new Thickness(5)};grid.Children.Add(p);return p;}
        void ButtonAt(Panel parent,string label,Action action){
            var button=new Button{Content=label,Padding=new Thickness(8,3,8,3)};
            button.Click+=(s,e)=>Run(action);parent.Children.Add(button);
        }
        void Field(Panel parent,string key,string title){
            var row=new DockPanel{Margin=new Thickness(0,1,7,1)};
            row.Children.Add(new TextBlock{Text=title,Width=125,VerticalAlignment=VerticalAlignment.Center});
            var input=new TextBox{Padding=new Thickness(4,2,4,2)};
            input.SetBinding(TextBox.TextProperty,new Binding("Text"){Source=El<TextBox>(key),Mode=BindingMode.TwoWay,
                UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged});
            row.Children.Add(input);parent.Children.Add(row);
        }
        void Toggle(Panel parent,string key,string title){
            var box=new CheckBox{Content=title,Margin=new Thickness(0,2,0,2)};
            box.SetBinding(CheckBox.IsCheckedProperty,new Binding("IsChecked"){Source=El<CheckBox>(key),Mode=BindingMode.TwoWay});
            parent.Children.Add(box);
        }
        var network=Column();
        Field(network,"MainAxes","Main routes");
        Field(network,"LocalDensity","Local density %");
        Field(network,"Connectivity","Connectivity %");
        Field(network,"Curvature","Curvature %");
        ButtonAt(network,"Move a junction",()=>{
            if(networkNodes==null||proposalBed==null)throw new InvalidOperationException("Refresh the network preview first.");
            movingNetworkNode=null;Mode("CityNode");board.Focus();Status("Click a preview junction, then click its new location.");
        });
        var city=Column();
        Field(city,"PopulationGoal","Population target");
        Field(city,"HouseholdSize","People per home");
        Field(city,"HousingOccupancy","Occupied homes %");
        Field(city,"TargetDensity","People per hectare");
        Toggle(city,"GrowthByPopulation","Size by population");
        Toggle(city,"ShowDensity","Heat map");
        var light=Column();
        Field(light,"NorthAngle","North ° clockwise");
        Field(light,"SunLatitude","Latitude °");
        Field(light,"SunDay","Day of year");
        Field(light,"SolarHour","Local solar hour");
        Toggle(light,"ShowSun","Shadow preview");
        var footer=new WrapPanel();body.Children.Add(footer);
        ButtonAt(footer,"Refresh preview",Generate);
        ButtonAt(footer,"Accept network",AcceptNetwork);
        ButtonAt(footer,"Build preview city",BuildAfterNetwork);
        ButtonAt(footer,"District demand",OpenDistrictDemand);
        var stats=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(3)};
        stats.SetBinding(TextBlock.TextProperty,new Binding("Text"){Source=Label("CityStats")});
        body.Children.Add(stats);
        RoadSettingsDock.Tag="CityNetwork";
        El<CheckBox>("GhostNetwork").IsChecked=true;ShowContext();board.InvalidateVisual();
    }

    void OpenDistrictDemand(){
        var body=ContextBody("District demand");
        var fields=new UniformGrid{Columns=2};body.Children.Add(fields);
        void Field(string key,string title){
            var row=new DockPanel{Margin=new Thickness(4)};
            row.Children.Add(new TextBlock{Text=title,Width=180,VerticalAlignment=VerticalAlignment.Center});
            var input=new TextBox{Padding=new Thickness(4,2,4,2)};
            input.SetBinding(TextBox.TextProperty,new Binding("Text"){Source=El<TextBox>(key),Mode=BindingMode.TwoWay,
                UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged});
            row.Children.Add(input);fields.Children.Add(row);
        }
        Field("MarketDemand","Market intensity %");
        Field("ShelterDemand","People needing shelter %");
        Field("AffordableHousing","Affordable housing %");
        Field("PremiumHousing","Premium housing %");
        Field("WorkerMix","Worker weight");
        Field("OfficeMix","Office / service weight");
        Field("MerchantMix","Merchant weight");
        Field("MilitaryMix","Military weight");
        var button=new Button{Content="Return to city preview",Padding=new Thickness(8,3,8,3),HorizontalAlignment=HorizontalAlignment.Left};
        button.Click+=(s,e)=>Run(()=>{OpenCityPreview();Generate();});body.Children.Add(button);
        ShowContext();
    }

    string DemandSummary(double population){
        var weights=new[]{"WorkerMix","OfficeMix","MerchantMix","MilitaryMix"}.Select(key=>Setting(key,0,100)).ToArray();
        double sum=weights.Sum();
        if(sum<=0)return "";
        var people=weights.Select(w=>population*w/sum).ToArray();
        return $"\nScenario mix · workers {people[0]:N0} · office/service {people[1]:N0} · merchants {people[2]:N0} · military {people[3]:N0}"+
            $" · shelter target {population*Setting("ShelterDemand",0,100)/100:N0}";
    }

    void CloseCityPreview(){
        if(!Equals(RoadSettingsDock.Tag,"CityNetwork"))return;
        RoadSettingsDock.Tag=null;movingNetworkNode=null;
        if(mode=="CityNode")Mode("Select");
    }

    void EditNetworkNode(P point){
        if(networkNodes==null||proposalBed==null)return;
        if(!movingNetworkNode.HasValue){
            double best=12/zoom;
            for(int y=1;y<networkNodes.GetLength(1)-1;y++)for(int x=1;x<networkNodes.GetLength(0)-1;x++){
                double gap=(networkNodes[x,y]-point).Length;
                if(gap<best){best=gap;movingNetworkNode=(x,y);}
            }
            Status(movingNetworkNode.HasValue?"Click the new position.":"Choose a junction inside the grid.");
            return;
        }
        var key=movingNetworkNode.Value;
        double limit=new[]{
            (networkNodes[key.col+1,key.row]-networkNodes[key.col,key.row]).Length,
            (networkNodes[key.col,key.row+1]-networkNodes[key.col,key.row]).Length}.Min()*.3;
        int sample=site?.Index(point)??-1;
        if((networkNodes[key.col,key.row]-point).Length>limit||sample<0||site.mask[sample]!=0){
            Status("Keep the edited junction near its original block and outside protected terrain.");return;
        }
        networkEdits[key]=point;movingNetworkNode=null;Generate();
    }

    void AcceptNetwork(){
        var routes=proposal.Where(Road).Select(f=>f.Copy()).ToArray();
        if(routes.Length==0||pending!=""){Status("Refresh the network preview first.");return;}
        foreach(var route in routes){
            var data=Links(route);data.engineered=false;data.manual=true;data.source="Manual";
            route.meta=codec.Serialize(data);
        }
        Commit(routes,select:Array.Empty<string>(),action:"Accept preview street network");
        if(pending!=""){
            afterNetwork=proposal.Where(Lot).Select(f=>f.Copy()).ToArray();
            afterNetworkToken=pending;
        }
    }

    void BuildAfterNetwork(){
        if(proposalBed!=null){Fire("AcceptCity");return;}
        if(afterNetwork.Length==0){Status("Refresh the city preview or accept its street network first.");return;}
        if(pending!="")return;
        var existing=doc.items.Where(Lot).Select(f=>Outline(f,false)).ToArray();
        var available=afterNetwork.Where(f=>{
            var g=Outline(f,false);return !existing.Any(other=>g.Bounds.IntersectsWith(other.Bounds)&&
                g.FillContainsWithDetail(other)!=IntersectionDetail.Empty);
        }).ToArray();
        if(available.Length==0){Status("No unoccupied building sites remain.");return;}
        Commit(available,select:Array.Empty<string>(),action:"Build sites for accepted street network");
        if(pending!=""){afterNetwork=Array.Empty<Shape>();afterNetworkToken=null;}
    }

    double PreviewPopulation(Shape[] figures){
        double residents=Setting("HouseholdSize",1,15),occupied=Setting("HousingOccupancy",0,100)/100;
        return figures.Where(f=>f.layer=="Housing").Sum(f=>
            Math.Max(1,Math.Floor(Outline(f,false).GetArea()/10000*f.size/310/85))*residents*occupied);
    }

    static Vector SolarShadow(double latitude,double day,double hour,double north){
        double rad=Math.PI/180,phi=latitude*rad,dec=23.44*rad*Math.Sin(2*Math.PI*(284+day)/365),h=(hour-12)*15*rad;
        double east=-Math.Cos(dec)*Math.Sin(h),up=Math.Sin(phi)*Math.Sin(dec)+Math.Cos(phi)*Math.Cos(dec)*Math.Cos(h);
        double northward=Math.Cos(phi)*Math.Sin(dec)-Math.Sin(phi)*Math.Cos(dec)*Math.Cos(h),a=north*rad;
        if(up<.03)return new Vector();
        return new Vector(-(east*Math.Cos(a)+northward*Math.Sin(a))/up,
            -(east*Math.Sin(a)-northward*Math.Cos(a))/up);
    }

    void PaintCityPreview(DrawingContext dc){
        if(proposalBed==null||proposal.Length==0)return;
        if(El<CheckBox>("ShowDensity").IsChecked==true){
            foreach(var group in proposal.Where(f=>f.layer=="Housing").GroupBy(f=>{
                var p=Mid(f);return (x:Math.Floor(p.X/6400),y:Math.Floor(p.Y/6400));
            })){
                var min=Screen(new P(group.Key.x*6400,group.Key.y*6400));
                byte alpha=(byte)Math.Min(150,25+group.Count()*10);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(alpha,244,131,75)),null,new Rect(min,new Size(6400*zoom,6400*zoom)));
            }
        }
        if(El<CheckBox>("ShowSun").IsChecked!=true)return;
        double Number(string key,double fallback)=>double.TryParse(El<TextBox>(key).Text,out double value)&&!double.IsNaN(value)&&!double.IsInfinity(value)?value:fallback;
        var shadow=SolarShadow(Math.Max(-90,Math.Min(90,Number("SunLatitude",35))),Math.Max(1,Math.Min(366,Number("SunDay",172))),
            Math.Max(0,Math.Min(24,Number("SolarHour",15))),Number("NorthAngle",0));
        if(shadow.Length<.001)return;
        var ink=Hue("#544C395A");
        foreach(var f in proposal.Where(Building)){
            var ring=Ring(f).Select(Screen).ToArray();
            var delta=shadow*Math.Min(3000,f.size)*zoom;
            dc.DrawGeometry(ink,null,AreaOf(ring.Select(p=>p+delta).ToArray()));
        }
    }
}
