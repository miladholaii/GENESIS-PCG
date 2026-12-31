using UnrealBuildTool;
public class GenesisLabEditorTarget : TargetRules
{
    public GenesisLabEditorTarget(TargetInfo Target) : base(Target)
    {
        Type = TargetType.Editor;
        DefaultBuildSettings = BuildSettingsVersion.Latest;
        IncludeOrderVersion = EngineIncludeOrderVersion.Latest;
        ExtraModuleNames.Add("GenesisLab");
    }
}

