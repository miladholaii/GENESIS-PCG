#include "GenesisLibrary.h"
#include "GenesisPlanner.h"
#include "GenesisLink.h"
#include "ImageUtils.h"
#include "ImageCore.h"
#include "GenesisSurface.h"
#include "AssetRegistry/AssetRegistryModule.h"
#include "AssetToolsModule.h"
#include "Engine/Texture2D.h"
#include "Engine/StaticMesh.h"
#include "Materials/MaterialInstanceConstant.h"
#include "MeshDescription.h"
#include "StaticMeshAttributes.h"
#include "PhysicsEngine/BodySetup.h"
#include "ProceduralMeshConversion.h"
#include "UObject/SavePackage.h"
#include "Misc/PackageName.h"

template<class T> static T* MakeGenesisAsset(FString Prefix)
{
    FString Package,Name;
    FAssetToolsModule::GetModule().Get().CreateUniqueAssetName(TEXT("/Game/Genesis/Generated/")+Prefix,TEXT(""),Package,Name);
    return NewObject<T>(CreatePackage(*Package),FName(*Name),RF_Public|RF_Standalone|RF_Transactional);
}
static bool SaveGenesis(UObject* Object)
{
    auto* Package=Object->GetOutermost();
    FAssetRegistryModule::AssetCreated(Object);
    Object->MarkPackageDirty();
    FString File=FPackageName::LongPackageNameToFilename(Package->GetName(),FPackageName::GetAssetPackageExtension());
    FSavePackageArgs Args; Args.TopLevelFlags=RF_Public|RF_Standalone; Args.SaveFlags=SAVE_NoError;
    return UPackage::SavePackage(Package,Object,*File,Args);
}
UTexture2D* UGenesisLibrary::ImportMap(const FString& File,const FString& Slot)
{
    if(File.Len()<4||File[1]!=':'||File.Contains(TEXT(".."))||File.Len()>500)return nullptr;
    const auto Ext=FPaths::GetExtension(File).ToLower();
    if(Ext!=TEXT("png")&&Ext!=TEXT("jpg")&&Ext!=TEXT("jpeg")&&Ext!=TEXT("tga"))return nullptr;
    const auto Bytes=IFileManager::Get().FileSize(*File);
    FImage Image;
    if(Bytes<1||Bytes>100*1024*1024||!FImageUtils::LoadImage(*File,Image)||Image.SizeX>8192||Image.SizeY>8192)return nullptr;
    FString Package,Name;
    FAssetToolsModule::GetModule().Get().CreateUniqueAssetName(TEXT("/Game/Genesis/Generated/T_")+Slot,TEXT(""),Package,Name);
    auto* Tex=Cast<UTexture2D>(FImageUtils::CreateTexture(ETextureClass::TwoD,Image,CreatePackage(*Package),Name,RF_Public|RF_Standalone|RF_Transactional,false));
    if(!Tex)return nullptr;
    const bool Normal=Slot==TEXT("NormalMap");
    const bool Data=Slot==TEXT("RoughMap")||Slot==TEXT("OcclusionMap");
    Tex->SRGB=!(Normal||Data);
    Tex->CompressionSettings=Normal?TC_Normalmap:Data?TC_Masks:TC_Default;
    Tex->PostEditChange();
    return SaveGenesis(Tex)?Tex:nullptr;
}
UGenesisPreset* UGenesisLibrary::StorePreset(AGenesisSurface* Source)
{
    if(!IsValid(Source))return nullptr;
    auto* P=MakeGenesisAsset<UGenesisPreset>(TEXT("DA_Recipe"));
    P->Paving=Source->Paving; P->Recipe=Source->Recipe;
    return SaveGenesis(P)?P:nullptr;
}
UStaticMesh* UGenesisLibrary::Bake(AGenesisSurface* Source)
{
    if(!IsValid(Source)||Source->Locked||!Source->Generate(false))return nullptr;
    auto& R=Source->Recipe;
    UMaterialInterface* Mat=R.SurfaceMaterial;
    if(Mat){
        auto* MI=MakeGenesisAsset<UMaterialInstanceConstant>(TEXT("MI_Genesis"));
        MI->SetParentEditorOnly(Mat);
        MI->SetScalarParameterValueEditorOnly(FName(TEXT("Dirt")),R.Dirt);
        MI->SetScalarParameterValueEditorOnly(FName(TEXT("Wetness")),R.Wetness);
        auto Apply=[MI](FString Key,UTexture2D* Tex){
            if(Tex){
                MI->SetTextureParameterValueEditorOnly(FName(*Key),Tex);
                MI->SetScalarParameterValueEditorOnly(FName(*(Key+TEXT("On"))),1);
            }
        };
        Apply(TEXT("Stone"),R.Stone); Apply(TEXT("Mortar"),R.Mortar);
        Apply(TEXT("Cement"),R.Cement); Apply(TEXT("Soil"),R.Soil);
        Apply(TEXT("NormalMap"),R.NormalMap); Apply(TEXT("RoughMap"),R.RoughMap); Apply(TEXT("OcclusionMap"),R.OcclusionMap);
        MI->PostEditChange();
        if(!SaveGenesis(MI))return nullptr;
        Mat=MI;
    }
    FMeshDescription Desc=BuildMeshDescription(Source->Mesh);
    FStaticMeshAttributes Attributes(Desc);
    // Preserve the material masks and per-stone identifier during conversion.
    auto Channels=Attributes.GetVertexInstanceUVs();
    Channels.SetNumChannels(3);
    const auto& Buffer=Source->Mesh->GetProcMeshSection(0)->ProcVertexBuffer;
    for(auto Instance:Desc.VertexInstances().GetElementIDs()){
        const int Vertex=Desc.GetVertexInstanceVertex(Instance).GetValue();
        if(!Buffer.IsValidIndex(Vertex))return nullptr;
        Channels.Set(Instance,1,FVector2f(Buffer[Vertex].UV1));
        Channels.Set(Instance,2,FVector2f(Buffer[Vertex].UV2));
    }
    for(auto Group:Desc.PolygonGroups().GetElementIDs()) Attributes.GetPolygonGroupMaterialSlotNames()[Group]=TEXT("Surface");
    auto* SM=MakeGenesisAsset<UStaticMesh>(Source->Paving?TEXT("SM_Paving"):TEXT("SM_Wall"));
    SM->GetStaticMaterials().Add(FStaticMaterial(Mat,TEXT("Surface"),TEXT("Surface")));
    auto& Model=SM->AddSourceModel();
    Model.BuildSettings.bRecomputeNormals=false;
    Model.BuildSettings.bRecomputeTangents=true;
    Model.BuildSettings.bGenerateLightmapUVs=false;
    Model.BuildSettings.bUseFullPrecisionUVs=true;
    SM->CreateMeshDescription(0,MoveTemp(Desc));
    SM->CommitMeshDescription(0);
    if(Source->Paving){
        auto& Lo=SM->AddSourceModel();
        Lo.ReductionSettings.PercentTriangles=.28f;
        Lo.ReductionSettings.BaseLODModel=0;
    }
    SM->CreateBodySetup();
    SM->GetBodySetup()->CollisionTraceFlag=R.Collision?CTF_UseComplexAsSimple:CTF_UseSimpleAsComplex;
    SM->Build(false);
    SM->PostEditChange();
    return SaveGenesis(SM)?SM:nullptr;
}

