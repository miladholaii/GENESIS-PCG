using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Threading.Tasks;
using P=System.Windows.Point;
partial class Studio{
 async Task RoadTest(){
  void Log(string msg)=>File.AppendAllText("Road082.log",msg+"\n");
  void Check(bool yes,string msg){if(!yes)throw new Exception(msg+" / "+Label("Status").Text);Log("PASS "+msg);}
  async Task Sync(){await Wait(()=>pending=="",20);await Task.Delay(350);}
  async Task Updated(string old){await Wait(()=>pending==""&&planRev!=old,12);await Task.Delay(300);}
  async Task Review(string old){
   await Wait(()=>stagedPlan?.roadMove==true,12);
   Check(old==planRev&&pending=="","street move staged without changing Unreal");
   Fire("AcceptRoadMove");await Updated(old);
  }
  try{
   window.ShowInTaskbar=false;window.Left=-5000;window.Top=0;El<CheckBox>("Watch").IsChecked=false;
   await Wait(()=>connected&&planRev!=""&&File.Exists("roadsReady"),60);
   Fire("CityMode");Workspace("Roads");await Task.Delay(400);
   var p=new P(-4900,-4400);
   var t=Template082(p,0,1,90);
   var x=Template082(new P(4400,-4400),1,0,90);
   var y=Template082(new P(-4900,3900),2,2,90);
   var b=Template082(new P(1800,2300),3,1,90);
   var c=Template082(new P(6300,2300),3,2,70);
   foreach(int k in Enumerable.Range(0,4))foreach(int m in Enumerable.Range(0,6)){
       var fixture=Template082(p,k,m,70);
       if(Describe(new Network(fixture)).Single().arms!=new[]{3,4,3,2}[k])throw new Exception("fixture");
   }
   Log("PASS 24 junction variants");
   Commit(t.Concat(x).Concat(y).Concat(b).Concat(c),null,new string[0]);await Sync();FitMap();
   Check(doc.items.Length==11,"11 roads");
   RoadNode T()=>nodes082.Single(n=>n.roads.Contains(t[1].id));
   Shape Branch()=>doc.items.Single(f=>f.id==t[1].id);
   Check(nodes082.Count==5&&T().arms==3&&nodes082.Count(n=>n.kind=="Cross")==1&&nodes082.Count(n=>n.kind=="Elbow")==2,"T/X/Y/70/90");
   string id=T().id;
   Press(Screen(p),MouseButton.Left,false);await Sync();Check(Picked().Length==2,"junction selection");
   SelectPlan(new[]{t[1].id});await Sync();
   string rev0=planRev;
   var q=Screen(p+new Vector(600,-900));Press(Screen(p),MouseButton.Left,false);Move(q);Check(guide.HasValue,"green host projection");Release(q);await Review(rev0);
   Check(T().id==id&&T().arms==3&&Math.Abs(Branch().At(0).Y-p.Y)<1,"slide retained T id");
   rev0=planRev;Press(Screen(Branch().At(0)),MouseButton.Left,false);detach082=true;
   var detachPoint=Screen(p+new Vector(600,1200));Move(detachPoint);Release(detachPoint);await Review(rev0);
   Check(!nodes082.Any(n=>n.roads.Contains(t[1].id)),"detached");
   rev0=planRev;
   var start=Screen(Branch().At(0));q=Screen(p+new Vector(0,-300));
   Press(start,MouseButton.Left,false);Move(q);Release(q);await Review(rev0);
   Check(T().arms==3&&T().id==id,"overshoot 3 m reconnected as T");
   El<ComboBox>("Pivot082").SelectedIndex=1;El<TextBox>("Degrees082").Text="30";
   rev0=planRev;Fire("Rotate082");await Updated(rev0);
   Check(T().arms==3&&Math.Abs(Branch().At(1).X-p.X+1500)<2,"rotate 30 degrees around start");
   History(-1);await Sync();Check(T().arms==3,"undo rotation");
   SelectPlan(new[]{t[1].id});await Sync();
   El<ComboBox>("Snap082").SelectedIndex=2;
   var pivot=Screen(Branch().At(0));rev0=planRev;
   Press(pivot-new Vector(0,68),MouseButton.Left,false);
   var end=pivot+new Vector(-34,-58.89);Move(end);Release(end);await Review(rev0);
   Check(T().arms==3&&Math.Abs(Branch().At(1).X-p.X-1500)<2,"drag handle -30");
   History(-1);await Sync();
   var host=doc.items.Single(z=>z.id==t[0].id).Copy();rev0=planRev;
   for(int j=0;j<2;j++)Put(host,j,host.At(j)+new Vector(0,400));
   Reflow(new[]{host});await Updated(rev0);
   Check(Math.Abs(Branch().At(0).Y-p.Y-400)<1&&T().arms==3,"branch follows host");
   History(-1);await Sync();
   Check(rounded082.Count==4&&Guides082().Count(g=>g.forward.Length>4)==4,"rounded paths + lane guides");
   SelectPlan(new[]{b[0].id,b[1].id});await Sync();El<TextBox>("Radius082").Text="5";rev0=planRev;Fire("ApplyRadius082");await Updated(rev0);
   Check(Picked().All(f=>Links(f).bendRadius==500),"radius edit");
   var originalSections=Picked().ToDictionary(f=>f.id,f=>SectionOf(f));
   El<TextBox>("BatchRoadWidth").Text="";El<TextBox>("BatchRoadRight").Text="";
   El<TextBox>("BatchRoadLeft").Text=2.45.ToString();
   rev0=planRev;Fire("ApplyRoadBatch");await Review(rev0);
   Check(Picked().All(f=>SectionOf(f).left==2.45&&SectionOf(f).right==originalSections[f.id].right
       &&SectionOf(f).width==originalSections[f.id].width),"batch changes only left sidewalks");
   var preset=SectionOf(Picked()[0]);SaveRoadPreset("Road test section",preset);
   Check(CustomRoadSections()["Road test section"].left==2.45,"custom road section saved and reloaded");
   SelectPlan(new string[0]);await Sync();FitMap();await Task.Delay(400);Capture("RoadStudio082");
   File.WriteAllText("roadsRender","");await Wait(()=>File.Exists("roadsRendered"),60);
   Check(File.Exists("Junctions082.png"),"rendered");File.WriteAllText("roadsDone","OK");
  }catch(Exception e){Log(e.ToString());}
  Application.Current.Shutdown();
 }
}
