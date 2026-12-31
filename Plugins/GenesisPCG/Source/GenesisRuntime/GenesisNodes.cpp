#include "GenesisNodes.h"
#include "PCGElement.h"
#include "Data/PCGSplineData.h"
#include "Components/SplineComponent.h"
#include "Materials/MaterialInstanceDynamic.h"
#include "PCGContext.h"
#include "PCGPin.h"
#include "Data/PCGDynamicMeshData.h"
#include "DynamicMesh/DynamicMesh3.h"
#include "DynamicMesh/DynamicMeshAttributeSet.h"
#include "Materials/MaterialInterface.h"

TArray<FPCGPinProperties> UGenesisNodeSettings::InputPinProperties() const
{
    return {FPCGPinProperties(TEXT("Path"),FPCGDataTypeIdentifier{EPCGDataType::Spline})};
}
TArray<FPCGPinProperties> UGenesisNodeSettings::OutputPinProperties() const
{
    return {FPCGPinProperties(PCGPinConstants::DefaultOutputLabel,FPCGDataTypeIdentifier{EPCGDataType::DynamicMesh}), FPCGPinProperties(TEXT("Path"),FPCGDataTypeIdentifier{EPCGDataType::Spline})};
}

class FGenesisElement final : public IPCGElement
{
public:
    bool IsCacheable(const UPCGSettings*) const override {return false;}
    bool CanExecuteOnlyOnMainThread(FPCGContext*) const override {return true;}
    bool ExecuteInternal(FPCGContext* Context) const override
    {
        using namespace UE::Geometry;
        const auto* Settings=Context->GetInputSettings<UGenesisNodeSettings>();
        if(!Settings)return true;
        auto Inputs=Context->InputData.GetInputsByPin(TEXT("Path"));
        const bool Default=Inputs.IsEmpty();
        if(Default)Inputs.AddDefaulted();
        for(const auto& Input:Inputs){
        auto R=Settings->Recipe;
        const bool Floor=Settings->IsA<UGenesisPavingSettings>();
        if(!Default){
            const auto* Path=Cast<UPCGSplineData>(Input.Data);
            if(!Path)continue;
            R.Path.Reset(); R.Closed=Path->IsClosed();R.ClipToPath=Floor;
            int Count=Path->GetNumSegments();
            if(Count<1)continue;
            for(int i=0;i<Count&&R.Path.Num()<=2048;i++){
                double Length=Path->GetSegmentLength(i);
                int Steps=Path->SplineStruct.GetSplinePointType(i)==CIM_Linear?1:FMath::Clamp(FMath::CeilToInt(Length/FMath::Max(5.f,R.SampleCm)),1,512);
                for(int j=0;j<Steps;j++){R.SourceEdges.Add(i);R.Path.Add(Path->GetLocationAtDistance(i,Length*j/Steps));}
            }
            if(!R.Closed)R.Path.Add(Path->GetLocationAtDistance(Count-1,Path->GetSegmentLength(Count-1)));
        }
        FGenesisBuffer B;
        if(!B.Generate(R,Floor)){
            UE_LOG(LogTemp,Warning,TEXT("Genesis graph: %s"),*B.Error);continue;
        }
        FDynamicMesh3 M;
        M.EnableAttributes();
        auto* A=M.Attributes();
        A->SetNumUVLayers(3);
        A->EnablePrimaryColors();
        for(int i=0;i<B.V.Num();i++){
            M.AppendVertex(B.V[i]);
            A->PrimaryNormals()->AppendElement(FVector3f(B.N[i]));
            A->GetUVLayer(0)->AppendElement(FVector2f(B.UV[i]));
            A->GetUVLayer(1)->AppendElement(FVector2f(B.Mask[i]));
            A->GetUVLayer(2)->AppendElement(FVector2f(B.Identity[i]));
            A->PrimaryColors()->AppendElement(FVector4f(B.Color[i]));
        }
        for(int i=0;i<B.I.Num();i+=3){
            FIndex3i Tri(B.I[i],B.I[i+1],B.I[i+2]);
            int Index=M.AppendTriangle(Tri);
            if(Index<0)continue;
            A->PrimaryNormals()->SetTriangle(Index,Tri);
            A->GetUVLayer(0)->SetTriangle(Index,Tri);
            A->GetUVLayer(1)->SetTriangle(Index,Tri);
            A->GetUVLayer(2)->SetTriangle(Index,Tri);
            A->PrimaryColors()->SetTriangle(Index,Tri);
        }
        auto* Data=FPCGContext::NewObject_AnyThread<UPCGDynamicMeshData>(Context);
        TArray<UMaterialInterface*> Mats;
        auto* Mat=Settings->Recipe.SurfaceMaterial.Get();
        Mats.Add(Mat?Mat:GetDefault<AGenesisSurface>()->Recipe.SurfaceMaterial.Get());
        Data->Initialize(MoveTemp(M),Mats);
        auto& Out=Context->OutputData.TaggedData.Emplace_GetRef();
        Out.Pin=PCGPinConstants::DefaultOutputLabel;
        Out.Data=Data;
        Out.Tags=Input.Tags;
        if(!Default)Context->OutputData.TaggedData.Add(Input);
        }
        return true;
    }
};
FPCGElementPtr UGenesisNodeSettings::CreateElement() const {return MakeShared<FGenesisElement>();}

GENESISRUNTIME_API bool CheckGenesisNode(bool Paving)
{
    FPCGContext C;
    UGenesisNodeSettings* S= Paving?static_cast<UGenesisNodeSettings*>(NewObject<UGenesisPavingSettings>()):NewObject<UGenesisWallSettings>();
    S->Recipe.Resolution=64;
    C.InputData.TaggedData.Emplace_GetRef().Data=S;
    FGenesisElement E;
    E.ExecuteInternal(&C);
    if(C.OutputData.TaggedData.Num()!=1||!Cast<UPCGDynamicMeshData>(C.OutputData.TaggedData[0].Data.Get()))return false;
    auto* Path=NewObject<UPCGSplineData>();
    TArray<FSplinePoint> Points;
    for(auto P:S->Recipe.Path)Points.Emplace(float(Points.Num()),P,ESplinePointType::Linear);
    Path->Initialize(Points,true,FTransform::Identity);
    auto& In=C.InputData.TaggedData.Emplace_GetRef();In.Data=Path;In.Pin=TEXT("Path");
    C.OutputData.TaggedData.Reset();
    E.ExecuteInternal(&C);
    return C.OutputData.TaggedData.Num()==2&&C.OutputData.TaggedData[1].Data.Get()==Path;
}
