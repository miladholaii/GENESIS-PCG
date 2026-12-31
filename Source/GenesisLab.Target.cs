using UnrealBuildTool;
public class GenesisLabTarget : TargetRules
{
    public GenesisLabTarget(TargetInfo Target) : base(Target)
    {
        Type = TargetType.Game;
        DefaultBuildSettings = BuildSettingsVersion.Latest;
        IncludeOrderVersion = EngineIncludeOrderVersion.Latest;
        ExtraModuleNames.Add("GenesisLab");
    }
}


