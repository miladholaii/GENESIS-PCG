using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

partial class Studio {
    string historyTitle="Initial plan", nextHistoryTitle;
    PlanDoc HistorySnapshot(){
        return new PlanDoc{map=planMap,items=doc.items,selected=doc.selected,zones=zones,
                           historyLabel=historyTitle,terrainMoves=terrainMoves};
    }
    void AdvanceHistory(int distance,string label){
        var old=before;
        if(distance==0){
            back.Push(old);forward.Clear();
        }else{
            var from=distance<0?back:forward;
            var to=distance<0?forward:back;
            for(int i=0;i<Math.Abs(distance);i++){to.Push(old);old=from.Pop();}
        }
        historyTitle=label;
        if(back.Count>100){
            var keep=back.Take(100).Reverse().ToArray();
            back.Clear();foreach(var entry in keep)back.Push(entry);
        }
    }
    void RecordZoneEdit(){
        if(planRev==""||pending!="")return;
        before=HistorySnapshot();AdvanceHistory(0,"Edit districts");before=null;
    }
    void InitHistoryMenu(){
        var popup=El<System.Windows.Controls.Primitives.Popup>("HistoryPopup");
        var anchor=Btn("HistoryButton");
        var box=El<ListBox>("HistoryList");
        var go=Btn("RestoreStep");
        var reset=Btn("ResetAll");
        var prompt=Label("ResetPrompt");
        string revision="",map="";
        PlanDoc last=null,next=null;
        bool confirming=false;
        bool Ready()=>levelOpen?!levelBusy&&drag!="level":connected&&pending==""&&planRev!=""&&revision==planRev&&map==planMap
            &&last==back.FirstOrDefault()&&next==forward.FirstOrDefault();
        void Actions(bool confirm){
            confirming=confirm;
            prompt.Visibility=confirm?Visibility.Visible:Visibility.Collapsed;
            reset.Content=confirm?"Confirm reset":"Reset all";
            reset.Visibility=levelOpen?Visibility.Collapsed:Visibility.Visible;
            reset.IsEnabled=!levelOpen&&Ready()&&(doc.items.Length>0||zones.Length>0);
            go.Content=confirm?"Cancel":"Restore selected";
            go.IsEnabled=confirm||(Ready()&&box.SelectedItem is ListBoxItem row&&(int)row.Tag!=0);
            go.Background=Hue(go.IsEnabled&&!confirm?"#26614E":"#303B38");
        }
        void Entry(PlanDoc plan,int step){
            var label=(step==0?"• Current   ":"")+plan.historyLabel+"  ·  "+plan.items.Length+" items";
            box.Items.Add(new ListBoxItem{Tag=step,ToolTip=label,Padding=new Thickness(9,6,9,6),Margin=new Thickness(0),
                Content=new TextBlock{Text=label,TextTrimming=TextTrimming.CharacterEllipsis}});
        }
        anchor.Click+=(s,e)=>{
            if(popup.IsOpen){popup.IsOpen=false;return;}
            revision=planRev;map=planMap;last=back.FirstOrDefault();next=forward.FirstOrDefault();
            box.Items.Clear();
            Label("HistoryHeading").Text=levelOpen?"Level history":"Plan history";
            if(levelOpen){
                if(levelTimer.IsEnabled)Run(ReadLevel);
                for(int i=0;i<levels.Count;i++)box.Items.Add(new ListBoxItem{Tag=i-levelIndex,Margin=new Thickness(0),Padding=new Thickness(8,5,8,5),
                    Content=(i==levelIndex?"• Current   ":"")+levels[i].title});
                box.SelectedIndex=levelIndex;Actions(false);popup.IsOpen=true;return;
            }
            var past=back.ToArray();
            for(int i=past.Length-1;i>=0;i--)Entry(past[i],-i-1);
            Entry(HistorySnapshot(),0);
            int n=0;foreach(var future in forward)Entry(future,++n);
            box.SelectedIndex=past.Length;Actions(false);
            popup.IsOpen=true;
        };
        popup.Opened+=(s,e)=>{
            anchor.IsHitTestVisible=false;
            box.ScrollIntoView(box.SelectedItem);
            ((ListBoxItem)box.SelectedItem).Focus();
        };
        popup.Closed+=(s,e)=>{anchor.IsHitTestVisible=true;box.Items.Clear();last=next=null;};
        popup.Child.PreviewKeyDown+=(s,e)=>{
            if(e.Key==System.Windows.Input.Key.Escape){popup.IsOpen=false;e.Handled=true;anchor.Focus();}
        };
        window.Deactivated+=(s,e)=>popup.IsOpen=false;
        box.SelectionChanged+=(s,e)=>Actions(false);
        go.Click+=(s,e)=>{
            if(confirming){Actions(false);return;}
            if(!(box.SelectedItem is ListBoxItem row))return;
            int step=(int)row.Tag;
            bool valid=Ready();
            popup.IsOpen=false;
            if(valid)Run(()=>History(step));else Status("Reopen history to refresh the plan.");
        };
        reset.Click+=(s,e)=>{
            if(!Ready()){popup.IsOpen=false;Status("Reopen history to refresh the plan.");return;}
            if(!confirming){
                prompt.Text="Clear "+doc.items.Length+" items and "+zones.Length+" districts? Undo restores the plan.";
                Actions(true);return;
            }
            popup.IsOpen=false;Run(()=>ResetCity(false));
        };
    }
    void ResetCity(bool confirm=true){
        if(!connected||pending!=""||planRev==""){Status("Wait for Unreal before resetting.");return;}
        if(doc.items.Length==0&&zones.Length==0)return;
        if(confirm&&MessageBox.Show(window,
            "Clear "+doc.items.Length+" plan items and "+zones.Length+" districts in this level? Undo restores the plan.",
            "Reset city plan",MessageBoxButton.OKCancel,MessageBoxImage.Warning)!=MessageBoxResult.OK)return;
        Discard();ClearCity();
        Restore(new PlanDoc{map=planMap},0,"Reset city",true);
    }
}
