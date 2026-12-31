#include "GenesisSurface.h"
#include "Components/SplineComponent.h"
#include "Engine/Texture2D.h"
#include "Engine/World.h"
#include "Materials/MaterialInstanceDynamic.h"
#include "Materials/Material.h"
#include "UObject/ConstructorHelpers.h"

AGenesisSurface::AGenesisSurface()
{
    Mesh=CreateDefaultSubobject<UProceduralMeshComponent>(TEXT("Generated"));
    SetRootComponent(Mesh);
    Mesh->bUseComplexAsSimpleCollision=true;
    static ConstructorHelpers::FObjectFinderOptional<UMaterialInterface> Mat(TEXT("/GenesisPCG/M_Genesis.M_Genesis"));
    Recipe.SurfaceMaterial=Mat.Get();
}
void AGenesisSurface::RefreshMaterial()
{
    auto* Base=Recipe.SurfaceMaterial.Get();
    if(!Base) Base=UMaterial::GetDefaultMaterial(MD_Surface);
    auto* M=UMaterialInstanceDynamic::Create(Base,this);
    M->SetScalarParameterValue(TEXT("Wetness"),Recipe.Wetness);
    M->SetScalarParameterValue(TEXT("Dirt"),Recipe.Dirt);
    const auto Set=[M](FString Key,UTexture2D* Tex){
        if(Tex){ M->SetTextureParameterValue(FName(*Key),Tex); M->SetScalarParameterValue(FName(*(Key+TEXT("On"))),1); }
    };
    Set(TEXT("Stone"),Recipe.Stone); Set(TEXT("Mortar"),Recipe.Mortar);
    Set(TEXT("Soil"),Recipe.Soil); Set(TEXT("Cement"),Recipe.Cement);
    Set(TEXT("NormalMap"),Recipe.NormalMap); Set(TEXT("RoughMap"),Recipe.RoughMap); Set(TEXT("OcclusionMap"),Recipe.OcclusionMap);
    Mesh->SetMaterial(0,M);
}
void AGenesisSurface::PostRegisterAllComponents()
{
    Super::PostRegisterAllComponents();
    if(Mesh && Mesh->GetNumSections()>0 && !IsTemplate()) RefreshMaterial();
}
#if WITH_EDITOR
void AGenesisSurface::PostEditUndo()
{
    Super::PostEditUndo();
    if(Mesh && IsValid(this)) { Mesh->MarkRenderStateDirty(); RefreshMaterial(); }
}
#endif
void AGenesisSurface::ApplyPreset()
{
    if(!Locked && Preset){ Modify(); Recipe=Preset->Recipe; Paving=Preset->Paving; Generate(); }
}
bool AGenesisSurface::Generate(bool Preview)
{
    if(Locked) return false;
    const double Start=FPlatformTime::Seconds();
    Modify();
    FGenesisRecipe Work=Recipe;
    if(Preview) { Work.Resolution=FMath::Min(FMath::Clamp(Work.PreviewGrid,32,192),Work.Resolution); Work.Collision=false; }
    if(IsValid(SplineSource)){
        auto* S=SplineSource->FindComponentByClass<USplineComponent>();
        if(!S){Report=TEXT("Source has no spline");return false;}
        Work.Path.Reset(); Work.Closed=S->IsClosedLoop();
        const int Count=S->GetNumberOfSplinePoints();
        for(int i=0;i<Count;i++){
            const double D=S->GetDistanceAlongSplineAtSplinePoint(i);
            const double End=i+1<Count?S->GetDistanceAlongSplineAtSplinePoint(i+1):S->GetSplineLength();
            const int Steps=S->GetSplinePointType(i)==ESplinePointType::Linear?1:FMath::Clamp(FMath::CeilToInt((End-D)/FMath::Max(5.f,Work.SampleCm)),1,512);
            for(int j=0;j<Steps;j++)Work.SourceEdges.Add(i);
            for(int j=0;j<Steps;j++)Work.Path.Add(GetActorTransform().InverseTransformPosition(
                S->GetLocationAtDistanceAlongSpline(D+(End-D)*j/Steps,ESplineCoordinateSpace::World)));
        }
        if(Paving) Work.ClipToPath=true;
    }
    FGenesisBuffer B;
    if(!B.Generate(Work,Paving,this)){Report=B.Error; UE_LOG(LogTemp,Warning,TEXT("Genesis: %s"),*Report);return false;}
    DetailSignature=FString::Printf(TEXT("%08x"),B.DetailHash);
    Mesh->Modify();
    Mesh->CreateMeshSection_LinearColor(0,B.V,B.I,B.N,B.UV,B.Mask,B.Identity, {},B.Color,B.T,Work.Collision,false);
    Mesh->SetCollisionEnabled(Work.Collision?ECollisionEnabled::QueryAndPhysics:ECollisionEnabled::NoCollision);
    RefreshMaterial();
    Report=FString::Printf(TEXT("%s | %d tris | %d openings | %d stones | %d cracks | %.1f ms"),
        Preview?TEXT("Preview"):TEXT("Generated"),B.I.Num()/3,B.Openings,B.Stones,B.Cracks,1000*(FPlatformTime::Seconds()-Start));
    UE_LOG(LogTemp,Display,TEXT("Genesis %s"),*Report);
    MarkPackageDirty();
    return true;
}