extern GENESISRUNTIME_API bool CheckGenesisNode(bool);
bool UGenesisLibrary::CheckGraph(bool Paving){return CheckGenesisNode(Paving);}
#include "ShaderCompiler.h"
#include "Framework/Docking/TabManager.h"
void UGenesisLibrary::FinishShaders()
{
    if(GShaderCompilingManager) GShaderCompilingManager->FinishAllCompilation();
}
bool UGenesisLibrary::OpenStudio()
{
    return !IsRunningCommandlet() && FGlobalTabmanager::Get()->TryInvokeTab(FName(TEXT("GenesisStudio"))).IsValid();
}

#include "Components/SplineComponent.h"
#include "Engine/World.h"
AActor* UGenesisLibrary::MakePath(AGenesisSurface* Source)
{
    if(!IsValid(Source)||Source->Locked)return nullptr;
    if(IsValid(Source->SplineSource))return Source->SplineSource;
    const auto& R=Source->Recipe;
    TArray<FVector> Points=R.Path;
    if(Source->Paving&&!R.ClipToPath){
        Points={FVector::ZeroVector,FVector(R.Width,0,0),FVector(R.Width,R.Depth,0),FVector(0,R.Depth,0)};
    }
    if(Points.Num()<2)return nullptr;
    auto* Path=Source->GetWorld()->SpawnActor<AActor>();
    if(!Path)return nullptr;
    Path->SetFlags(RF_Transactional);
    Path->SetActorLabel(TEXT("Genesis Path"),true);
    auto* S=NewObject<USplineComponent>(Path,TEXT("Path"),RF_Transactional);
    Path->SetRootComponent(S);
    Path->AddInstanceComponent(S);
    S->RegisterComponent();
    Path->SetActorTransform(Source->GetActorTransform());
    S->SetSplinePoints(Points,ESplineCoordinateSpace::Local,false);
    for(int k=0;k<Points.Num();k++)S->SetSplinePointType(k,ESplinePointType::Linear,false);
    S->SetClosedLoop(Source->Paving||R.Closed,true);
    Source->Modify();
    Source->SplineSource=Path;
    Source->Generate(false);
    return Path;
}

