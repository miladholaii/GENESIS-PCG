using UnrealBuildTool;
public class GenesisRuntime : ModuleRules {
 public GenesisRuntime(ReadOnlyTargetRules Target) : base(Target) {
  PCHUsage = PCHUsageMode.UseExplicitOrSharedPCHs;
  PublicDependencyModuleNames.AddRange(new[]{"Core","CoreUObject","Engine","PCG","ProceduralMeshComponent","GeometryCore","GeometryFramework","ImageCore","RenderCore"});
 }
}
