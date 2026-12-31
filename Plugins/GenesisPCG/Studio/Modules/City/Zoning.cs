using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using P=System.Windows.Point;
partial class Studio {
    // Planning overlays are not building actors. Coordinates use the same world cm as roads.
    static readonly string[] Uses={"Boundary","Market","Luxury","Housing","Park","Landmark","Exclude"};
    static readonly string[] ZoneNames={"A   City boundary","R   Market","B   Luxury homes","H   Residential","P   Park","L   Landmark","X   No build"};
    static readonly string[] ZoneColors={"#78CCFF","#FF805E","#FFCE66","#73E7BC","#ABDE60","#CE9EFF","#FF5489"};
    Shape[] zones=new Shape[0];
    Stack<Shape[]> zoneBack=new Stack<Shape[]>();
    Shape zoneDrag;
    int zonePoint;
    string zoneKind;
    Shape LimitZone=>zones.FirstOrDefault(z=>z.meta=="Boundary");
    static P[] Ring(Shape z)=>Enumerable.Range(0,z.Count()).Select(z.At).ToArray();
    static bool Covers(Shape z,P p)=>HitTest(Ring(z),p);
    Shape UseAt(P p)=>zones.LastOrDefault(z=>z.meta!="Boundary"&&z.meta!="Exclude"&&Covers(z,p));
    bool IsVilla(Shape f)=>f.layer=="Housing"&&f.meta!=null&&f.meta.Contains("\"zoneUse\":\"Luxury\"");
    string ZonePath=>AutoFile+".zones";
    Shape NewZone(string use,IEnumerable<P> pts){
        return new Shape{closed=true,layer="Exclude",meta=use,points=pts.SelectMany(p=>new[]{p.X,p.Y,0d}).ToArray()};
    }
    void ValidateZones(Shape[] set,bool extent){
        if(set==null||set.Length>64||set.Any(z=>z==null||!Valid(z)||!z.closed||z.curve||!Uses.Contains(z.meta)||z.Count()>256)||
           set.Select(z=>z.id).Distinct().Count()!=set.Length||set.Count(z=>z.meta=="Boundary")>1)throw new Exception("Check zone outline, duplicate points or crossings.");
        var border=set.FirstOrDefault(z=>z.meta=="Boundary");
        if(set.Length>0&&border==null)throw new Exception("Draw A first.");
        if(border==null)return;
        if(extent&&ground!=null&&Ring(border).Any(p=>!new Rect(ground.x,ground.y,ground.dx,ground.dy).Contains(p)))throw new Exception("Keep A inside the captured terrain.");
        var polygon=Outline(border,false);
        foreach(var z in set.Where(x=>x!=border)){
            if(!polygon.FillContains(Outline(z,false)))throw new Exception("Keep all districts inside A.");
        }
    }
    void ZoneList(){
        Tree(true);
        var box=El<ComboBox>("ZoneList");box.Items.Clear();
        foreach(var z in zones)box.Items.Add(ZoneNames[Array.IndexOf(Uses,z.meta)]+" · "+z.id.Substring(0,4));
        box.SelectedIndex=zones.Length-1;
        board.InvalidateVisual();
    }
    void SetZones(Shape[] set,bool remember=true){
        ValidateZones(set,true);
        if(remember){zoneBack.Push(zones);RecordZoneEdit();}
        ClearChecks();zones=set;zoneDrag=null;site=null;if(ground!=null)ground.site=null;
        Mode("Select");ClearCity();Discard();ZoneList();RefreshAnalysisView();
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(ZonePath));
            var tmp=ZonePath+".tmp";File.WriteAllText(tmp,codec.Serialize(zones));
            if(File.Exists(ZonePath))File.Replace(tmp,ZonePath,null);else File.Move(tmp,ZonePath);
        }catch(Exception ex){Report("Zones in memory only. "+ex.Message);}
    }
    void RestoreZones(){
        try{
            var path=ZonePath;
            if(!File.Exists(path)&&planMap=="/Game/Genesis/ZonedCity")path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ZonedCity.zones");
            if(!File.Exists(path))return;
            var set=codec.Deserialize<Shape[]>(File.ReadAllText(path));
            ValidateZones(set,false);zones=set;ZoneList();
        }catch(Exception ex){Report("Zone recovery: "+ex.Message);}
    }
    void BindZones(){
        var use=El<ComboBox>("ZoneUse");use.ItemsSource=ZoneNames;use.SelectedIndex=0;
        var list=El<ComboBox>("ZoneList");
        list.SelectionChanged+=(s,e)=>board.InvalidateVisual();
        void Act(Action a){try{a();}catch(Exception ex){Report(ex.Message);}}
        Btn("ZoneDraw").Click+=(s,e)=>Act(()=>{
            if(ground==null)throw new Exception("Capture terrain first.");
            zoneKind=Uses[use.SelectedIndex];
            if(zoneKind!="Boundary"&&LimitZone==null)throw new Exception("Draw A first.");
            ClearCity();HidePanel();Mode("Zone");Report("Click corners · right click to close · Esc cancels");
        });
        Btn("ZoneEdit").Click+=(s,e)=>Act(()=>{
            if(list.SelectedIndex<0||ground==null)throw new Exception("Capture terrain and choose an outline.");
            ClearCity();HidePanel();Mode("Adjust");board.InvalidateVisual();Report("Drag a white point · Esc finishes.");
        });
        Btn("ZoneDelete").Click+=(s,e)=>Act(()=>{
            int i=list.SelectedIndex;if(i<0)return;
            if(zones[i]==LimitZone&&zones.Length>1)throw new Exception("Remove inner zones first.");
            SetZones(zones.Where((z,k)=>k!=i).ToArray());
        });
        Btn("ZoneUndo").Click+=(s,e)=>Act(()=>{if(zoneBack.Count>0){SetZones(zoneBack.Peek(),false);zoneBack.Pop();}});
        Btn("ZoneDemo").Click+=(s,e)=>Act(()=>{
            if(ground==null)throw new Exception("Capture terrain first.");
            if(zones.Length!=0&&MessageBox.Show(window,"Replace current zones with A / R / B?","Zoning",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
            Shape Example(string kind,params double[] n)=>NewZone(kind,Enumerable.Range(0,n.Length/2).Select(i=>new P(ground.x+n[2*i]*ground.dx,ground.y+n[2*i+1]*ground.dy)));
            SetZones(new[]{
                Example("Boundary",.055,.43,.09,.26,.17,.18,.38,.22,.59,.22,.79,.27,.91,.39,.95,.62,.90,.76,.73,.71,.56,.74,.34,.86,.20,.82,.08,.70),
                Example("Market",.13,.46,.17,.33,.28,.30,.46,.36,.56,.46,.54,.56,.38,.61,.27,.68,.17,.61),
                Example("Luxury",.62,.35,.74,.36,.85,.44,.89,.58,.84,.66,.68,.63,.64,.56,.65,.47)});
        });
        var show=El<CheckBox>("ShowZones");show.Checked+=(s,e)=>board.InvalidateVisual();show.Unchecked+=(s,e)=>board.InvalidateVisual();
    }
    void FinishZone(){
        try{
            if(draft.Count>3&&(draft.Last()-draft[0]).Length*zoom<8)draft.RemoveAt(draft.Count-1);
            var z=NewZone(zoneKind,draft);
            SetZones(zones.Where(x=>zoneKind!="Boundary"||x!=LimitZone).Concat(new[]{z}).ToArray());
            if(zoneKind=="Boundary")El<ComboBox>("ZoneUse").SelectedIndex=1;
            Report("Zone saved · Preview city to generate");
        }catch(Exception ex){Report(ex.Message);}
    }
    void BeginZoneMove(P q){
        int i=El<ComboBox>("ZoneList").SelectedIndex;if(i<0)return;
        var z=zones[i];
        for(int j=0;j<z.Count();j++)if((Screen(z.At(j))-q).Length<=11){
            zoneDrag=z.Copy();zonePoint=j;drag="zone";board.CaptureMouse();break;
        }
    }
    void EndZoneMove(){
        int index=Array.FindIndex(zones,z=>z.id==zoneDrag.id);
        try{
            var next=zones.ToArray();next[index]=zoneDrag;SetZones(next);
            El<ComboBox>("ZoneList").SelectedIndex=index;Mode("Adjust");
        }catch(Exception ex){Report(ex.Message);}
        zoneDrag=null;
    }
    void DrawZones(DrawingContext dc){
        if(El<CheckBox>("ShowZones").IsChecked!=true&&mode!="Adjust"&&mode!="Zone")return;
        foreach(var item in zones){
            var z=zoneDrag?.id==item.id?zoneDrag:item;int k=Array.IndexOf(Uses,z.meta);
            var c=k==0?Colors.White:(Color)ColorConverter.ConvertFromString(ZoneColors[k]);var inkBrush=new SolidColorBrush(c);
            var g=Outline(z,true);c.A=(byte)(k==0?13:46);
            dc.DrawGeometry(new SolidColorBrush(c),new Pen(inkBrush,2){DashStyle=DashStyles.Dash},g);
            if(mode=="Adjust"&&Array.IndexOf(zones,item)==El<ComboBox>("ZoneList").SelectedIndex)
                foreach(var p in Ring(z))dc.DrawEllipse(Brushes.White,new Pen(inkBrush,2),Screen(p),5,5);
            var at=k==0?Screen(z.At(0))+new Vector(8,8):Screen(Mid(z))-new Vector(20,10);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(215,14,24,34)),null,new Rect(at,new Size(ZoneNames[k].Length*7+14,22)),4,4);
            TextAt(dc,ZoneNames[k],at+new Vector(6,3),inkBrush);
        }
    }
    void ZoneLot(Shape f){
        if(zones.Length==0||!Lot(f))return;
        var z=UseAt(Mid(f));var data=Links(f);
        data.zoneUse=z?.meta??"Residential";data.district=z?.id??LimitZone.id;
        if(z!=null){
            f.layer=z.meta=="Luxury"?"Housing":z.meta;
            if(z.meta=="Luxury")f.size=680;
            else if(z.meta=="Market")f.size=465;
            else if(z.meta=="Park")f.size=55;
            else if(z.meta=="Landmark")f.size=1240;
            else if(f.size<310)f.size=620;
        }else if(f.layer!="Park"){f.layer="Housing";if(f.size==465||f.size==680||f.size==1240)f.size=620;}
        f.meta=codec.Serialize(data);
    }
}
