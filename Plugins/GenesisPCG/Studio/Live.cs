using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Threading.Tasks;
using P=System.Windows.Point;
using V=System.Windows.Vector;
partial class Studio {
    class Patch {
        public Site bed;public Shape[] items;public string[] remove,selection;public string rev;public int blocks;
        public bool roadMove;
    }
    Patch stagedPlan;
    PlanDoc cachedDoc,reverseFrom;
    Network cached;
    string gradeAfter="";
    int ticket,reverseTicket,lastVertex=-1;
    bool Live=>El<CheckBox>("Live").IsChecked==true;
    bool AutoGrade=>El<CheckBox>("AutoGrade").IsChecked==true;
    void Report(string text){Label("RoadInfo").Text=text;Status(text);}
    void Discard(){
        ticket++;stagedPlan=null;ghost=null;roadMoveConflict=null;roadBeforeView=false;roadChecking=false;
        roadCutPreview=roadFillPreview=null;
        El<ContentControl>("RoadReviewSection").Content=null;
        Btn("ApplyEdit").IsEnabled=false;
        El<Border>("RoadMoveReview").Visibility=Visibility.Collapsed;
        board?.InvalidateVisual();model?.InvalidateVisual();
    }
    void ApplyStage(){
        var p=stagedPlan;
        if(p==null||p.rev!=planRev||pending!=""){Report("Preview expired or busy.");return;}
        Discard();
        Commit(p.items,p.remove,p.selection,automatic:true,bed:p.bed,
            action:p.roadMove?"Move street and update nearby lots":null,
            roadTerrain:p.roadMove&&p.bed!=null?Identity():null);
        gradeAfter="";
        Label("RoadInfo").Text=p.blocks+" blocks  /  "+p.items.Count(Lot)+" lots updated  /  "+p.remove.Length+" removed"; 
        if(AutoGrade&&p.bed==null&&doc.items.Any(f=>Road(f)&&f.curve))Label("RoadInfo").Text+=" · terrain unchanged (freehand curves)";
    }
    bool SameBlock(Block a,Block b)=>a.sides.Length==b.sides.Length&&a.sides.All(x=>b.sides.Any(y=>x.a==y.a&&x.b==y.b&&x.road.size==y.road.size&&Corridor(x.road)==Corridor(y.road)));
    // Propagate moved control vertices to all roads sharing the same junction.
    Dictionary<string,Shape> Connect(PlanDoc old,IEnumerable<Shape> edited){
        var changes=edited.ToDictionary(f=>f.id,f=>f.Copy());
        if(JoinEnabled)foreach(var n in changes.Values.Where(Road)){
            var prev=old.items.FirstOrDefault(x=>x.id==n.id);
            if(prev!=null&&Links(n).arcAngle==0)JoinEnds(n,old.items.Where(g=>!changes.ContainsKey(g.id)),prev);
        }
        if(detach082||Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))return changes;
        var moved=new Dictionary<P,P>();
        foreach(var f in old.items.Where(Road)){
            if(!changes.TryGetValue(f.id,out var n)||n.Count()!=f.Count())continue;
            for(int i=0;i<f.Count();i++)if((f.At(i)-n.At(i)).Length>.1){
                if((i==0||i==f.Count()-1)&&old.items.Any(h=>Road(h)&&h.id!=f.id&&Enumerable.Range(1,h.Count()-2).Any(j=>(h.At(j)-f.At(i)).Length<=1)))continue;
                moved[NodeKey(f.At(i))]=n.At(i);
            }
        }
        foreach(var f in old.items.Where(Road)){
            if(changes.ContainsKey(f.id))continue;
            for(int i=0;i<f.Count();i++){
                if(!moved.TryGetValue(NodeKey(f.At(i)),out P p))continue;
                if(f.locked)throw new Exception("A locked road shares this junction.");
                if(!changes.TryGetValue(f.id,out var n))changes[f.id]=n=f.Copy();
                Put(n,i,p);
            }
        }
        FollowBranches(old,changes);
        return changes;
    }
    void Put(Shape f,int i,P p){
        f.points[i*3]=p.X;f.points[i*3+1]=p.Y;
        if(ground!=null)f.points[i*3+2]=ground.Height(p);
    }
    bool Touch(Shape f,Edge e){
        for(int i=0;i<f.Count();i++){
            var a=f.At(i);var b=f.At((i+1)%f.Count());
            if(e.Distance(a)<Corridor(e.road)+5)return true;
            if((a+(b-a)*Project(a,b,e.a)-e.a).Length<Corridor(e.road)+5)return true;
            if(Cross(b-a,e.a-a)*Cross(b-a,e.b-a)<0&&Cross(e.b-e.a,a-e.a)*Cross(e.b-e.a,b-e.a)<0)return true;
        }
        return false;
    }
    async void Reflow(Shape[] edits,bool force=false,bool all=false,bool preview=false,PlanDoc external=null,bool roadMove=false){
        if(!connected||pending!=""){if(roadMove)Discard();Report("Wait for Unreal sync.");return;}
        var current=doc;var prior=external??current;
        var revision=planRev;int seq=++ticket;
        try{
            if(!force&&!edits.Any(Road)){foreach(var f in edits.Where(Lot))MarkManual(f);Commit(edits);return;}
            if(ground==null&&edits.Any(f=>Road(f)&&Links(f).engineered))throw new Exception("Capture terrain before editing graded roads.");
            if(edits.Any(f=>f.locked))throw new Exception("Unlock the road first.");
            if(edits.Any(f=>!Valid(f)))throw new Exception("Invalid road or outside capture.");
            var changes=Connect(prior,edits);
            if(changes.Values.Any(f=>!Valid(f)))throw new Exception("Moving this junction crosses another segment.");
            var selected=force||external!=null?current.selected:edits.Select(f=>f.id).ToArray();
            var liveSet=new HashSet<string>(changes.Keys);
            var next=current.items.Select(f=>changes.TryGetValue(f.id,out var n)?n:f).ToArray();
            var byId=current.items.ToDictionary(f=>f.id);
            foreach(var item in changes.Values.ToArray())if(byId.TryGetValue(item.id,out var cur)&&!Changed(item,cur)&&item.meta==cur.meta)changes.Remove(item.id);
            var oldNetwork=cachedDoc==prior?cached:null;
            var graphs=await Task.Run(()=>new[]{oldNetwork??new Network(prior.items),new Network(next)});
            if(seq!=ticket||revision!=planRev||pending!="")return;
            cachedDoc=prior;cached=graphs[0];
            var old=graphs[0];var net=graphs[1];
            BindJunctions(net,changes.Values.Where(Road));
            var focus=new HashSet<string>(selected);
            var fixedLots=current.items.Where(f=>f.closed&&(f.locked||!Lot(f)||Links(f).manual)).ToArray();
            var movedRoads=net.links.Where(x=>liveSet.Contains(x.road.id)).ToArray();
            foreach(var f in fixedLots)if(movedRoads.Any(x=>Touch(f,x)))throw new Conflict(Mid(f),"Protected area "+f.id.Substring(0,5)+" blocks this road");
            var removed=new HashSet<string>();var used=new HashSet<string>();
            int count=0;var style=Style();string city=next.Where(Road).Select(x=>Links(x).city).FirstOrDefault(x=>x!=null)??Identity();
            string district=next.Where(Road).Select(x=>Links(x).district).FirstOrDefault(x=>x!=null)??Identity();
            var matched=new HashSet<Block>();
            var candidates=new HashSet<Block>();
            foreach(var id in focus.Concat(liveSet)){
                if(net.dependents.TryGetValue(id,out var children))candidates.UnionWith(children);
                if(net.parent.TryGetValue(id,out var owner))candidates.Add(owner);
            }
            var prevIndex=old.blocks.ToLookup(b=>b.key);
            foreach(var b in net.blocks.Where(bl=>all||candidates.Contains(bl))){
                var previous=prevIndex[b.key].Where(o=>!matched.Contains(o)).OrderBy(o=>(o.bounds.TopLeft-b.bounds.TopLeft).LengthSquared).FirstOrDefault();
                if(previous!=null)matched.Add(previous);
                bool direct=b.sides.Any(x=>liveSet.Contains(x.road.id)||focus.Contains(x.road.id))||b.lots.Any(x=>focus.Contains(x.id));
                if(!all&&(!direct||!force&&previous!=null&&SameBlock(previous,b)))continue;
                if(b.sides.Any(e=>e.road.curve))throw new Exception("Convert curved boundaries to straight segments before rebuilding.");
                var original=previous?.lots??b.lots;
                if(original.Count==0&&!force)continue;
                if(original.Any(f=>changes.ContainsKey(f.id)))throw new Exception("Move roads separately from their lots.");
                var unlocked=original.Where(f=>!f.locked&&!used.Contains(f.id)).ToList();
                if(unlocked.Count==0&&original.Count!=0)continue;
                count++;
                var priorInfo=original.Select(Links).FirstOrDefault(m=>m.block!=null);
                string block=priorInfo?.block??Identity();
                if(original.Count>0){
                    var sourceOutline=previous==null?null:BoundaryForMapping(previous);
                    var targetOutline=BoundaryForMapping(b);
                    if(sourceOutline==null||sourceOutline.sides.Length!=targetOutline.sides.Length)throw new Exception("Cannot preserve this block after a topology change.");
                    Func<P,P> warp=SameBlock(sourceOutline,targetOutline)?new Func<P,P>(p=>p):Mapping(sourceOutline,targetOutline);
                    foreach(var src in unlocked){
                        if(Links(src).manual)continue;
                        var f=src.Copy();
                        for(int i=0;i<f.Count();i++)Put(f,i,warp(src.At(i)));
                        if(!Valid(f)||b.sides.Any(x=>Touch(f,x)))throw new Exception("Insufficient road clearance for "+f.id);
                        Attach(b,f,priorInfo?.city??city,priorInfo?.district??district,block,priorInfo?.style??style);
                        ZoneLot(f);used.Add(f.id);
                        if(Changed(src,f)||src.meta!=f.meta)changes[f.id]=f;
                    }
                    continue;
                }
                var obstacles=fixedLots.Where(x=>Outline(x,false).Bounds.IntersectsWith(b.bounds)).Select(x=>Outline(x,false)).ToArray();
                foreach(var pts in Parcels(b,false)){
                    var f=Create(pts,true,false);
                    f.layer="Housing";f.size=620;
                    if(ground==null)for(int i=0;i<f.Count();i++)f.points[3*i+2]=b.sides[0].road.points[2];
                    if(!Valid(f))throw new Exception("Capture terrain covering this block.");
                    if(obstacles.Any(g=>g.FillContainsWithDetail(Outline(f,false))!=IntersectionDetail.Empty))continue;
                    Attach(b,f,city,district,block,style);
                    ZoneLot(f);changes.Add(f.id,f);
                }
            }
            if(!force&&old.blocks.Count>0&&net.blocks.Count!=old.blocks.Count)
                throw new Exception("Changed block topology. Use smaller moves or rebuild the network explicitly.");
            foreach(var r in next.Where(r=>liveSet.Contains(r.id)&&Road(r)&&Links(r).arcAngle>0)){
                foreach(var house in current.items.Where(Building)){
                    var m=Links(house);
                    if(m.arcSide==0||m.entranceRoad!=r.id)continue;
                    if(house.locked||m.manual)throw new Exception("Protected arc house. Unlock or detach before changing the bend.");
                    changes[house.id]=ArcLot(r,house,m.arcSide,m.arcStart,m.arcEnd);
                }
                count++;
            }
            if(roadMove)MoveRoadFrontages(current,changes,old,net);
            if(!force&&count==0&&movedRoads.Length>0&&current.items.Any(f=>Lot(f)&&!changes.ContainsKey(f.id)&&movedRoads.Any(e=>Touch(f,e))))
                throw new Exception("No enclosed block for these lots. Connect roads first.");
            if(changes.Count==0&&removed.Count==0){Report("Already up to date.");return;}
            CheckConflicts(current.items,changes);
            Site bed=null;
            if(ground!=null&&liveSet.Count>0&&!changes.Values.Any(f=>Road(f)&&f.curve)){
                if(roadMove){
                    var terrain=Analyze();
                    var input=terrain.CopyForGrade();
                    var constraints=new Dictionary<P,double>(pins);
                    bool autoGrade=AutoGrade;
                    bed=await Task.Run(()=>GradeMovedRoads(current,changes,input,constraints,autoGrade));
                    if(seq!=ticket||revision!=planRev||pending!="")return;
                }else{
                    var whole=current.items.Where(f=>!changes.ContainsKey(f.id)).Concat(changes.Values).Where(f=>!f.locked&&!f.curve&&(Road(f)||Building(f)&&!Links(f).manual)).Select(f=>f.Copy()).ToArray();
                    var solved=Engineer(whole,Analyze());
                    foreach(var f in whole)if(!byId.TryGetValue(f.id,out var prev)||Changed(prev,f)||prev.meta!=f.meta)changes[f.id]=f;
                    if(AutoGrade&&!current.items.Any(f=>Road(f)&&f.curve))bed=solved;
                }
            }
            stagedPlan=new Patch{bed=bed,items=changes.Values.ToArray(),remove=removed.ToArray(),rev=revision,selection=selected,blocks=count,roadMove=roadMove};
            if(!preview&&(Live||external!=null)){ApplyStage();return;}
            Btn("ApplyEdit").IsEnabled=true;Report("Preview  /  "+count+" blocks  ·  "+removed.Count+" removed");board.InvalidateVisual();
            if(roadMove)ShowRoadMoveReview(count,changes.Values,null);
        }catch(Exception e){
            if(seq!=ticket||planRev!=revision||pending!="")return;
            Discard();
            // The editor already moved its spline. Roll back only that geometry if this revision is still current.
            if(external!=null&&edits.All(f=>!f.locked&&!f.curve)){
                var previous=external.items.ToDictionary(f=>f.id);
                if(edits.All(f=>previous.ContainsKey(f.id)&&!previous[f.id].locked&&!previous[f.id].curve)){
                    var restore=edits.Select(f=>{
                        var item=f.Copy();item.points=previous[f.id].points;item.size=previous[f.id].size;return item;
                    }).ToArray();
                    Commit(restore,null,doc.selected,automatic:true);
                    Report("Requested road rollback. "+e.Message);return;
                }
            }
            Report(e.Message);
            if(roadMove)ShowRoadMoveReview(0,edits,e);
        }
    }
    async void FromEditor(PlanDoc old){
        if(!Live||!El<Grid>("Plan").IsVisible)return;
        var lots=old.items.Where(Lot).ToDictionary(x=>x.id);
        var manual=doc.items.Where(f=>Lot(f)&&!f.locked&&lots.TryGetValue(f.id,out var beforeLot)&&Changed(beforeLot,f)&&!Links(f).manual).Select(f=>f.Copy()).ToArray();
        var ids=old.items.Where(Road).ToDictionary(x=>x.id);
        if(!doc.items.Any(f=>Road(f)&&ids.TryGetValue(f.id,out var prev)&&Changed(prev,f))){
            if(manual.Length>0&&pending==""){
                foreach(var f in manual)MarkManual(f);
                Commit(manual,null,doc.selected);
            }
            return;
        }
        if(manual.Length>0){Report("Mixed manual and road edit. Inspect lots before rebuilding.");return;}
        reverseFrom=reverseFrom??old;int n=++reverseTicket;
        await Task.Delay(550);
        if(n!=reverseTicket||reverseFrom==null)return;
        var original=reverseFrom;reverseFrom=null;
        if(!Live||pending!=""||original.map!=planMap)return;
        var map=original.items.Where(Road).ToDictionary(f=>f.id);
        var diff=doc.items.Where(f=>Road(f)&&map.TryGetValue(f.id,out var prior)&&Changed(prior,f)).ToArray();
        if(diff.Length>0)Reflow(diff,external:original);
    }
    void RoadTool(string op){
        var roads=Picked();
        if(roads.Length!=1||!Road(roads[0])||roads[0].locked){Report("Select one unlocked road.");return;}
        var f=(stagedPlan?.items.FirstOrDefault(t=>t.id==roads[0].id)??roads[0]).Copy();
        int n=f.Count();
        if(op=="Insert"||op=="Delete point"){
            int k=lastVertex>=0&&lastVertex<n?lastVertex:n/2;
            var pts=Enumerable.Range(0,n).Select(f.At).ToList();
            if(op=="Insert"){k=Math.Min(k,n-2);pts.Insert(k+1,pts[k]+(pts[k+1]-pts[k])*.5);}
            else{
                if(n<=2||k==0||k==n-1||doc.items.Where(r=>Road(r)&&r.id!=f.id).Any(r=>Enumerable.Range(0,r.Count()).Any(j=>NodeKey(r.At(j))==NodeKey(f.At(k))))){Report("Keep shared junctions and endpoints.");return;}
                pts.RemoveAt(k);
            }
            var next=Create(pts,false,false,f);next.id=f.id;f=next;
        }else{
            var old=f.Copy();f.curve=false;
            if(op=="Offset"){
                if(!double.TryParse(El<TextBox>("OffsetM").Text,out double m)||!(Math.Abs(m)<=100))return;
                var v=f.At(n-1)-f.At(0);v.Normalize();
                for(int i=0;i<n;i++)Put(f,i,f.At(i)+new V(-v.Y,v.X)*m*100);
            }else for(int i=1;i<n-1;i++){
                var p=old.At(i);var a=old.At(0);var b=old.At(n-1);
                if(op=="Straighten")p=a+(b-a)*Project(a,b,p);
                if(op=="Smooth")p+=((old.At(i-1)-p)+(old.At(i+1)-p))*.25;
                Put(f,i,p);
            }
        }
        Reflow(new[]{f});
    }
}

