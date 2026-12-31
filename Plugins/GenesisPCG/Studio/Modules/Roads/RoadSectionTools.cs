using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

partial class Studio {
    string batchSelection;
    string RoadPresetFile {
        get {
#if VERIFY
            var test=Environment.GetEnvironmentVariable("GENESIS_TEST_RUN");
            if(!string.IsNullOrEmpty(test))return Path.Combine(test,"RoadSections.json");
#endif
            string workspace=state!=null&&state.TryGetValue("workspace",out var value)?value as string:null;
            return string.IsNullOrEmpty(workspace)?Path.Combine(root,"RoadSections.json"):
                Path.Combine(root,"Plans",workspace,"RoadSections.json");
        }
    }

    RoadSection SectionOf(Shape road){
        var link=Links(road);
        if(link.section!=null)return link.section;
        var section=new RoadSection{width=road.size/100};
        section.left=link.sectionVersion>0?link.walkL/100:road.layer=="Alley"?2:3.25;
        section.right=link.sectionVersion>0?link.walkR/100:section.left;
        return section;
    }

    void UpdateRoadBatch(){
        var roads=Picked();
        bool show=page=="Roads"&&!worldPage&&roads.Length>0&&roads.All(Road);
        El<StackPanel>("RoadBatchPanel").Visibility=show?Visibility.Visible:Visibility.Collapsed;
        El<StackPanel>("GenericDimensions").Visibility=show?Visibility.Collapsed:Visibility.Visible;
        if(!show){batchSelection=null;return;}
        var key=planRev+"|"+string.Join(",",doc.selected);
        if(batchSelection==key)return;
        batchSelection=key;
        var sections=roads.Select(SectionOf).ToArray();
        void Set(string field,Func<RoadSection,double> read){
            var values=sections.Select(read).Distinct().ToArray();
            var box=El<TextBox>(field);
            box.Text=values.Length==1?values[0].ToString("0.##"):"";
            box.ToolTip=values.Length==1?"Metres. Clear to keep current values.":"Mixed values. Leave blank to keep each road's current value.";
        }
        Set("BatchRoadWidth",s=>s.width);Set("BatchRoadLeft",s=>s.left);Set("BatchRoadRight",s=>s.right);
        Btn("ApplyRoadBatch").IsEnabled=roads.All(f=>!f.locked);
        Btn("OpenRoadSection").IsEnabled=roads.Length==1;
    }
    void ApplyRoadBatch(){
        var roads=Picked();
        if(roads.Length==0||roads.Any(f=>!Road(f)||f.locked))throw new Exception("Select unlocked roads.");
        double? Value(string field,string label,double min,double max){
            if(string.IsNullOrWhiteSpace(El<TextBox>(field).Text))return null;
            if(!double.TryParse(El<TextBox>(field).Text,out double number)||!(number>=min&&number<=max))
                throw new Exception($"{label} must be {min}–{max} m.");
            return number;
        }
        var width=Value("BatchRoadWidth","Road width",2,40);
        var left=Value("BatchRoadLeft","Left walk",0,8);
        var right=Value("BatchRoadRight","Right walk",0,8);
        var edits=new List<Shape>();
        foreach(var road in roads){
            var section=SectionOf(road);
            if((width??section.width)==section.width&&(left??section.left)==section.left&&(right??section.right)==section.right)continue;
            section.width=width??section.width;section.left=left??section.left;section.right=right??section.right;
            if(section.median>=section.width-1)throw new Exception("Leave at least 1 m of road outside the median.");
            var copy=road.Copy();ApplyRoadSection(copy,section,Links(copy));edits.Add(copy);
        }
        if(edits.Count==0){Status("Road sections are already up to date.");return;}
        ReviewOrReflow(edits.ToArray());
    }
    Dictionary<string,RoadSection> CustomRoadSections(){
        if(!File.Exists(RoadPresetFile))return new Dictionary<string,RoadSection>();
        return codec.Deserialize<Dictionary<string,RoadSection>>(File.ReadAllText(RoadPresetFile))
            ??new Dictionary<string,RoadSection>();
    }
    void SaveRoadPreset(string name,RoadSection section){
        name=name.Trim();
        if(name.Length<1||name.Length>36)throw new Exception("Use a preset name of 1–36 characters.");
        var presets=CustomRoadSections();
        if(RoadPresets.Concat(presets.Keys).Any(x=>string.Equals(x,name,StringComparison.OrdinalIgnoreCase)))
            throw new Exception("That preset name is already in use.");
        var saved=codec.Deserialize<RoadSection>(codec.Serialize(section));
        saved.preset=name;presets.Add(name,saved);
        string destination=RoadPresetFile;
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        string tmp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(tmp,codec.Serialize(presets));
        if(File.Exists(destination))File.Replace(tmp,destination,null);
        else File.Move(tmp,destination);
    }
}
