#pragma once
#include "Kismet/BlueprintFunctionLibrary.h"
#include "GenesisLibrary.generated.h"
class AGenesisSurface;
class UGenesisPreset;
UCLASS()
class UGenesisLibrary : public UBlueprintFunctionLibrary
{
    GENERATED_BODY()
public:
    UFUNCTION(BlueprintCallable,Category=Genesis) static AActor* CreatePlannerDemo(int32 Scenario=0);
    UFUNCTION(BlueprintCallable,Category=Genesis) static AActor* ImportPlannerCapture(const FString& Filename);
    static class UTexture2D* ImportMap(const FString& File,const FString& Slot);
    UFUNCTION(BlueprintCallable,Category=Genesis) static AActor* MakePath(AGenesisSurface* Source);
    UFUNCTION(BlueprintCallable,Category=Genesis) static void FinishShaders();
    UFUNCTION(BlueprintCallable,Category=Genesis) static bool OpenStudio();
    UFUNCTION(BlueprintCallable,Category=Genesis) static FString CaptureWorkArea(FVector2D MinCm,FVector2D MaxCm);
    UFUNCTION(BlueprintCallable,Category=Genesis) static UStaticMesh* Bake(AGenesisSurface* Source);
    UFUNCTION(BlueprintCallable,Category=Genesis) static UGenesisPreset* StorePreset(AGenesisSurface* Source);
    UFUNCTION(BlueprintCallable,Category=Genesis) static bool CheckGraph(bool Paving);
    UFUNCTION(BlueprintCallable,Category=Genesis) static FString ExportHoudiniLayout(const FString& Filename);
};

