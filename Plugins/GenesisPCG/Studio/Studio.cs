using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Globalization;
using System.Web.Script.Serialization;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class Studio {
    Window window;
    string folder="", session="", pid="", pending="", actorsText="", rev="", id="",changed="";
    readonly string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GenesisStudio");
    JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=8388608};
    D state, values;
    bool updating,connected,locked,paving;
    DateTime nextBeat, sent, due=DateTime.MaxValue;
    DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
    CancellationTokenSource cancellation;
    Advisor.Choice offer;
    static DateTime Now=>DateTime.UtcNow;
    T El<T>(string name) where T:class =>(T)window.FindName(name);
    Button Btn(string name)=>El<Button>(name);
    TextBlock Label(string name)=>El<TextBlock>(name);
    bool Auto=>Watch&&El<CheckBox>("Auto").IsChecked==true;
    string tuned="";
    bool Watch=>El<CheckBox>("Watch").IsChecked==true;
    string Goal=>El<RadioButton>("Speed").IsChecked==true?"Speed":El<RadioButton>("Detail").IsChecked==true?"Detail":"Balanced";
    ListBox List=>El<ListBox>("Actors");
    StackPanel Fields=>El<StackPanel>("Fields");
    void Status(string text){Label("Status").Text=text;}
    public Studio(string target){
        pid=target;
        using(var stream=typeof(Studio).Assembly.GetManifestResourceStream("Studio.xaml"))window=(Window)XamlReader.Load(stream);
        foreach(var name in new[]{"Wall","Paving","Lock","Generate","Preview","Bake","Path"}){
            string op=name.ToLowerInvariant();
            Btn(name).Click+=(s,e)=>Send(op);
        }
        List.SelectionChanged+=(s,e)=>{if(!updating&&List.SelectedItem is ListBoxItem item)Send("select",null,(string)item.Tag);};
        Btn("Review").Click+=(s,e)=>Review();
        Btn("Load").Click+=(s,e)=>StartLocalMonitor();
        Btn("Apply").Click+=(s,e)=>{if(offer?.Key!=null)Edit(offer.Key,offer.Value);};
        foreach(string name in new[]{"Detail","Speed","Balanced"})El<RadioButton>(name).Checked+=(s,e)=>Schedule();
        El<CheckBox>("Auto").Checked+=(s,e)=>{tuned="";El<CheckBox>("Watch").IsChecked=true;Schedule();};
        El<CheckBox>("Auto").Unchecked+=(s,e)=>{Label("Tuning").Text="";Schedule();};
        El<CheckBox>("Watch").Checked+=(s,e)=>Schedule();
        El<CheckBox>("Watch").Unchecked+=(s,e)=>{El<CheckBox>("Auto").IsChecked=false;Cancel();Label("Advice").Text="Automatic review paused.";};
        window.Closed+=(s,e)=>{timer.Stop();planReview?.Cancel();Cancel();};
        timer.Tick+=(s,e)=>Poll();
        Label("SkillStatus").Text="Skills  /  "+Advisor.SkillCount;
        Label("SkillStatus").ToolTip=Advisor.SkillList;
        InitPlanner();Offline();timer.Start();
    }
    bool startingMonitor;
    async void StartLocalMonitor(){
        if(startingMonitor||!connected)return;
        startingMonitor=true;
        Label("Model").Text="Starting Nemotron 4B…";
        try{
            var model=await Advisor.StartMonitor();
            if(!connected)return;
            Label("Model").Text=model==null?"Local rules only":"Nemotron 4B  /  "+model;
            if(Watch&&model!=null){
                if(El<Grid>("Plan").IsVisible)UpdateInfo();else Schedule();
            }
        }catch(Exception e){Label("Model").Text=e.Message;}
        finally{startingMonitor=false;}
    }
    void Buttons(){
        bool ready=connected&&pending=="", selected=ready&&id!="";
        El<Grid>("Plan").IsEnabled=ready;
        List.IsEnabled=ready;
        Btn("Wall").IsEnabled=Btn("Paving").IsEnabled=ready;
        Btn("Review").IsEnabled=Btn("Lock").IsEnabled=selected;
        Btn("Lock").Content=locked?"Unlock":"Lock";
        foreach(string n in new[]{"Generate","Preview","Path","Bake"})Btn(n).IsEnabled=selected&&!locked;
        Fields.IsEnabled=selected&&!locked;
        Btn("Apply").IsEnabled=selected&&!locked&&offer?.Key!=null;
    }
    void Offline(){
        ResetPlan();connected=false;rev="";id="";pending="";actorsText="";values=null;state=null;Cancel();
        updating=true;List.Items.Clear();Fields.Children.Clear();updating=false;
        Label("World").Text="Offline";Label("Title").Text="Waiting for Unreal Editor";
        Label("Report").Text="Open Tools → Genesis PCG Studio in the target project.";
        Label("Link").Text="○   Disconnected";Label("Count").Text="SURFACES";Label("Advice").Text="No active scene.";
        Status("Controls are available only while Unreal Editor is connected.");Buttons();
    }
    bool Find(){
        if(!Directory.Exists(root))return false;
        var dirs=Directory.GetDirectories(root).Where(d=>{
            string name=Path.GetFileName(d);
            if(pid!=""&&name!=pid||!int.TryParse(name,out int n)||!File.Exists(Path.Combine(d,"session")))return false;
            try{using(var p=Process.GetProcessById(n))return p.ProcessName.StartsWith("UnrealEditor",StringComparison.OrdinalIgnoreCase);}
            catch{return false;}
        }).ToArray();
        if(dirs.Length!=1){if(dirs.Length>1)Status("Several editors are running. Launch Studio from the desired project.");return false;}
        folder=dirs[0];session=File.ReadAllText(Path.Combine(folder,"session")).Trim();return session.Length==32;
    }
    string FileAt(string file)=>Path.Combine(folder,file);
    void Poll(){
        try{
            if(Now>=nextBeat){
                nextBeat=Now.AddSeconds(1);
                if(!Find()){if(connected)Offline();folder="";return;}
                File.WriteAllText(FileAt("client"),"0.7");
            }
            if(folder=="")return;
            string file=FileAt("state.json");
            if(!File.Exists(file)||Now-File.GetLastWriteTimeUtc(file)>TimeSpan.FromSeconds(pending==""?45:120)){if(connected)Offline();return;}
            var next=json.Deserialize<D>(File.ReadAllText(file));
            if((string)next["session"]!=session)return;
            bool first=!connected;
            connected=true;state=next;
            Label("World").Text=(string)state["world"];Label("Link").Text="●   "+state["project"]+"    /    Unreal Editor";
            if(first)Status("Connected. Choose a surface or add one.");
            if(first&&Watch)StartLocalMonitor();
            bool acknowledged=pending!=""&&(string)state["ack"]==pending;
            if(acknowledged){pending="";Status((string)state["result"]);}
            if(pending!=""){
                if((Now-sent).TotalSeconds<120){
                    if((Now-sent).TotalSeconds>4)Status("Unreal is processing the request. Waiting for confirmation…");
                    return;
                }
                restoreZonesPending=null;restoreToken=null;before=null;pending="";if(levelBusy)FinishLevelWrite("No confirmation. Check Unreal.");Status("No confirmation. Verify the surface in Unreal.");
            }
            PollPlan(acknowledged);
            if(acknowledged&&terrainWrite!=""&&terrainWrite==(string)state["ack"]){
                terrainWrite="";var note=(string)state["result"];Label("StrokeInfo").Text=note;
                if(levelToken!=""&&levelToken==(string)state["ack"])FinishLevelWrite(note);
                else if(note.StartsWith("Grade |")){CaptureBase();Label("StrokeInfo").Text=note+" · recapture before city generation";site=null;ClearCity();}
            }
            if(acknowledged&&gradeToken!=""&&gradeToken==(string)state["ack"]){
                gradeToken="";Label("RoadInfo").Text=(string)state["result"];
            }
            if(acknowledged&&gradeAfter!=""&&gradeAfter==(string)state["ack"]){
                gradeAfter="";
                if(((string)state["result"]).StartsWith("Plan synced"))Design(true,true);
            }
            updating=true;
            var actors=((System.Collections.IEnumerable)state["actors"]).Cast<object>().ToArray();
            string key=json.Serialize(actors);
            if(key!=actorsText){
                actorsText=key;List.Items.Clear();Label("Count").Text="SURFACES    /    "+actors.Length;
                foreach(D x in actors){
                    string text=((bool)x["paving"]?"▦   ":"▥   ")+(string)x["label"];
                    List.Items.Add(new ListBoxItem{Tag=x["id"],Content=new TextBlock{Text=text,TextTrimming=TextTrimming.CharacterEllipsis},ToolTip=text});
                }
            }
            string picked=(string)state["id"];
            bool different=picked!=id;
            List.SelectedItem=List.Items.Cast<ListBoxItem>().FirstOrDefault(x=>(string)x.Tag==picked);
            if(different||rev!=(string)state["rev"]||acknowledged||first){
                var old=values;
                id=picked;rev=(string)state["rev"];
                locked=id!=""&&(bool)state["locked"];paving=id!=""&&(bool)state["paving"];
                values=id==""?null:(D)state["values"];
                changed=old==null||different||values==null?"":String.Join(",",values.Keys.Where(k=>k!="Mask"&&!Equals(old[k],values[k])));
                if(different){tuned="";Label("Tuning").Text="";}
                if(changed==""&&!different&&id!=""&&(bool)state["spline"])changed="Spline";
                if(different)El<ScrollViewer>("Scroll").ScrollToHome();
                Fields.Children.Clear();
                Label("Title").Text=id==""?"Select a surface":(string)state["label"];
                if(id!="")Controls();
                Schedule();
            }
            Label("Report").Text=id==""?"Choose a surface from the list or select one in Unreal.":(locked?"LOCKED   /   ":"")+(string)state["report"];
            updating=false;
            Buttons();
            if(due<Now)Review();
        }catch(IOException){}catch(UnauthorizedAccessException){Offline();}catch(Exception e){Status(e.Message);
#if VERIFY
            File.AppendAllText("StudioVerify.log",e.ToString()+"\n");
#endif
        }
        finally{updating=false;}
    }
    void Edit(string key,object value){
        if(!updating&&!locked&&values!=null&&values.ContainsKey(key))Send("edit",new D{{key,value}});
    }
    void Send(string op,D patch=null,string select=null){
        if(!connected||pending!=""||updating)return;
        try{
            var token=Guid.NewGuid().ToString("N");
            var msg=new {session,token,op,id=select??id,rev,values=patch,planRev=planRev,map=planMap};
            var temp=FileAt("cmd-"+token+".tmp");
            File.WriteAllText(temp,json.Serialize(msg),new UTF8Encoding(false));
            File.Move(temp,FileAt("command.json"));
            sent=Now;pending=token;Cancel();Buttons();Status("Updating Unreal…");
        }catch(IOException){Status("Editor busy. Wait for synchronization.");}
    }
    void Cancel(){
        if(folder!="" && connected)try{File.Delete(FileAt("review.json"));}catch(IOException){}catch(UnauthorizedAccessException){}
        cancellation?.Cancel();cancellation=null;offer=null;due=DateTime.MaxValue;
        Label("Proposal").Text="";Label("Source").Text="LOCAL REVIEW";Btn("Apply").IsEnabled=false;
    }
    void Schedule(){
        Cancel();
        Label("Advice").Text=values==null?"Select a surface.":Watch?"Waiting for edits to settle…":"Automatic review paused.";
        if(Watch&&values!=null&&!El<Grid>("Plan").IsVisible)due=Now.AddSeconds(1.7);
    }
    async void Review(){
        Cancel();
        if(!connected||values==null||pending!=""||El<Grid>("Plan").IsVisible)return;
        cancellation=new CancellationTokenSource();
        var ct=cancellation.Token;
        Label("Advice").Text="Checking proportions and geometry cost…";
        var options=Advisor.Options(values,paving,Goal,(bool)state["spline"]);
        Advisor.Choice pick=options.FirstOrDefault()??new Advisor.Choice(null,0,"No changes suggested for this goal.");
        try{
            var model=await Advisor.Active(ct);
            if(ct.IsCancellationRequested)return;
            Label("Model").Text=model??"Start Nemotron 4B or use local rules";
            if(Auto&&!locked&&model!=null&&tuned!=id+Goal&&(paving||(bool)state["spline"])){
                string key=paving?"PreviewGrid":"PreviewMs";
                int target=paving?(Goal=="Speed"?64:Goal=="Detail"?160:96):(Goal=="Speed"?100:Goal=="Detail"?40:60);
                int alternate=paving?(Goal=="Speed"?80:Goal=="Detail"?144:112):(Goal=="Speed"?120:Goal=="Detail"?50:70);
                int current=Convert.ToInt32(values[key]);
                if(current!=target&&current!=alternate){
                    var candidates=new System.Collections.Generic.List<Advisor.Choice>{
                        new Advisor.Choice(key,target,paving?"Adjust preview grid while dragging":"Set live update interval in milliseconds"),
                        new Advisor.Choice(key,alternate,paving?"Alternative preview grid":"Alternative live interval in milliseconds")};
                    var choice=await Advisor.Consult(model,values,paving,Goal,candidates,changed,ct);
                    if(ct.IsCancellationRequested||!Auto||locked||pending!=""||!connected)return;
                    if(importButton?.Visibility==Visibility.Visible||Keyboard.FocusedElement is TextBox||Mouse.LeftButton==MouseButtonState.Pressed){Label("Advice").Text="Review paused during input. Finish editing to resume.";return;}
                    tuned=id+Goal;
                    Label("Tuning").Text=choice.Skill+"  /  "+model+"  /  "+key+"  "+current+" → "+choice.Value;
                    Send("technical",new D{{key,choice.Value}});return;
                }
            }
            if(model!=null&&options.Count>0)pick=await Advisor.Consult(model,values,paving,Goal,options,changed,ct);
        }catch(Exception){if(!ct.IsCancellationRequested)Label("Model").Text="LM Studio unavailable  ·  local rules";}
        if(ct.IsCancellationRequested)return;
        offer=pick;
        if(!string.IsNullOrEmpty(pick.Skill))Label("Model").Text=pick.Source;
        try{
            var feedback=new {session,id,rev,source=pick.Source,reason=pick.Reason,proposal=pick.Key==null?"":pick.Key+" → "+pick.Value.ToString("0.###")};
            File.WriteAllText(FileAt("review.json"),json.Serialize(feedback),new UTF8Encoding(false));
        }catch(IOException){}catch(UnauthorizedAccessException){}
        Label("Source").Text=pick.Key==null?pick.Source:"APPROVAL REQUIRED";Label("Advice").Text=pick.Reason;
        if(pick.Key!=null)Label("Proposal").Text=pick.Key+"    "+Convert.ToDouble(values[pick.Key]).ToString("0.###")+"  →  "+pick.Value.ToString("0.###");
        Buttons();
    }
    [STAThread] static void Main(string[] args){
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        string pid=args.FirstOrDefault(a=>int.TryParse(a,out _))??"";
        var app=new Application();
        var gui=new Studio(pid);
#if VERIFY
        if(args.Contains("--verify"))gui.window.Loaded+=(s,e)=>gui.Verify();
#endif
        app.Run(gui.window);
    }
}

