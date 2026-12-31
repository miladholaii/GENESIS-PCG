using UnrealBuildTool;
public class GenesisEditor : ModuleRules {
 public GenesisEditor(ReadOnlyTargetRules Target) : base(Target) {
  PCHUsage = PCHUsageMode.UseExplicitOrSharedPCHs;
  PrivateDependencyModuleNames.AddRange(new[]{"Core","CoreUObject","Engine","GenesisRuntime","UnrealEd","Slate","SlateCore","InputCore","ToolMenus","PropertyEditor","AssetRegistry","AssetTools","MeshDescription","StaticMeshDescription","ProceduralMeshComponent","Projects","LevelEditor","Json","ContentBrowser","ImageCore","Landscape","GeometryCore"});
 }
}
