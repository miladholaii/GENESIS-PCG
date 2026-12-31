#pragma once
#include "CoreMinimal.h"
#include "GameFramework/Actor.h"
#include "Engine/DataAsset.h"
#include "ProceduralMeshComponent.h"
#include "GenesisSurface.generated.h"

UENUM(BlueprintType)
enum class EGenesisPattern : uint8 { Brick, Square, Herringbone, Flagstone, PNG };

USTRUCT(BlueprintType)
struct GENESISRUNTIME_API FGenesisRecipe
{
    GENERATED_BODY()
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Shape")
    TArray<FVector> Path = {FVector(0,0,0),FVector(680,0,0),FVector(680,360,0),FVector(410,360,0),FVector(410,520,0),FVector(0,520,0)};
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Shape")
    bool Closed = true;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Shape")
    bool FollowGround = false;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Shape", meta=(ClampMin="5"))
    float SampleCm = 45;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Wall", meta=(ClampMin="10"))
    float Height = 285;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Wall", meta=(ClampMin="1"))
    float Thickness = 24;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Wall", meta=(ClampMin="-1"))
    int32 DoorEdge = 0;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Wall")
    bool AutoOpenings = false;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Wall")
    TArray<int32> SolidEdges;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Performance", meta=(ClampMin="32",ClampMax="192"))
    int32 PreviewGrid = 112;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Performance", meta=(ClampMin="40",ClampMax="200"))
    int32 PreviewMs = 60;
    // Derived mapping for sampled spline segments only.
    TArray<int32> SourceEdges;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Wall", meta=(ClampMin="10"))
    float DoorWidth = 108;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Wall", meta=(ClampMin="10"))
    float DoorHeight = 215;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Wall")
    bool Windows = true;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Wall", meta=(ClampMin="10"))
    float WindowWidth = 98;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Wall", meta=(ClampMin="10"))
    float WindowHeight = 115;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Wall", meta=(ClampMin="0"))
    float Sill = 85;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Wall", meta=(ClampMin="0"))
    float Frame = 6;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Paving")
    EGenesisPattern Pattern = EGenesisPattern::Brick;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Paving", meta=(FilePathFilter="png"))
    FFilePath Mask;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Paving", meta=(ClampMin="10"))
    float Width = 560;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Paving", meta=(ClampMin="10"))
    float Depth = 340;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Paving")
    bool ClipToPath = false;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Paving", meta=(ClampMin="8"))
    float StoneSize = 48;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Paving", meta=(ClampMin="0.1"))
    float JointCm = 2.0f;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Paving", meta=(ClampMin="0"))
    float RecessCm = 1.4f;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Damage")
    int32 Seed = 8142;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Damage")
    int32 Tile = 0;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Damage", meta=(ClampMin="0",ClampMax="1"))
    float CrackChance = 0.48f;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Damage", meta=(ClampMin="0",ClampMax="1"))
    float ChipChance = 0.14f;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Damage", meta=(ClampMin="0"))
    float Relief = 0.55f;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Material", meta=(ClampMin="0",ClampMax="1"))
    float Dirt = 0.24f;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Material", meta=(ClampMin="0",ClampMax="1"))
    float Wetness = 0.15f;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Material")
    TObjectPtr<UMaterialInterface> SurfaceMaterial = nullptr;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Material")
    TObjectPtr<UTexture2D> Stone = nullptr;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Material")
    TObjectPtr<UTexture2D> Mortar = nullptr;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Material")
    TObjectPtr<UTexture2D> Cement = nullptr;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Material")
    TObjectPtr<UTexture2D> Soil = nullptr;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Material")
    TObjectPtr<UTexture2D> NormalMap = nullptr;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Material")
    TObjectPtr<UTexture2D> RoughMap = nullptr;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Material")
    TObjectPtr<UTexture2D> OcclusionMap = nullptr;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Performance", meta=(ClampMin="32",ClampMax="512"))
    int32 Resolution = 240;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="Performance")
    bool Collision = true;
};

UCLASS(BlueprintType)
class GENESISRUNTIME_API UGenesisPreset : public UDataAsset
{
    GENERATED_BODY()
public:
    UPROPERTY(EditAnywhere,Category=Genesis) FGenesisRecipe Recipe;
    UPROPERTY(EditAnywhere,Category=Genesis) bool Paving=false;
};

struct GENESISRUNTIME_API FGenesisBuffer
{
    TArray<FVector> V,N;
    TArray<int32> I;
    TArray<FVector2D> UV,Mask,Identity;
    TArray<FLinearColor> Color;
    TArray<FProcMeshTangent> T;
    FString Error;
    uint32 DetailHash=0;
    int32 Stones=0,Cracks=0,Openings=0;
    bool Fail(const FString& Why) { Error=Why; return false; }
    bool Generate(const FGenesisRecipe& R,bool Paving,const AActor* Owner=nullptr);
    bool Walls(const FGenesisRecipe& R,const AActor* Owner);
    bool Floor(const FGenesisRecipe& R);
    void Quad(FVector A,FVector B,FVector C,FVector D,FLinearColor Tint);
};

UCLASS(BlueprintType)
class GENESISRUNTIME_API AGenesisSurface : public AActor
{
    GENERATED_BODY()
public:
    AGenesisSurface();
    UPROPERTY(VisibleAnywhere,BlueprintReadOnly,Category=Genesis) TObjectPtr<UProceduralMeshComponent> Mesh;
    UPROPERTY(EditAnywhere,BlueprintReadWrite,Category=Genesis) bool Paving=false;
    UPROPERTY(EditAnywhere,BlueprintReadWrite,Category=Genesis) bool Locked=false;
    UPROPERTY(EditAnywhere,BlueprintReadWrite,Category=Genesis) FGenesisRecipe Recipe;
    UPROPERTY(EditInstanceOnly,BlueprintReadWrite,Category=Genesis) TObjectPtr<AActor> SplineSource;
    UPROPERTY(EditAnywhere,BlueprintReadWrite,Category=Genesis) TObjectPtr<UGenesisPreset> Preset;
    UPROPERTY(VisibleInstanceOnly,BlueprintReadOnly,Category=Genesis) FString Report;
    UPROPERTY(VisibleInstanceOnly,BlueprintReadOnly,Category=Genesis) FString DetailSignature;
    UFUNCTION(BlueprintPure,Category=Genesis) FString SurfaceSignature() const;
    UFUNCTION(BlueprintCallable,Category=Genesis) bool Generate(bool Preview=false);
    UFUNCTION(CallInEditor,Category=Genesis) void Rebuild() {Generate(false);}
    UFUNCTION(CallInEditor,Category=Genesis) void ApplyPreset();
    virtual void PostRegisterAllComponents() override;
#if WITH_EDITOR
    virtual void PostEditUndo() override;
#endif
    void RefreshMaterial();
};


