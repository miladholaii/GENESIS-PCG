#include "GenesisPlanFeature.h"
#include "UObject/ObjectSaveContext.h"
#include "Components/SplineComponent.h"
#include "ProceduralMeshComponent.h"
AGenesisPlanFeature::AGenesisPlanFeature(){
    Path=CreateDefaultSubobject<USplineComponent>(TEXT("PlanPath"));
    SetRootComponent(Path);
    Blockout=CreateDefaultSubobject<UProceduralMeshComponent>(TEXT("PlanBlockout"));
    Blockout->SetupAttachment(Path);
    Blockout->SetCollisionEnabled(ECollisionEnabled::NoCollision);
    Blockout->SetCastShadow(false);
}
void AGenesisPlanFeature::PostActorCreated(){
    Super::PostActorCreated();
    if(!FeatureId.IsValid())FeatureId=FGuid::NewGuid();
}
#if WITH_EDITOR
void AGenesisPlanFeature::PostDuplicate(EDuplicateMode::Type Mode){
    Super::PostDuplicate(Mode);
    if(Mode==EDuplicateMode::Normal)FeatureId=FGuid::NewGuid();
}
#endif

#if WITH_EDITOR
uint32 AGenesisPlanFeature::PreviewEpoch=0;
void AGenesisPlanFeature::PreSave(FObjectPreSaveContext Context){
    Super::PreSave(Context);
    // Dense road previews are derived entirely from saved splines and cross-sections.
    if(Blockout&&Blockout->GetNumSections()&&PlanningData.Contains(TEXT("\"zoneUse\":\"Network\""))){
        Blockout->ClearAllMeshSections();
        PreviewKey=0;
        ++PreviewEpoch;
    }
}
void AGenesisPlanFeature::PostLoad(){
    Super::PostLoad();
    if(PlanningData.Contains(TEXT("\"zoneUse\":\"Network\"")))++PreviewEpoch;
}
#endif