#include "Landscape.h"
#include "LandscapeInfo.h"
#include "Editor.h"
#include "EngineUtils.h"
AActor* UGenesisLibrary::CreatePlannerDemo(int32 Scenario)
{
    auto* W=GEditor?GEditor->GetEditorWorldContext().World():nullptr;
    if(!W||GEditor->PlayWorld)return nullptr;
    for(TActorIterator<ALandscapeProxy> It(W);It;++It)return nullptr;
    int N=Scenario?248:126;
    auto* L=W->SpawnActor<ALandscape>(FVector(-N*50,-N*50,500),FRotator::ZeroRotator);
    if(!L)return nullptr;
    L->SetActorScale3D(FVector(100));
    L->SetActorLabel(TEXT("Genesis Hills"));
    TMap<FGuid,TArray<uint16>> Heights;
    auto& H=Heights.Add(FGuid());
    for(int y=0;y<=N;y++)for(int x=0;x<=N;x++){
        double Value=960*FMath::Sin((x-63)*.061)*FMath::Cos((y-63)*.046)+5*(x-63);
        if(Scenario){
            double Hill=FMath::Exp(-(FMath::Square((x-68)/39.)+FMath::Square((y-157)/47.)));
            Value=Scenario==5?3507*Hill+384*FMath::Clamp(x-194,0,18):Scenario==1?3507*Hill:Scenario==2?0:Scenario==3?-2700*Hill:6700*Hill;
        }
        H.Add(uint16(32768+FMath::RoundToInt(Value)));
    }
    TMap<FGuid,TArray<FLandscapeImportLayerInfo>> Layers;
    Layers.Add(FGuid());
    L->Import(FGuid::NewGuid(),0,0,N,N,1,Scenario?31:63,Heights,nullptr,Layers,ELandscapeImportAlphamapType::Additive,{});
    L->RegisterAllComponents();
    L->PostEditChange();
    return L;
}

#include "Misc/FileHelper.h"
#include "Serialization/MemoryReader.h"

