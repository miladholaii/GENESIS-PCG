using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Diagnostics;
using P=System.Windows.Point;
partial class Studio{
 void Guards081(){
    void Expect(bool b,string why){if(!b)throw new Exception(why);File.AppendAllText("guards081.log","PASS "+why+"\n");}
    bool Reject(PlanDoc d){try{ValidateDocument(d);return false;}catch{return true;}}
    File.WriteAllText("guards081.log","");
    planMap="/Game/Fixture081";planRev="A";connected=true;pending="";
    var h=new Shape{layer="Housing",closed=true,locked=true,points=new double[]{0,0,0,800,0,0,800,1000,0,0,1000,0}};
    doc=new PlanDoc{map=planMap,items=new[]{h},selected=new[]{h.id}};
    var file=Path.GetFullPath("fixture081.json");SavePlan(file);SavePlan(file);
    var restored=codec.Deserialize<PlanDoc>(File.ReadAllText(file));ValidateDocument(restored);
    Expect(restored.items.Single().id==h.id&&restored.items.Single().locked&&restored.selected.Single()==h.id,"snapshot roundtrip and atomic replace");
    var z=NewZone("Boundary",new[]{new P(-100,-100),new P(3000,-100),new P(3000,3000),new P(-100,3000)});
    restored.zones=new[]{z};
    restored.items[0].size=1200;
    Restore(restored,0);
    Expect(zones.Length==0&&pending==""&&restoreZonesPending==null&&doc.items.Single().size==400,"locked restore leaves zones and actor unchanged");
    restored.items[0].size=400;
    restored.map="/Game/Other";Restore(restored,0);
    Expect(zones.Length==0&&pending=="","different map rejected");
    restored.selected=new[]{"missing"};
    Expect(Reject(restored),"orphan selection rejected");
    restored.selected=new string[0];restored.items[0].meta="{bad";
    Expect(Reject(restored),"bad metadata rejected");
    var road=new Shape{layer="Street",points=new double[]{0,0,0,2000,0,900}};
    h.meta=codec.Serialize(new LinkData{roads=new[]{"missing"}});
    doc.items=new[]{h,road};InspectPlan();
    foreach(string tag in new[]{"Isolated","grade exceeds","Missing road"})Expect(findings.Any(a=>a.note.Contains(tag)),tag);
    ClearChecks();connected=false;
    File.WriteAllText("guardsOK","OK");
 }
 void Bench081(){
    void LogB(string s)=>File.AppendAllText("Bench081.log",s+Environment.NewLine);
    File.WriteAllText("Bench081.log","width_m height_m houses build_validate_index_ms query100_ms working_set_MB heap_MB cpu_ms hits\n");
    foreach(var row in new[]{new[]{250,250,100},new[]{1000,1000,1000},new[]{3000,2000,10000},new[]{5000,5000,50000},new[]{10000,10000,100000}}){
        var pr=Process.GetCurrentProcess();var cpu=pr.TotalProcessorTime;
        var sw=Stopwatch.StartNew();
        var index=new Tiles<Shape>();int cols=(int)Math.Ceiling(Math.Sqrt(row[2]*row[0]/(double)row[1]));
        var houses=new Shape[row[2]];
        for(int i=0;i<row[2];i++){
            double x=i%cols*row[0]*100d/cols,y=i/cols*row[1]*100d/Math.Ceiling(row[2]/(double)cols);
            var b=houses[i]=new Shape{id=StableId("81/"+i),layer="Housing",closed=true,points=new[]{x,y,0,x+750,y,0,x+750,y+1200,0,x,y+1200,0}};
            index.Add(new Rect(b.At(0),b.At(2)),b);
        }
        ValidateDocument(new PlanDoc{items=houses});
        long ms=sw.ElapsedMilliseconds;sw.Restart();int hits=0;
        for(int i=0;i<100;i++){
            var h=houses[i*row[2]/100];var r=new Rect(h.At(0),h.At(2));r.Inflate(3000,3000);
            var a=index.Query(r).Where(x=>r.Contains(x.At(0))).ToArray();
            if(!a.Contains(h))throw new Exception("Missing indexed house");
            hits+=a.Length;
        }
        var query=sw.Elapsed.TotalMilliseconds;pr.Refresh();
        LogB(string.Format("{0} {1} {2} {3} {4:F2} {5} {6} {7:F0} {8}",row[0],row[1],row[2],ms,query,pr.WorkingSet64/1048576,GC.GetTotalMemory(false)/1048576,(pr.TotalProcessorTime-cpu).TotalMilliseconds,hits));
        if(index.Query(new Rect(-10,-10,2000000,2000000)).Count()!=houses.Length)throw new Exception("oversize query");
    }
    var a1=new Shape{layer="Housing",closed=true,points=new double[]{0,0,0,800,0,0,800,1000,0,0,1000,0}};
    var a2=a1.Copy();a2.id=Identity();for(int i=0;i<4;i++)a2.points[3*i]+=400;
    doc=new PlanDoc{items=new[]{a1,a2}};
    InspectPlan();
    if(!findings.Any(x=>x.note.Contains("Overlap"))||!findings.Any(x=>x.note.Contains("access")))throw new Exception("audit miss");
    VisitCheck(0);if(focusIssue!=0)throw new Exception("navigation");
    ClearChecks();
    for(int i=0;i<4;i++)a2.points[3*i]+=400;
    InspectPlan();if(findings.Any(x=>x.note.Contains("Overlap")))throw new Exception("party wall");
    ClearChecks();LogB("PASS overlap, access, focus, shared edge, oversize queries. Embedded guides "+Advisor.SkillCount);
 }
}