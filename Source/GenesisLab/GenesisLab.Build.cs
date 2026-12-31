using UnrealBuildTool;
public class GenesisLab : ModuleRules
{
    public GenesisLab(ReadOnlyTargetRules Target) : base(Target)
    {
        PrivateDependencyModuleNames.AddRange(new[] {"Core","CoreUObject","Engine"});
    }
}