AActor* UGenesisLibrary::ImportPlannerCapture(const FString& Filename)
{
    auto* W=GEditor?GEditor->GetEditorWorldContext().World():nullptr;
    if(!W||GEditor->PlayWorld)return nullptr;
    for(TActorIterator<ALandscapeProxy> It(W);It;++It)return nullptr;
    TArray<uint8> Bytes;
    if(!FFileHelper::LoadFileToArray(Bytes,*Filename)||Bytes.Num()<40)return nullptr;
    FMemoryReader Reader(Bytes);
    int32 X=0,Y=0;
    double Left=0,Top=0,Width=0,Height=0;
    Reader<<X<<Y<<Left<<Top<<Width<<Height;
    if(X<2||Y<2||X>513||Y>513||Width<=0||Height<=0||Bytes.Num()<40+4*X*Y||
       !FMath::IsFinite(Left)||!FMath::IsFinite(Top)||!FMath::IsFinite(Width)||!FMath::IsFinite(Height))return nullptr;
    TArray<float> Samples;
    Samples.SetNumUninitialized(X*Y);
    double Low=DBL_MAX,High=-DBL_MAX;
    for(auto& Value:Samples){
        Reader<<Value;
        if(!FMath::IsFinite(Value)||Value<-1.e30f)return nullptr;
        Low=FMath::Min(Low,double(Value));High=FMath::Max(High,double(Value));
    }
    const int32 NX=63*FMath::Max(1,FMath::RoundToInt((X-1)/63.0));
    const int32 NY=63*FMath::Max(1,FMath::RoundToInt((Y-1)/63.0));
    const double Center=(Low+High)*.5, Step=FMath::Max(.25,(High-Low)/65500.);
    TMap<FGuid,TArray<uint16>> Heights;
    auto& H=Heights.Add(FGuid());
    H.Reserve((NX+1)*(NY+1));
    for(int32 j=0;j<=NY;++j)for(int32 i=0;i<=NX;++i){
        double U=double(i)*(X-1)/NX,V=double(j)*(Y-1)/NY;
        int32 A=FMath::Min(int32(U),X-2),B=FMath::Min(int32(V),Y-2);
        double Z=FMath::Lerp(FMath::Lerp(double(Samples[A+B*X]),double(Samples[A+B*X+1]),U-A),
                             FMath::Lerp(double(Samples[A+(B+1)*X]),double(Samples[A+(B+1)*X+1]),U-A),V-B);
        H.Add(uint16(FMath::Clamp(FMath::RoundToInt((Z-Center)/Step)+32768,0,65535)));
    }
    auto* L=W->SpawnActor<ALandscape>(FVector(Left,Top,Center),FRotator::ZeroRotator);
    if(!L)return nullptr;
    L->SetActorScale3D(FVector(Width/NX,Height/NY,Step*128));
    L->SetActorLabel(TEXT("Genesis Captured Terrain"));
    TMap<FGuid,TArray<FLandscapeImportLayerInfo>> Layers;
    Layers.Add(FGuid());
    L->Import(FGuid::NewGuid(),0,0,NX,NY,1,63,Heights,nullptr,Layers,ELandscapeImportAlphamapType::Additive,{});
    L->RegisterAllComponents();
    L->PostEditChange();
    return L;
}
FString UGenesisLibrary::CaptureWorkArea(FVector2D MinCm,FVector2D MaxCm)
{
    if(MaxCm.X<=MinCm.X||MaxCm.Y<=MinCm.Y)return TEXT("Invalid working area bounds.");
    return GenesisLink::CaptureRegion(FBox2D(MinCm,MaxCm));
}
FString UGenesisLibrary::ExportHoudiniLayout(const FString& Filename)
{
    return GEditor&&!GEditor->PlayWorld
        ? GenesisPlanner::ExportHoudiniLayout(GEditor->GetEditorWorldContext().World(),Filename)
        : FString();
}
