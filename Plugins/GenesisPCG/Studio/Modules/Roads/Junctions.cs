using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using P=System.Windows.Point;
using V=System.Windows.Vector;

partial class Studio {
    bool detach082;
    bool JoinEnabled=>!detach082&&El<CheckBox>("Junctions").IsChecked==true&&El<CheckBox>("Snap").IsChecked==true&&!Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
    // Match the Bezier used by the plan canvas, and keep a segment parameter for T connections.
    static P OnSpan(Shape f,int i,double t){
        P a=f.At(i),b=f.At(i+1);
        if(!f.curve)return a+(b-a)*t;
        double u=1-t;
        var handles=HandleData(f);
        return a+(b-a)*(t*t*(3-2*t))+Tangent(f,i,handles)*(t*u*u)-Tangent(f,i+1,handles)*(t*t*u);
    }
    static int SpanSamples(Shape f,int i)=>f.curve?Math.Max(12,Math.Min(512,(int)Math.Ceiling((f.At(i+1)-f.At(i)).Length/50))):1;
    static double NearestSpan(Shape f,int i,P p,out P q){
        int n=SpanSamples(f,i);
        double best=double.MaxValue,param=0;q=f.At(i);
        var a=q;
        for(int j=1;j<=n;j++){
            var b=OnSpan(f,i,(double)j/n);double t=Project(a,b,p);
            var hit=a+(b-a)*t;double d=(hit-p).LengthSquared;
            if(d<best){best=d;param=(j-1+t)/n;q=hit;}
            a=b;
        }
        return param;
    }
    P JoinEnd(P p,P inside,IEnumerable<Shape> roads){
        var result=p;double best=double.MaxValue;
        V dir=p-inside;if(dir.Length<1)return p;dir.Normalize();
        foreach(var f in roads){
            double radius=Corridor(f)+100;
            for(int i=0;i<f.Count()-1;i++){
                var box=new Rect(f.At(i),f.At(i+1));box.Inflate(radius,radius);
                if(!f.curve&&!box.Contains(p))continue;
                NearestSpan(f,i,p,out P hit);
                var v=hit-p;double d=v.Length;
                if(d<.1)return p;
                if(d>radius||d>=best)continue;
                // Do not swallow parallel alleys or shorten a deliberate crossing.
                if(d>100&&V.Multiply(dir,v)<d*.4){
                    var tangent=f.At(i+1)-f.At(i);tangent.Normalize();
                    if(d>f.size*.5+50||Math.Abs(Cross(dir,tangent))<.32)continue;
                }
                if((hit-inside).Length<100)continue;
                best=d;result=hit;
            }
        }
        return result;
    }
    bool JoinEnds(Shape f,IEnumerable<Shape> targets,Shape previous=null){
        var roads=targets.Where(g=>Road(g)&&g.id!=f.id).ToArray();
        bool changed=false;
        foreach(int i in new[]{0,f.Count()-1}){
            if(previous!=null&&previous.Count()==f.Count()&&(previous.At(i)-f.At(i)).Length<.1)continue;
            P p=f.At(i),q=JoinEnd(p,f.At(i==0?1:i-1),roads);
            if((q-p).Length<.1)continue;
            Put(f,i,q);changed=true;
        }
        return changed;
    }
    void RepairEnds(){
        try{
            var selected=Picked().Where(Road).ToArray();
            if(selected.Length==0){Report("Select the roads to reconnect.");return;}
            var updates=new Dictionary<string,Shape>();
            foreach(var f in selected.Where(g=>!g.locked).OrderBy(g=>g.id)){
                var copy=f.Copy();
                if(JoinEnds(copy,doc.items.Select(g=>updates.TryGetValue(g.id,out var r)?r:g))){
                    if(Links(f).arcAngle>0)Bend(copy,copy.At(0),copy.At(copy.Count()-1),copy.Count()-1);
                    updates.Add(copy.id,copy);
                }
            }
            if(updates.Count==0){Report("No gaps within one metre of a nearby road corridor.");return;}
            Reflow(updates.Values.ToArray());
        }catch(Exception ex){Report(ex.Message);}
    }
    // A branch can meet a host between its control vertices.
    void FollowBranches(PlanDoc old,Dictionary<string,Shape> changes){
        var hosts=old.items.Where(g=>Road(g)&&changes.ContainsKey(g.id)&&changes[g.id].Count()==g.Count()&&Changed(g,changes[g.id])).ToArray();
        foreach(var f in old.items.Where(g=>Road(g)&&!changes.ContainsKey(g.id))){
            foreach(int k in new[]{0,f.Count()-1}){
                foreach(var h in hosts)for(int i=0;i<h.Count()-1;i++){
                    var t=NearestSpan(h,i,f.At(k),out var hit);
                    if(t<=0||t>=1||(hit-f.At(k)).Length>1)continue;
                    var dest=OnSpan(changes[h.id],i,t);
                    if((dest-f.At(k)).Length<.1)continue;
                    if(f.locked)throw new Exception("A locked branch shares this junction.");
                    if(!changes.TryGetValue(f.id,out var copy))changes[f.id]=copy=f.Copy();
                    Put(copy,k,dest);
                }
            }
        }
    }
}