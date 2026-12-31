#pragma once
#include "CoreMinimal.h"
#include "GameFramework/Actor.h"
#include "GenesisPlanFeature.generated.h"

// Persistent editable planning geometry. Coordinates are Unreal world centimetres.
UCLASS(BlueprintType)
class GENESISRUNTIME_API AGenesisPlanFeature : public AActor
{
    GENERATED_BODY()
public:
    AGenesisPlanFeature();
    UPROPERTY(VisibleAnywhere,BlueprintReadOnly,Category=Planner) TObjectPtr<class USplineComponent> Path;
    UPROPERTY(VisibleAnywhere,BlueprintReadOnly,Category=Planner) TObjectPtr<class UProceduralMeshComponent> Blockout;
    UPROPERTY(VisibleInstanceOnly,BlueprintReadOnly,Category=Planner) FGuid FeatureId;
    UPROPERTY(EditInstanceOnly,BlueprintReadWrite,Category=Planner) FName Layer=TEXT("Street");
    UPROPERTY(EditInstanceOnly,BlueprintReadWrite,Category=Planner) bool Locked=false;
    UPROPERTY(EditInstanceOnly,BlueprintReadWrite,Category=Planner,meta=(ClampMin="1",ClampMax="10000")) float SizeCm=400;
    UPROPERTY(EditInstanceOnly,BlueprintReadWrite,Category=Planner) bool ShowVolume=true;
    UPROPERTY(EditInstanceOnly,Category=Planner) FGuid CityId;
    UPROPERTY(EditInstanceOnly,Category=Planner) FGuid ParentId;
    UPROPERTY(EditInstanceOnly,Category=Planner) int32 BuiltYear=0;
    UPROPERTY(EditInstanceOnly,Category=Planner) int32 RemovedYear=0;
    UPROPERTY(EditInstanceOnly,Category=Planner) FName Style;
    virtual void PostActorCreated() override;
#if WITH_EDITOR
    virtual void PreSave(FObjectPreSaveContext Context) override;
    virtual void PostLoad() override;
    static uint32 PreviewEpoch;
    virtual void PostDuplicate(EDuplicateMode::Type Mode) override;
#endif
    virtual bool NeedsLoadForClient() const override { return false; }
    virtual bool NeedsLoadForServer() const override { return false; }
    UPROPERTY(VisibleInstanceOnly,Category=Planner) FString PlanningData;
    // Derived from versioned plan data at commit. Legacy actors retain their original fields.
    UPROPERTY(VisibleInstanceOnly,BlueprintReadOnly,Category=Planner) int32 DataVersion=0;
    UPROPERTY(VisibleInstanceOnly,BlueprintReadOnly,Category=Planner) int32 GenerationSeed=0;
    UPROPERTY(VisibleInstanceOnly,BlueprintReadOnly,Category=Planner) FName OriginKind;
    UPROPERTY(VisibleInstanceOnly,BlueprintReadOnly,Category=Planner) TArray<FGuid> RoadDependencies;
    UPROPERTY(VisibleInstanceOnly,BlueprintReadOnly,Category=Planner) int32 FeatureRevision=0;
    UPROPERTY(VisibleInstanceOnly,BlueprintReadOnly,Category=Planner) bool ManualOverride=false;
    uint32 PreviewKey=0;
};