static bool Crosses(FVector A,FVector B,FVector C,FVector D)
{
    auto Side=[](FVector X,FVector Y,FVector Z){return FVector::CrossProduct(Y-X,Z-X).Z;};
    return FMath::Max(FMath::Min(A.X,B.X),FMath::Min(C.X,D.X))<=FMath::Min(FMath::Max(A.X,B.X),FMath::Max(C.X,D.X))
        && FMath::Max(FMath::Min(A.Y,B.Y),FMath::Min(C.Y,D.Y))<=FMath::Min(FMath::Max(A.Y,B.Y),FMath::Max(C.Y,D.Y))
        && Side(A,B,C)*Side(A,B,D)<=0 && Side(C,D,A)*Side(C,D,B)<=0;
}
bool FGenesisBuffer::Generate(const FGenesisRecipe& R,bool Paving,const AActor* Owner)
{
    *this=FGenesisBuffer();
    if(!Paving || R.ClipToPath){
        const int Count=R.Path.Num(),Edges=Count-(R.Closed?0:1);
        if(Count<(R.Closed?3:2)||Count>2048||(Paving&&!R.Closed))return Fail(TEXT("Expected 2-2048 points and a closed paving boundary"));
        for(int i=0;i<Edges;i++){
            auto A=R.Path[i],B=R.Path[(i+1)%Count];
            if(A.ContainsNaN()||B.ContainsNaN()||FVector::Dist2D(A,B)<0.1)return Fail(TEXT("Duplicate or invalid point"));
            for(int j=i+2;j<Edges;j++){
                if(i==0 && j==Count-1)continue;
                if(Crosses(A,B,R.Path[j],R.Path[(j+1)%Count]))return Fail(TEXT("Self-intersecting boundary"));
            }
        }
    }
    return Paving?Floor(R):Walls(R,Owner);
}
void FGenesisBuffer::Quad(FVector A,FVector B,FVector C,FVector D,FLinearColor Tint)
{
    const int K=V.Num();
    V.Append({A,B,C,D});
    I.Append({K,K+2,K+1,K,K+3,K+2});
    const FVector Normal=FVector::CrossProduct(B-A,D-A).GetSafeNormal();
    const FVector Axis=(B-A).GetSafeNormal();
    const FVector Y=Normal^Axis;
    for(const FVector& P:{A,B,C,D}){
        N.Add(Normal); T.Emplace(Axis,false);
        UV.Emplace((P|Axis)/100.,(P|Y)/100.);
        Mask.Emplace(1,0); Identity.Emplace(0,0); Color.Add(Tint);
    }
}
bool FGenesisBuffer::Walls(const FGenesisRecipe& R,const AActor* Owner)
{
    const int Count=R.Path.Num(),Edges=Count-(R.Closed?0:1);
    if(R.Height<1||R.Thickness<1)return Fail(TEXT("Invalid dimensions"));
    TArray<FVector> Off;
    for(int i=0;i<Count;i++){
        auto Right=[&](int k){return (FVector::UpVector^(R.Path[(k+1)%Count]-R.Path[k])).GetSafeNormal();};
        FVector A=Right(i==0&&!R.Closed?0:(i+Count-1)%Count),B=Right(i==Edges?i-1:i);
        const double Den=1+(A|B);
        if(Den<0.08)return Fail(TEXT("Corner too sharp"));
        Off.Add((A+B)*(0.5*R.Thickness/Den));
    }
    int DoorIndex=INDEX_NONE;
    double Best=0;
    auto Source=[&](int k){return R.SourceEdges.IsValidIndex(k)?R.SourceEdges[k]:k;};
    for(int k=0;k<Edges;k++){
        if(!R.AutoOpenings && Source(k)!=R.DoorEdge)continue;
        int n=(k+1)%Count;
        const FVector Axis=(R.Path[n]-R.Path[k]).GetSafeNormal2D();
        const double Clear=FVector::Dist2D(R.Path[k],R.Path[n])-2*(R.Frame+1+FMath::Max(FMath::Abs(Off[k]|Axis),FMath::Abs(Off[n]|Axis)));
        if(Clear>Best && (Clear>R.DoorWidth||!R.AutoOpenings)){Best=Clear;DoorIndex=k;}
    }
    const FLinearColor Plaster(.68f,.47f,.29f,1),Trim(.22f,.105f,.05f,1);
    for(int i=0;i<Edges;i++){
        const int j=(i+1)%Count;
        const FVector A=R.Path[i],B=R.Path[j],Axis=(B-A).GetSafeNormal2D();
        const double L=FVector::Dist2D(A,B),H=R.Height;
        const double Guard=FMath::Max(FMath::Abs(Off[i]|Axis),FMath::Abs(Off[j]|Axis))+1;
        if(FMath::Abs((Off[j]-Off[i])|Axis)>=L)return Fail(TEXT("Wall folds at corner. Reduce thickness"));
        TArray<FVector> Ground;
        int Steps=1;
        if(R.FollowGround){
            if(!Owner||!Owner->GetWorld())return Fail(TEXT("Ground sampling requires a level actor"));
            Steps=FMath::Clamp(FMath::CeilToInt(L/FMath::Max(5.f,R.SampleCm)),1,2048);
            for(int k=0;k<=Steps;k++){
                FVector P=Owner->GetActorTransform().TransformPosition(FMath::Lerp(A,B,double(k)/Steps));
                FHitResult Hit;
                FCollisionQueryParams Q(SCENE_QUERY_STAT(GenesisGround),true,Owner);
                if(!Owner->GetWorld()->LineTraceSingleByChannel(Hit,P+FVector(0,0,5000),P-FVector(0,0,5000),ECC_Visibility,Q))return Fail(TEXT("No Visibility ground under wall"));
                Ground.Add(Owner->GetActorTransform().InverseTransformPosition(Hit.ImpactPoint)-FVector(0,0,3));
            }
        }
        auto P=[&](double X,double Y,double Z){
            const double F=X/L;
            FVector Base=FMath::Lerp(A,B,F);
            if(Ground.Num()){
                double U=F*Steps; int K=FMath::Clamp(FMath::FloorToInt(U),0,Steps-1);
                Base=FMath::Lerp(Ground[K],Ground[K+1],U-K);
            }
            FVector Side=(FVector::UpVector^Axis)*(R.Thickness*.5f);
            if(X<=0.0001)Side=Off[i]; else if(X>=L-.0001f)Side=Off[j];
            return Base+Side*Y+FVector(0,0,Z);
        };
        // Each solid spans a portion of the edge. Only exposed faces are emitted.
        auto Solid=[&](double X,double E,double Lo,double Hi,double Y0,double Y1,bool Left,bool Right,bool Bottom,bool Top,FLinearColor C){
            if(E-X<.001||Hi-Lo<.001f)return;
            TArray<double> Cuts={X};
            for(int k=1;k<Steps;k++){double D=L*k/Steps;if(D>X+.001&&D<E-.001f)Cuts.Add(D);}
            Cuts.Add(E);
            for(int k=1;k<Cuts.Num();k++){
                const double U=Cuts[k-1],W=Cuts[k];
                FVector a=P(U,Y0,Lo),b=P(W,Y0,Lo),c=P(W,Y1,Lo),d=P(U,Y1,Lo),Z(0,0,Hi-Lo);
                Quad(a,b,b+Z,a+Z,C); Quad(c,d,d+Z,c+Z,C);
                if(Top) Quad(a+Z,b+Z,c+Z,d+Z,C);
                if(Bottom) Quad(d,c,b,a,C);
                if(Left&&k==1)Quad(d,a,a+Z,d+Z,C);
                if(Right&&k==Cuts.Num()-1)Quad(b,c,c+Z,b+Z,C);
            }
        };
        const bool Door=i==DoorIndex;
        const double W=Door?R.DoorWidth:R.WindowWidth,Low=Door?0:R.Sill,High=Low+(Door?R.DoorHeight:R.WindowHeight);
        const double F=R.Frame;
        const bool Start=!R.Closed&&i==0,End=!R.Closed&&j==Count-1;
        if((!Door&&(!R.Windows||(!R.AutoOpenings&&R.SolidEdges.Contains(Source(i)))))||W<=0||High>=H-F||Low<0||High<=Low||L<=W+2*(F+Guard)){
            Solid(0,L,0,H,-1,1,Start,End,true,true,Plaster);continue;
        }
        ++Openings;
        const double U=(L-W)/2,Vx=U+W;
        Solid(0,U,0,H,-1,1,Start,false,true,true,Plaster);
        Solid(Vx,L,0,H,-1,1,false,End,true,true,Plaster);
        Solid(U,Vx,0,Low,-1,1,false,false,true,true,Plaster);
        Solid(U,Vx,High,H,-1,1,false,false,true,true,Plaster);
        Quad(P(U,-1,Low),P(U,1,Low),P(U,1,High),P(U,-1,High),Plaster);
        Quad(P(Vx,1,Low),P(Vx,-1,Low),P(Vx,-1,High),P(Vx,1,High),Plaster);
        if(F>0)for(int Sign:{-1,1}){
            double Y0=Sign<0?-1-6./R.Thickness:1,Y1=Sign<0?-1:1+6./R.Thickness;
            auto Bar=[&](double X,double E,double Z,double Top){Solid(X,E,Z,Top,Y0,Y1,true,true,true,true,Trim);};
            Bar(U-F,U,Low,High);Bar(Vx,Vx+F,Low,High);Bar(U-F,Vx+F,High,High+F);
            if(Low>0)Bar(U-F,Vx+F,FMath::Max(0.,Low-F),Low);
        }
    }
    return I.Num()>0;
}



FString AGenesisSurface::SurfaceSignature() const
{
    auto* Section=Mesh->GetProcMeshSection(0);
    uint32 C=0;
    if(Section)for(const auto& P:Section->ProcVertexBuffer){
        C=FCrc::MemCrc32(&P.Position,sizeof(P.Position),C);
        C=FCrc::MemCrc32(&P.Color,sizeof(P.Color),C);
        C=FCrc::MemCrc32(&P.UV1,sizeof(P.UV1),C);
    }
    return FString::Printf(TEXT("%08x"),C);
}
