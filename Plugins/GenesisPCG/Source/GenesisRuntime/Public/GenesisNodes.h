#pragma once
#include "GenesisSurface.h"
#include "PCGSettings.h"
#include "GenesisNodes.generated.h"

UCLASS(Abstract)
class GENESISRUNTIME_API UGenesisNodeSettings : public UPCGSettings
{
    GENERATED_BODY()
public:
    UPROPERTY(EditAnywhere,Category=Settings) FGenesisRecipe Recipe;
    virtual TArray<FPCGPinProperties> InputPinProperties() const override;
    virtual TArray<FPCGPinProperties> OutputPinProperties() const override;
    virtual FPCGElementPtr CreateElement() const override;
#if WITH_EDITOR
    virtual EPCGSettingsType GetType() const override {return EPCGSettingsType::DynamicMesh;}
#endif
};

UCLASS(BlueprintType,ClassGroup=(Procedural))
class GENESISRUNTIME_API UGenesisWallSettings : public UGenesisNodeSettings
{
    GENERATED_BODY()
public:
#if WITH_EDITOR
    virtual FName GetDefaultNodeName() const override {return TEXT("GenesisWall");}
    virtual FText GetDefaultNodeTitle() const override {return NSLOCTEXT("Genesis","Wall","Genesis Wall");}
#endif
};

UCLASS(BlueprintType,ClassGroup=(Procedural))
class GENESISRUNTIME_API UGenesisPavingSettings : public UGenesisNodeSettings
{
    GENERATED_BODY()
public:
#if WITH_EDITOR
    virtual FName GetDefaultNodeName() const override {return TEXT("GenesisPaving");}
    virtual FText GetDefaultNodeTitle() const override {return NSLOCTEXT("Genesis","Paving","Genesis Paving");}
#endif
};
