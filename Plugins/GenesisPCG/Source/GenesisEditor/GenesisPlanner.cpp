#include "GenesisPlanner.h"
#include "GenesisPlanCore.h"
#include "GenesisPlanFeature.h"
#include "GenesisSurface.h"
#include "Landscape.h"
#include "LandscapeEditLayer.h"
#include "LandscapeInfo.h"
#include "LandscapeEdit.h"
#include "LandscapeComponent.h"
#include "Components/SplineComponent.h"
#include "EngineUtils.h"
#include "Editor.h"
#include "Engine/Selection.h"
#include "CompGeom/PolygonTriangulation.h"
#include "Materials/MaterialInterface.h"
#include "ScopedTransaction.h"
#include "Misc/FileHelper.h"
#include "Misc/Base64.h"
#include "Serialization/MemoryWriter.h"
#include "Serialization/JsonSerializer.h"

namespace GenesisPlanner {
using Actor=AGenesisPlanFeature;
using Array=TArray<TSharedPtr<FJsonValue>>;
static FString Get(const Json& J,const TCHAR* K){FString V;if(J)J->TryGetStringField(K,V);return V;}
static FString Encode(const Json& J){
    FString S;auto Writer=TJsonWriterFactory<TCHAR,TCondensedJsonPrintPolicy<TCHAR>>::Create(&S);
    FJsonSerializer::Serialize(J.ToSharedRef(),Writer);return S;
}
static FString Map(UWorld* W){return W->GetOutermost()->GetName();}
static FString CaptureId,Last,Version;
static TWeakObjectPtr<UWorld> Owner;
static FBox2D WorkingRegion(ForceInit);
static void Reset(UWorld* W){
    if(Owner.Get()!=W){Owner=W;CaptureId.Reset();Last.Reset();Version.Reset();WorkingRegion=FBox2D(ForceInit);}
}
static bool Save(const FString& Dir,const FString& Name,const TArray<uint8>& Bytes){
    FString Temp=Dir/(Name+TEXT(".tmp"));
    return FFileHelper::SaveArrayToFile(Bytes,*Temp)&&IFileManager::Get().Move(*(Dir/Name),*Temp,true,false,false,true);
}
static TWeakObjectPtr<ALandscape> CutTarget;
static FBox2D CutBounds(ForceInit);
static TArray<FVector2D> CutClip;
static bool InCapture(FVector2D P){
    if(!CutBounds.IsInsideOrOn(P))return false;
    bool In=CutClip.IsEmpty();
    for(int i=0,j=CutClip.Num()-1;i<CutClip.Num();j=i++){
        auto A=CutClip[i],B=CutClip[j];
        if((A.Y>P.Y)!=(B.Y>P.Y)&&P.X<(B.X-A.X)*(P.Y-A.Y)/(B.Y-A.Y)+A.X)In=!In;
    }
    return In;
}
#include "GenesisCut.inl"
#include "GenesisGrade.inl"
struct FCaptureTile { ALandscapeProxy* Proxy; FBox2D Box; };
static TArray<FCaptureTile> LandscapeTiles(UWorld* W,ALandscapeProxy* Selected){
    TArray<FCaptureTile> Tiles;
    for(TActorIterator<ALandscapeProxy> It(W);It;++It){
        if(Selected&&It->GetLandscapeGuid()!=Selected->GetLandscapeGuid())continue;
        FBox2D Box(ForceInit);
        for(ULandscapeComponent* C:It->LandscapeComponents){
            if(!C)continue;
            for(int i=0;i<4;i++)Box+=FVector2D(C->GetComponentTransform().TransformPosition(FVector((i&1)?C->ComponentSizeQuads:0,(i&2)?C->ComponentSizeQuads:0,0)));
        }
        if(Box.bIsValid)Tiles.Add({*It,Box});
    }
    return Tiles;
}
FBox2D LandscapeOverview(UWorld* W,TArray<FOverviewTile>& OutTiles){
    OutTiles.Reset();
    FBox2D Bounds(ForceInit);
    if(W&&GEditor)
        for(const auto& Tile:LandscapeTiles(W,GEditor->GetSelectedActors()->GetTop<ALandscapeProxy>())){
            Bounds+=Tile.Box;
            OutTiles.Add({Tile.Proxy,Tile.Box});
        }
    return Bounds;
}
static FString Capture(UWorld* W,const FString& Dir,const FBox2D* Region=nullptr){
    AActor* Pick=GEditor->GetSelectedActors()->GetTop<AActor>();
    auto* Land=Cast<ALandscapeProxy>(Pick);
    auto* S=Pick?Pick->FindComponentByClass<USplineComponent>():nullptr;
    TArray<FVector2D> Clip;
    FBox2D Bounds(ForceInit);
    if(Region)Bounds=*Region;
    else if(S){
        if(!S->IsClosedLoop()||S->GetNumberOfSplinePoints()<3)return TEXT("Select a closed spline or Landscape.");
        for(int i=0;i<S->GetNumberOfSplinePoints();i++){
            int N=S->GetSplinePointType(i)==ESplinePointType::Linear?1:12;
            for(int j=0;j<N;j++){
                FVector2D P(S->GetLocationAtSplineInputKey(i+float(j)/N,ESplineCoordinateSpace::World));
                Clip.Add(P);Bounds+=P;
            }
        }
    }
    auto Tiles=LandscapeTiles(W,Land);
    if(Region)Tiles.RemoveAll([&](const FCaptureTile& Tile){return !Bounds.Intersect(Tile.Box);});
    else if(!S)for(const auto& Tile:Tiles)Bounds+=Tile.Box;
    if(!Tiles.Num()||!Bounds.bIsValid)return TEXT("Load a Landscape in this level first.");
    const FVector2D Ext=Bounds.GetSize();
    if(Ext.X<1||Ext.Y<1)return TEXT("Empty selection.");
    if(Region&&Ext.GetMax()>1000000.)return TEXT("Choose a working area up to 10 km across.");
    auto Inside=[&](FVector2D P){
        if(!Clip.Num())return true;
        bool In=false;
        for(int i=0,j=Clip.Num()-1;i<Clip.Num();j=i++){
            auto A=Clip[i],B=Clip[j];
            if((A.Y>P.Y)!=(B.Y>P.Y)&&P.X<(B.X-A.X)*(P.Y-A.Y)/(B.Y-A.Y)+A.X)In=!In;
        }return In;
    };
    const int32 Resolution=Ext.GetMax()>51200.?512:256;
    int32 X=FMath::Max(2,1+FMath::RoundToInt(Resolution*Ext.X/Ext.GetMax())),Y=FMath::Max(2,1+FMath::RoundToInt(Resolution*Ext.Y/Ext.GetMax()));
    TArray<uint8> Bytes;
    FMemoryWriter Out(Bytes);
    double L=Bounds.Min.X,T=Bounds.Min.Y,Width=Ext.X,Height=Ext.Y;
    Out<<X<<Y<<L<<T<<Width<<Height;
    FGradeGrid Baseline;
    if(auto* Target=Tiles[0].Proxy->GetLandscapeActor();Target&&Target->GetEditLayer(GradeName)){
        auto Msg=Baseline.Init(Target,GradeName,&Bounds);if(!Msg.IsEmpty())return Msg;
    }
    TArray<float> Natural;
    int Count=0;
    for(int y=0;y<Y;y++)for(int x=0;x<X;x++){
        FVector2D P(L+x*Width/(X-1),T+y*Height/(Y-1));
        float Z=-FLT_MAX;
        if(Inside(P))for(auto& Tile:Tiles){
            if(!Tile.Box.IsInsideOrOn(P))continue;
            auto Found=Tile.Proxy->GetHeightAtLocation(FVector(P,0));
            if(!Found.IsSet()){
                const FVector2D Q=FMath::Lerp(P,Tile.Box.GetCenter(),.000001);
                Found=Tile.Proxy->GetHeightAtLocation(FVector(Q,0));
            }
            if(Found.IsSet()){Z=Found.GetValue();++Count;break;}
        }
        Out<<Z;
        Natural.Add(Z==-FLT_MAX?Z:float(Baseline.Natural(P,Z)));
    }
    Out.Serialize(Natural.GetData(),Natural.Num()*sizeof(float));
    if(!Count)return TEXT("No Landscape collision samples. Load the terrain cells and check bounds.");
    if(!Save(Dir,TEXT("terrain.bin"),Bytes))return TEXT("Terrain write failed.");
    CutBounds=Bounds;CutClip=Clip;CutTarget=Tiles[0].Proxy->GetLandscapeActor();
    for(auto& Tile:Tiles)if(Tile.Proxy->GetLandscapeActor()!=CutTarget.Get())CutTarget.Reset();
    for(TActorIterator<Actor> It(W);It;++It)It->PreviewKey=0;
    CaptureId=FGuid::NewGuid().ToString();
    UE_LOG(LogTemp,Display,TEXT("GENESIS05 Capture %d x %d origin %.2f %.2f size %.2f %.2f valid %d"),X,Y,L,T,Width,Height,Count);
    return FString::Printf(TEXT("Captured %d terrain samples   /   %.1f × %.1f m"),Count,Width/100.,Height/100.);
}
FString CaptureRegion(UWorld* W,const FString& Dir,const FBox2D& Region){
    if(!W||Dir.IsEmpty())return TEXT("Open an Unreal level first.");
    if(!Region.bIsValid||Region.GetSize().GetMin()<100.)return TEXT("Draw a working area.");
    Reset(W);
    auto Result=Capture(W,Dir,&Region);
    if(Result.StartsWith(TEXT("Captured ")))WorkingRegion=Region;
    return Result;
}

#include "StreetGraph.inl"
static void HoudiniPoint(Array& Points,const FVector& P)
{
    // Match the Houdini Engine plug-in's metre and Y-up coordinate conversion.
    for(double C:{P.X/100.,P.Z/100.,P.Y/100.})Points.Add(MakeShared<FJsonValueNumber>(C));
}
static void Preview(Actor* A,FStreetGraph& Graph,const Json& Exchange=nullptr){
    const bool Designed=A->PlanningData.Contains(TEXT("\"engineered\":true"));
    auto* M=A->Blockout.Get();
    auto* S=A->Path.Get();
    if(!Exchange)M->SetVisibility(A->ShowVolume);
    if(!A->ShowVolume||S->GetNumberOfSplinePoints()<2){if(!Exchange)M->ClearAllMeshSections();return;}
    TArray<FVector> P,V;TArray<int32> I;TArray<FColor> StripColors;
    for(int i=0;i<S->GetNumberOfSplinePoints();++i){
        int N=S->GetSplinePointType(i)==ESplinePointType::Linear?1:12;
        if(!S->IsClosedLoop()){
            if(i==S->GetNumberOfSplinePoints()-1)N=1;
            else N=FMath::Clamp(FMath::CeilToInt((S->GetDistanceAlongSplineAtSplinePoint(i+1)-S->GetDistanceAlongSplineAtSplinePoint(i))/50.),N,512);
        }
        for(int j=0;j<N;j++){
            auto Q=S->GetLocationAtSplineInputKey(i+float(j)/N,ESplineCoordinateSpace::Local);
            if(Designed&&!S->IsClosedLoop()&&i+1<S->GetNumberOfSplinePoints()){
                auto B=S->GetLocationAtSplinePoint(i,ESplineCoordinateSpace::Local);
                auto C=S->GetLocationAtSplinePoint(i+1,ESplineCoordinateSpace::Local);
                double Len=FVector::Dist2D(B,C),Flat=FMath::Min(500.,Len*.22);
                double U=FMath::Clamp((Len*j/N-Flat)/FMath::Max(.01,Len-2*Flat),0.,1.);
                Q.Z=FMath::Lerp(B.Z,C.Z,U*U*(3.-2.*U));
            }
            P.Add(Q);
        }
    }
    if(Exchange&&S->IsClosedLoop()){
        const FTransform T=S->GetComponentTransform();
        Array Points;
        double Low=DBL_MAX,High=-DBL_MAX;
        auto Land=TActorRange<ALandscapeProxy>(A->GetWorld());
        for(auto& Corner:P){
            Corner=T.TransformPosition(Corner);
            if(!Designed)for(auto* L:Land){
                auto Z=L->GetHeightAtLocation(Corner);
                if(Z.IsSet()){Corner.Z=Z.GetValue();break;}
            }
            Low=FMath::Min(Low,Corner.Z);High=FMath::Max(High,Corner.Z);
        }
        for(const auto& Corner:P)HoudiniPoint(Points,Corner);
        Exchange->SetArrayField(TEXT("points"),MoveTemp(Points));
        Exchange->SetNumberField(TEXT("base"),(Low+High)/200.);
        Exchange->SetNumberField(TEXT("size"),A->SizeCm/100.);
        Exchange->SetBoolField(TEXT("closed"),true);
        return;
    }
    bool QuadsOnly=true;
    auto Quad=[&](FVector a,FVector b,FVector c,FVector d){
        int n=V.Num();V.Append({a,b,c,d});I.Append({n,n+2,n+1,n,n+3,n+2,n,n+1,n+2,n,n+2,n+3});
    };
    const bool Park=S->IsClosedLoop()&&P.Num()>=3&&A->Layer==TEXT("Park");
    if(Park){
        // A green space follows terrain even at the centre of a hill.
        TArray<ALandscapeProxy*> Land;
        for(TActorIterator<ALandscapeProxy> It(A->GetWorld());It;++It)Land.Add(*It);
        const FTransform T=S->GetComponentTransform();
        auto AddPoint=[&](FVector Q){
            FVector Pt=T.TransformPosition(Q);
            for(auto* L:Land){
                auto Z=L->GetHeightAtLocation(Pt);
                if(Z.IsSet()){Pt.Z=Z.GetValue();break;}
            }
            Pt.Z+=FMath::Clamp(A->SizeCm,15.f,55.f);
            V.Add(T.InverseTransformPosition(Pt));
        };
        TArray<FVector2D> XY;
        for(const auto& Q:P)XY.Emplace(Q);
        TArray<UE::Geometry::FIndex3i> Faces;
        PolygonTriangulation::TriangulateSimplePolygon(XY,Faces);
        int Depth=0;
        double Span=FBox2D(XY).GetSize().Size();
        for(int Budget=Faces.Num();Budget<8000&&Span>150.&&Depth<6;Budget*=4){++Depth;Span*=.5;}
        auto Tri=[&](auto&& Self,FVector X,FVector Y,FVector Z,int D)->void{
            if(D==0){
                int n=V.Num();AddPoint(X);AddPoint(Y);AddPoint(Z);
                I.Append({n,n+1,n+2,n+2,n+1,n});return;
            }
            FVector U=(X+Y)*.5,B=(Y+Z)*.5,C=(Z+X)*.5;
            Self(Self,X,U,C,D-1);Self(Self,U,Y,B,D-1);
            Self(Self,C,B,Z,D-1);Self(Self,U,B,C,D-1);
        };
        for(auto F:Faces)Tri(Tri,P[F.A],P[F.B],P[F.C],Depth);
    }else if(S->IsClosedLoop()&&P.Num()>=3){
        // A flat roof above the highest sampled corner, with a skirt down to the local ground.
        if(!Designed&&(A->Layer==TEXT("Housing")||A->Layer==TEXT("Market")||A->Layer==TEXT("Landmark"))){
            const FTransform T=S->GetComponentTransform();
            for(auto& Corner:P){
                FVector Q=T.TransformPosition(Corner);
                for(TActorIterator<ALandscapeProxy> It(A->GetWorld());It;++It){
                    auto Height=It->GetHeightAtLocation(Q);
                    if(Height.IsSet()){Q.Z=Height.GetValue()-5.;Corner=T.InverseTransformPosition(Q);break;}
                }
            }
        }
        double MaxZ=-DBL_MAX;
        for(auto Q:P)MaxZ=FMath::Max(MaxZ,Q.Z);
        double Top=MaxZ+A->SizeCm;
        TArray<FVector2D> XY;
        for(auto Q:P){XY.Emplace(Q);V.Emplace(Q.X,Q.Y,Top);}
        TArray<UE::Geometry::FIndex3i> Faces;
        PolygonTriangulation::TriangulateSimplePolygon(XY,Faces);
        for(auto F:Faces)I.Append({F.A,F.B,F.C,F.C,F.B,F.A});
        // Clip the hidden part of each party wall, keeping the exposed top on taller houses.
        auto House=[](Actor* F){return F->ShowVolume&&F->Path->IsClosedLoop()&&
            (F->Layer==TEXT("Housing")||F->Layer==TEXT("Market")||F->Layer==TEXT("Landmark"));};
        struct FPartyEdge {FVector A,B;double Roof;};
        TArray<FPartyEdge> Other;
        if(House(A)){
            auto T=S->GetComponentTransform();
            FBox Box=S->Bounds.GetBox().ExpandBy(FVector(1,1,100000));
            for(TActorIterator<Actor> It(A->GetWorld());It;++It){
                if(*It==A||!House(*It)||!Box.Intersect(It->Path->Bounds.GetBox()))continue;
                auto* Path=It->Path.Get();TArray<FVector> Ring;double Roof=-DBL_MAX;
                for(int i=0;i<Path->GetNumberOfSplinePoints();++i){
                    auto Q=T.InverseTransformPosition(Path->GetLocationAtSplinePoint(i,ESplineCoordinateSpace::World));
                    Ring.Add(Q);Roof=FMath::Max(Roof,Q.Z+It->SizeCm);
                }
                for(int i=0;i<Ring.Num();++i)if(Path->GetSplinePointType(i)==ESplinePointType::Linear)
                    Other.Add({Ring[i],Ring[(i+1)%Ring.Num()],Roof});
            }
        }
        for(int i=0;i<P.Num();i++){
            int j=(i+1)%P.Num();auto U=P[i],D=P[j]-U;double Len=D.Size2D();
            if(Len<.01)continue;
            FVector Axis=D.GetSafeNormal2D(),N=Axis^FVector::UpVector;
            struct FSpan{double L,R,Floor,Roof;};
            TArray<FSpan> Shared;TArray<double> Cuts={0.,1.};
            for(auto& E:Other){
                if(FMath::Abs((E.A-U)|N)>.2||FMath::Abs((E.B-U)|N)>.2)continue;
                double x=((E.A-U)|Axis)/Len,y=((E.B-U)|Axis)/Len;
                double L=FMath::Max(0.,FMath::Min(x,y)),R=FMath::Min(1.,FMath::Max(x,y));
                if((R-L)*Len<.5)continue;
                Cuts.Add(L);Cuts.Add(R);Shared.Add({L,R,FMath::Min(E.A.Z,E.B.Z),E.Roof});
            }
            Cuts.Sort();
            for(int k=1;k<Cuts.Num();k++){
                double L=Cuts[k-1],R=Cuts[k],Mid=(L+R)*.5;if(R-L<1.e-7)continue;
                auto A0=U+D*L,B0=U+D*R;
                double Low=Top,High=-DBL_MAX;
                for(auto& H:Shared)if(Mid>H.L&&Mid<H.R){Low=FMath::Min(Low,H.Floor);High=FMath::Max(High,H.Roof);}
                auto Lift=[](FVector Q,double Z){Q.Z=Z;return Q;};
                if(High<=FMath::Min(A0.Z,B0.Z)||Low>=Top)Quad(A0,B0,Lift(B0,Top),Lift(A0,Top));
                else{
                    if(Low>FMath::Min(A0.Z,B0.Z)+6.)Quad(A0,B0,Lift(B0,FMath::Max(Low,B0.Z)),Lift(A0,FMath::Max(Low,A0.Z)));
                    if(High<Top-.2)Quad(Lift(A0,High),Lift(B0,High),Lift(B0,Top),Lift(A0,Top));
                }
            }
        }
    }else{
        TArray<ALandscapeProxy*> Land;
        for(TActorIterator<ALandscapeProxy> It(A->GetWorld());It;++It)Land.Add(*It);
        const auto T=S->GetComponentTransform();
        auto Drape=[&](FVector Q){
            FVector Pt=T.TransformPosition(Q);
            if(!Designed)for(auto* L:Land){
                auto Z=L->GetHeightAtLocation(Pt);
                if(Z.IsSet()){Pt.Z=Z.GetValue();break;}
            }
            Pt.Z+=(A->Layer==TEXT("Street")?22:19);
            return T.InverseTransformPosition(Pt);
        };
        // A wide road must follow the surface across its width, especially near cut banks.
        const int Strips=FMath::Clamp(FMath::CeilToInt(A->SizeCm/50.f),1,FMath::Clamp(150000/P.Num(),1,32));
        const int Stride=Strips+1;
        Json Profile;
        bool Main=A->Layer==TEXT("Street");
        if((Main||A->Layer==TEXT("Alley"))&&P.Num()<12000){
            double L=Main?325.:200.,R=L,Median=160;
            bool Divide=true;
            if(!A->PlanningData.IsEmpty()&&FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(A->PlanningData),Profile)&&Profile){
                double Arc=0;Profile->TryGetNumberField(TEXT("arcAngle"),Arc);
                double SectionVersion=0;Profile->TryGetNumberField(TEXT("sectionVersion"),SectionVersion);
                if(Arc>0||SectionVersion>0){
                    Profile->TryGetNumberField(TEXT("walkL"),L);Profile->TryGetNumberField(TEXT("walkR"),R);
                }
                Profile->TryGetBoolField(TEXT("divide"),Divide);
                Profile->TryGetNumberField(TEXT("median"),Median);
            }
            const Json* Section=nullptr;
            const bool Custom=Profile&&Profile->TryGetObjectField(TEXT("section"),Section)&&Section&&*Section;
            double Gutter=32,CustomMedian=0;
            bool CurbL=true,CurbR=true;
            FString Drain,Curb,Surface;
            if(Custom){
                (*Section)->TryGetNumberField(TEXT("gutter"),Gutter);
                Gutter=FMath::Clamp(Gutter*100.,15.,150.);
                (*Section)->TryGetNumberField(TEXT("median"),CustomMedian);
                CustomMedian=FMath::Clamp(CustomMedian*50.,0.,FMath::Max(0.,A->SizeCm*.5-50.));
                (*Section)->TryGetBoolField(TEXT("curbL"),CurbL);
                (*Section)->TryGetBoolField(TEXT("curbR"),CurbR);
                Drain=Get(*Section,TEXT("drain"));Curb=Get(*Section,TEXT("curb"));Surface=Get(*Section,TEXT("surface"));
            }
            L=FMath::Clamp(L,0.,800.);R=FMath::Clamp(R,0.,800.);
            double Half=A->SizeCm*.5;
            bool Middle=!Main&&Half<=160;
            double Mid=Main&&Divide&&Half>=400?FMath::Clamp(Median*.5,50.,Half-300.):0.;
            const FColor Island(113,131,105);
            if(Graph.Paths.IsEmpty())Graph.Build(A->GetWorld());
            const int* RoadIndex=Graph.Index.Find(A);
            if(!RoadIndex){if(!Exchange)M->ClearAllMeshSections();return;}
            const auto& Path=Graph.Paths[*RoadIndex];
            P.Reset();
            for(auto Pt:Path.P)P.Add(T.InverseTransformPosition(Pt));
            const FColor Asphalt(99,114,126),Stone(202,195,170),Lip(243,229,199),Steel(116,143,150);
            #include "StreetCorners.inl"
            double Distance=0;
            FVector Prev,Side;
            for(int i=0;i<P.Num();i++){
                FVector Center=P[i];
                FVector Normal=FVector::UpVector^(P[FMath::Min(i+1,P.Num()-1)]-P[FMath::Max(0,i-1)]).GetSafeNormal2D();
                if(i&&!Path.Trim[i]){
                    Distance=Path.Dist[i-1];
                    auto Band=[&](double X,double Z,double Y,double H,FColor Tint){
                        auto A0=Prev+Side*X+FVector::UpVector*Z;
                        auto B0=Center+Normal*X+FVector::UpVector*Z;
                        Quad(A0,B0,Center+Normal*Y+FVector::UpVector*H,Prev+Side*Y+FVector::UpVector*H);
                        for(int k=0;k<4;k++)StripColors.Add(Tint);
                    };
                    bool Grate=FMath::Fmod(Distance,1000.)<65.;
                    const bool Crossing=Path.Trim[i-1]||(Path.Trim.IsValidIndex(i+1)&&Path.Trim[i+1]);
                    const bool Inside=Distance>180&&Distance+200<S->GetSplineLength();
                    const FColor Deck=Surface==TEXT("Gravel")?FColor(155,132,100):
                        Surface==TEXT("Paving")?FColor(160,153,145):Asphalt;
                    const double CurbZ=Curb==TEXT("Low")?7.:15.;
                    const double IslandHalf=Inside&&!Crossing?(Custom?CustomMedian:Mid):0.;
                    const bool CenterDrain=Custom?Drain==TEXT("Center"):Middle;
                    // Drainage is infrastructure below the road, without a separate mesh.
                    // A grate replaces part of the top surface and shares exactly the same Z.
                    const double GrateHalf=FMath::Clamp(Gutter*.5,7.5,35.);
                    TArray<double,TInlineAllocator<2>> Grates;
                    if(!Crossing&&Grate){
                        if(CenterDrain)Grates.Add(0.);
                        else {
                            const bool Left=!Custom||Drain==TEXT("Left")||Drain==TEXT("Both sides")||Drain==TEXT("Buried");
                            const bool Right=!Custom||Drain==TEXT("Right")||Drain==TEXT("Both sides")||Drain==TEXT("Buried");
                            if(Left)Grates.Add(-Half+GrateHalf);
                            if(Right)Grates.Add(Half-GrateHalf);
                        }
                    }
                    auto DeckRange=[&](double A0,double A1){
                        double Start=A0;
                        for(const double CenterOfGrate:Grates){
                            const double GrateStart=FMath::Max(Start,CenterOfGrate-GrateHalf);
                            const double GrateEnd=FMath::Min(A1,CenterOfGrate+GrateHalf);
                            if(GrateEnd<=GrateStart)continue;
                            if(GrateStart>Start)Band(Start,0,GrateStart,0,Deck);
                            Band(GrateStart,0,GrateEnd,0,Steel);
                            Start=GrateEnd;
                        }
                        if(Start<A1)Band(Start,0,A1,0,Deck);
                    };
                    if(IslandHalf>1){
                        DeckRange(-Half,-IslandHalf);DeckRange(IslandHalf,Half);
                        Band(-IslandHalf,0,-IslandHalf,15,Lip);
                        Band(-IslandHalf,15,IslandHalf,15,Island);
                        Band(IslandHalf,15,IslandHalf,0,Lip);
                    }else DeckRange(-Half,Half);

                    if(!Crossing)for(int Sign:{-1,1}){
                        const double Walk=Sign<0?L:R;
                        const bool EdgeCurb=Custom?(Sign<0?CurbL:CurbR):Walk>0;
                        double Edge=Sign*Half;
                        if(EdgeCurb){
                            const double Outside=Edge+Sign*15;
                            Band(Edge,0,Curb==TEXT("Chamfered")?Outside:Edge,CurbZ,Lip);
                            if(Curb!=TEXT("Chamfered"))Band(Edge,CurbZ,Outside,CurbZ,Lip);
                            Edge=Outside;
                        }
                        if(Walk>0)Band(Edge,EdgeCurb?CurbZ:0,Edge+Sign*Walk,EdgeCurb?CurbZ:0,Stone);
                    }
                    Distance+=FVector::Dist2D(Center,Prev);
                }
                Prev=Center;Side=Normal;
            }
        }else{
        QuadsOnly=false; V.Reserve(P.Num()*Stride);
        for(int i=0;i<P.Num();i++){
            FVector Tangent=(P[FMath::Min(i+1,P.Num()-1)]-P[FMath::Max(0,i-1)]).GetSafeNormal2D();
            FVector D=(FVector::UpVector^Tangent)*(.5*A->SizeCm);
            for(int j=0;j<=Strips;j++){
                auto Q=P[i]+D*(2.*j/Strips-1.);
                auto Center=Drape(P[i]);
                Q.Z=Center.Z;
                int n=V.Add(Q);
                if(i&&j){
                    int a=n-Stride-1,b=n-1,c=n,d=n-Stride;
                    I.Append({a,c,b,a,d,c,a,b,c,a,c,d});
                }
            }
        }
    }
    }
    if(Exchange){
        const auto T=S->GetComponentTransform();
        Array Points,Indices,Colors;
        Points.Reserve(V.Num()*3);
        for(const auto& Pt:V)HoudiniPoint(Points,T.TransformPosition(Pt));
        if(!QuadsOnly)for(int32 k=0;k+11<I.Num();k+=12)
            for(int32 j=0;j<6;++j)Indices.Add(MakeShared<FJsonValueNumber>(I[k+j]));
        if(StripColors.Num()==V.Num())for(int32 k=0;k<StripColors.Num();k+=4){
            const auto C=StripColors[k];
            Colors.Add(MakeShared<FJsonValueNumber>((int32(C.R)<<16)|(int32(C.G)<<8)|C.B));
        }
        Exchange->SetArrayField(TEXT("points"),MoveTemp(Points));
        Exchange->SetArrayField(TEXT("indices"),MoveTemp(Indices));
        Exchange->SetArrayField(TEXT("colors"),MoveTemp(Colors));
        Exchange->SetBoolField(TEXT("quads"),QuadsOnly);
        return;
    }
    TArray<FVector> Norm;Norm.Init(FVector::UpVector,V.Num());
    static const TMap<FName,FColor> Palette={
        {TEXT("Housing"),FColor(85,191,156)},{TEXT("Market"),FColor(238,117,78)},{TEXT("Park"),FColor(124,186,75)},
        {TEXT("Landmark"),FColor(179,139,220)},{TEXT("Water"),FColor(67,154,230)},{TEXT("Exclude"),FColor(227,87,113)},
        {TEXT("Street"),FColor(240,185,87)},{TEXT("Alley"),FColor(230,204,161)}};
    TArray<FColor> Colors;Colors.Init(Palette.Contains(A->Layer)?Palette[A->Layer]:FColor::White,V.Num());
    if(A->Layer==TEXT("Housing")&&A->PlanningData.Contains(TEXT("\"zoneUse\":\"Luxury\"")))Colors.Init(FColor(230,177,73),V.Num());
    if(StripColors.Num()==V.Num())Colors=MoveTemp(StripColors);
    // The preview material is unlit. Shade each wall independently of level lighting.
    if(!Park&&S->IsClosedLoop() && P.Num()>=3){
        const FVector Sun=FVector(-.6,.8,0);
        for(int i=P.Num();i+3<V.Num();i+=4){
            const FVector Edge=V[i+1]-V[i];
            const FVector Side=(Edge^FVector::UpVector).GetSafeNormal();
            const float Shade=0.28f+0.32f*FMath::Abs(Side|Sun);
            for(int j=0;j<4;j++){
                const int Index=i+j;
                Norm[Index]=Side;
                const FColor Base=Colors[Index];
                const float K=Shade*(j<2?0.65f:1.f);
                Colors[Index]=FColor(Base.R*K,Base.G*K,Base.B*K);
            }
        }
    }
    M->CreateMeshSection(0,V,I,Norm,{},Colors,{},false);
    auto* Mat=LoadObject<UMaterialInterface>(nullptr,TEXT("/Engine/EngineDebugMaterials/VertexColorMaterial.VertexColorMaterial"));
    if(Mat)M->SetMaterial(0,Mat);
}
FString ExportHoudiniLayout(UWorld* W,const FString& Filename)
{
    if(!W)return {};
    FStreetGraph Graph;
    Array Features;
    TArray<Actor*> Actors;
    for(TActorIterator<Actor> It(W);It;++It)Actors.Add(*It);
    Actors.Sort([](const Actor& A,const Actor& B){return A.FeatureId.ToString()<B.FeatureId.ToString();});
    for(auto* A:Actors){
        const auto Layer=A->Layer;
        const bool Road=Layer==TEXT("Street")||Layer==TEXT("Alley")||Layer==TEXT("Avenue");
        const bool Building=Layer==TEXT("Housing")||Layer==TEXT("Market")||Layer==TEXT("Landmark");
        if(!A->ShowVolume||(!Road&&!Building)||(Building&&!A->Path->IsClosedLoop()))continue;
        Json Feature=MakeShared<FJsonObject>();
        Preview(A,Graph,Feature);
        const Array* Points=nullptr;
        if(!Feature->TryGetArrayField(TEXT("points"),Points)||Points->Num()<9)continue;
        Feature->SetStringField(TEXT("id"),A->FeatureId.ToString());
        Feature->SetStringField(TEXT("layer"),Layer.ToString());
        Feature->SetBoolField(TEXT("road"),Road);
        Features.Add(MakeShared<FJsonValueObject>(Feature));
    }
    Json Root=MakeShared<FJsonObject>();
    Root->SetNumberField(TEXT("schema"),1);
    Root->SetStringField(TEXT("map"),Map(W));
    Root->SetArrayField(TEXT("items"),MoveTemp(Features));
    const auto Content=Encode(Root);
    if(!FFileHelper::SaveStringToFile(Content,*Filename,FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM))return {};
    return FString::Printf(TEXT("%08x"),FCrc::StrCrc32(*Content));
}
static Json Snapshot(UWorld* W,TMap<FString,Actor*>& Index,bool Refresh){
    Json Root=MakeShared<FJsonObject>(); Array Items;
    FStreetGraph Graph;
    uint32 NetworkKey=0,HouseKey=0,LargeKey=0;
    // Invalidate old and new neighbourhoods. Oversized footprints use the global fallback.
    TMap<FIntPoint,uint32> Cells;
    auto VisitCells=[](Actor* Feature,auto Visit){
        const auto B=Feature->Path->Bounds.GetBox().ExpandBy(2.);
        const auto Lo=FIntPoint(FMath::FloorToInt(B.Min.X/6400.),FMath::FloorToInt(B.Min.Y/6400.));
        const auto Hi=FIntPoint(FMath::FloorToInt(B.Max.X/6400.),FMath::FloorToInt(B.Max.Y/6400.));
        if(int64(Hi.X)-Lo.X>32||int64(Hi.Y)-Lo.Y>32)return false;
        for(int x=Lo.X;x<=Hi.X;++x)for(int y=Lo.Y;y<=Hi.Y;++y)Visit(FIntPoint(x,y));
        return true;
    };
    if(Refresh)for(TActorIterator<Actor> It(W);It;++It){
        uint32 K=HashCombine(GetTypeHash(It->SizeCm),GetTypeHash(It->Layer));
        for(int i=0;i<It->Path->GetNumberOfSplinePoints();++i)
            K=HashCombine(K,GetTypeHash(It->Path->GetLocationAtSplinePoint(i,ESplineCoordinateSpace::World)));
        K=HashCombine(K,FCrc::StrCrc32(*It->PlanningData));
        K=HashCombine(K,GetTypeHash(It->ShowVolume));
        for(int i=0;i<It->Path->GetNumberOfSplinePoints();++i)
            K=HashCombine(K,GetTypeHash(It->Path->GetTangentAtSplinePoint(i,ESplineCoordinateSpace::World)));
        K=HashCombine(K,GetTypeHash(It->FeatureId));
        if(It->Path->IsClosedLoop()){
            HouseKey^=K;
            if(!VisitCells(*It,[&](FIntPoint C){Cells.FindOrAdd(C)^=K;}))LargeKey^=K;
        }else NetworkKey^=K;
    }
    for(TActorIterator<Actor> It(W);It;++It){
        Actor* A=*It;auto* S=A->Path.Get();
        FString Id=A->FeatureId.ToString();
        Index.Add(Id,A);
        Json F=MakeShared<FJsonObject>();
        F->SetStringField(TEXT("meta"),A->PlanningData);
        F->SetStringField(TEXT("id"),Id);F->SetStringField(TEXT("layer"),A->Layer.ToString());
        F->SetBoolField(TEXT("locked"),A->Locked);F->SetBoolField(TEXT("visible"),A->ShowVolume);
        F->SetBoolField(TEXT("closed"),S->IsClosedLoop());
        F->SetNumberField(TEXT("size"),A->SizeCm);
        bool Curve=false;Array Points;
        for(int k=0;k<S->GetNumberOfSplinePoints();k++){
            auto P=S->GetLocationAtSplinePoint(k,ESplineCoordinateSpace::World);
            Curve|=S->GetSplinePointType(k)!=ESplinePointType::Linear;
            for(double C:{P.X,P.Y,P.Z})Points.Add(MakeShared<FJsonValueNumber>(C));
        }
        F->SetArrayField(TEXT("points"),Points);F->SetBoolField(TEXT("curve"),Curve);
        if(Refresh){
            uint32 Key=FCrc::StrCrc32(*Encode(F));
            uint32 LocalKey=LargeKey;
            if(S->IsClosedLoop()&&!VisitCells(A,[&](FIntPoint C){LocalKey=HashCombine(LocalKey,Cells.FindRef(C));}))LocalKey=HouseKey;
            Key=HashCombine(Key,S->IsClosedLoop()?LocalKey:NetworkKey);
            if(Curve)for(int k=0;k<S->GetNumberOfSplinePoints();k++)Key=HashCombine(Key,GetTypeHash(S->GetTangentAtSplinePoint(k,ESplineCoordinateSpace::World)));
            if(A->PreviewKey!=Key){A->PreviewKey=Key;Preview(A,Graph);GEditor->RedrawLevelEditingViewports();}
        }
        Items.Add(MakeShared<FJsonValueObject>(F));
    }
    Root->SetNumberField(TEXT("schema"),GenesisCore::Schema);Root->SetStringField(TEXT("units"),TEXT("cm"));
    Root->SetArrayField(TEXT("items"),Items);Root->SetStringField(TEXT("map"),Map(W));
    return Root;
}
static FString Revision(const Json& Data){
    // Field iteration and actor traversal order can change without a plan edit.
    // Hash the bridge schema in a fixed order so that History keeps its revisions.
    TArray<Json> Items;
    for(const auto& Value:Data->GetArrayField(TEXT("items")))Items.Add(Value->AsObject());
    Items.Sort([](const Json& A,const Json& B){return Get(A,TEXT("id"))<Get(B,TEXT("id"));});
    uint32 Key=0;
    auto Append=[&](const auto& Value){Key=FCrc::MemCrc32(&Value,sizeof(Value),Key);};
    auto AppendString=[&](const FString& Value){
        Append(Value.Len());
        Key=FCrc::MemCrc32(*Value,Value.Len()*sizeof(TCHAR),Key);
    };
    auto AppendNumber=[&](double Value){Append(Value==0.?0.:Value);};
    AppendString(Get(Data,TEXT("map")));
    for(const Json& F:Items){
        for(const TCHAR* Field:{TEXT("id"),TEXT("layer"),TEXT("meta")})AppendString(Get(F,Field));
        for(const TCHAR* Field:{TEXT("locked"),TEXT("visible"),TEXT("closed"),TEXT("curve")})
            Append(uint8(F->GetBoolField(Field)));
        AppendNumber(F->GetNumberField(TEXT("size")));
        const auto& Points=F->GetArrayField(TEXT("points"));
        Append(Points.Num());
        for(const auto& Point:Points)AppendNumber(Point->AsNumber());
    }
    return FString::Printf(TEXT("%08x"),Key);
}
void RestorePreview(UWorld* W){
    static uint32 Epoch=0;
    static TWeakObjectPtr<UWorld> PreviewWorld;
    if(Epoch==Actor::PreviewEpoch&&PreviewWorld.Get()==W)return;
    Epoch=Actor::PreviewEpoch;PreviewWorld=W;
    FStreetGraph Graph;
    for(TActorIterator<Actor> It(W);It;++It){
        if(!It->ShowVolume||It->Blockout->GetNumSections()||!It->PlanningData.Contains(TEXT("\"zoneUse\":\"Network\"")))continue;
        Preview(*It,Graph);
    }
    if(!Graph.Paths.IsEmpty())GEditor->RedrawLevelEditingViewports();
}
void Publish(UWorld* W,Json State,const FString& Dir,const FString& Session,bool Command){
    Reset(W);
    static double Due=0;
    if(RefreshGradeAt>0&&FPlatformTime::Seconds()>=RefreshGradeAt){
        RefreshGradeAt=0;
        for(TActorIterator<Actor> It(W);It;++It)if(InGradeRefresh(*It))It->PreviewKey=0;
        GradeRefreshRegion=FBox2D(ForceInit);RefreshAllGradePreviews=false;
        Command=true;
    }
    // Avoid allocating a JSON document when idle, even with large plans.
    static uint32 LastKey=0;
    if(Command||Version.IsEmpty()||FPlatformTime::Seconds()>Due){
        uint32 Key=GetTypeHash(W);
        for(TActorIterator<Actor> It(W);It;++It){
            auto* S=It->Path.Get();
            Key=HashCombine(Key,GetTypeHash(It->PlanningData));Key=HashCombine(Key,GetTypeHash(It->FeatureId));Key=HashCombine(Key,GetTypeHash(It->Layer));
            Key=HashCombine(Key,GetTypeHash(It->SizeCm));Key=HashCombine(Key,int(It->ShowVolume)+2*It->Locked+4*S->IsClosedLoop()+8*It->IsSelected());
            for(int i=0;i<S->GetNumberOfSplinePoints();i++){
                Key=HashCombine(Key,GetTypeHash(S->GetLocationAtSplinePoint(i,ESplineCoordinateSpace::World)));
                Key=HashCombine(Key,uint32(S->GetSplinePointType(i)));
                if(S->GetSplinePointType(i)!=ESplinePointType::Linear)Key=HashCombine(Key,GetTypeHash(S->GetTangentAtSplinePoint(i,ESplineCoordinateSpace::World)));
            }
        }
        if(!Command&&!Version.IsEmpty()&&Key==LastKey){Due=FPlatformTime::Seconds()+.32;}
        else{LastKey=Key;
        Due=FPlatformTime::Seconds()+.32;
        TMap<FString,Actor*> Index;
        auto Data=Snapshot(W,Index,true);
        FString Rev=Revision(Data);Array Selected;
        for(FSelectionIterator It(*GEditor->GetSelectedActors());It;++It)if(auto* A=Cast<Actor>(*It))Selected.Add(MakeShared<FJsonValueString>(A->FeatureId.ToString()));
        Data->SetArrayField(TEXT("selected"),Selected);Data->SetStringField(TEXT("rev"),Rev);Data->SetStringField(TEXT("session"),Session);
        FString Enc=Encode(Data);
        if(Last!=Enc){
            FTCHARToUTF8 Utf(*Enc);TArray<uint8> Bytes;Bytes.Append((const uint8*)Utf.Get(),Utf.Length());
            if(Save(Dir,TEXT("plan.json"),Bytes)){Last=Enc;Version=FGuid::NewGuid().ToString();}
        }
    }
    }
    State->SetStringField(TEXT("plan"),Version);State->SetStringField(TEXT("capture"),CaptureId);
    State->SetStringField(TEXT("map"),Map(W));
}
struct FChange{
    GenesisCore::FRecord Record;
    FString Id,Layer,Meta;
    TArray<FVector> P;
    bool Closed=false,Curve=false,Lock=false,Visible=true;
    double Size=0;
};
FString Apply(UWorld* W,const Json& Cmd,const FString& Dir){
    Reset(W);
    auto Op=Get(Cmd,TEXT("op"));
    if(Get(Cmd,TEXT("map"))!=Map(W))return TEXT("Map changed. Try again.");
    if(Op==TEXT("plan.capture")){
        auto* Pick=GEditor->GetSelectedActors()->GetTop<AActor>();
        auto* Spline=Pick?Pick->FindComponentByClass<USplineComponent>():nullptr;
        if(Spline&&Spline->IsClosedLoop()){
            auto Result=Capture(W,Dir);
            if(Result.StartsWith(TEXT("Captured ")))WorkingRegion=FBox2D(ForceInit);
            return Result;
        }
        return Capture(W,Dir,WorkingRegion.bIsValid?&WorkingRegion:nullptr);
    }
    const Json* Payload=nullptr;
    if(!Cmd->TryGetObjectField(TEXT("values"),Payload))return TEXT("Missing plan.");
    auto Data=*Payload;
    TMap<FString,Actor*> Index;
    auto Current=Snapshot(W,Index,false);
    if(Index.Num()!=Current->GetArrayField(TEXT("items")).Num())return TEXT("Duplicate IDs in level. Resolve before editing.");
    int32 Schema=0;
    if(Data->HasField(TEXT("schema"))&&(!Data->TryGetNumberField(TEXT("schema"),Schema)||Schema!=GenesisCore::Schema))return TEXT("Unsupported plan schema.");
    if(Get(Cmd,TEXT("planRev"))!=Revision(Current))return TEXT("Plan changed in Unreal. Retry the edit.");
    TArray<FString> Selection,Remove;
    if(!Data->TryGetStringArrayField(TEXT("selected"),Selection))return TEXT("Missing selection");
    if(Op==TEXT("plan.grade"))return GradeCity(Data,Index);
    if(Op==TEXT("plan.cut"))return TEXT("Use terrain engineering with mountain protection.");
    if(Op==TEXT("plan.patch")){
        bool Reset=false;Data->TryGetBoolField(TEXT("reset"),Reset);
        const Array* Items;
        if(!Data->TryGetArrayField(TEXT("items"),Items)||Items->Num()>4096||!Data->TryGetStringArrayField(TEXT("remove"),Remove))return TEXT("Invalid edit batch.");
        TArray<FChange> Changes;
        TSet<FString> Seen;
        for(auto& K:Remove){
            if(!Index.Contains(K)||(!Reset&&Index[K]->Locked)||Seen.Contains(K))return TEXT("Cannot delete locked or missing items.");
            for(TActorIterator<AGenesisSurface> It(W);It;++It)if(It->SplineSource==Index[K])return TEXT("Detach linked Genesis surfaces before deleting this path.");
            Seen.Add(K);
        }
        for(auto& Entry:*Items){
            const Json* Obj;
            if(!Entry->TryGetObject(Obj))return TEXT("Invalid feature.");
            auto F=*Obj;FChange C;
            C.Meta=Get(F,TEXT("meta"));if(C.Meta.Len()>16000)return TEXT("Metadata too large.");
            C.Id=Get(F,TEXT("id")).ToUpper();C.Layer=Get(F,TEXT("layer"));
            FGuid Guid;
            const Array* Points;
            if(!FGuid::ParseExact(C.Id,EGuidFormats::Digits,Guid)||!Guid.IsValid()||Seen.Contains(C.Id)||C.Layer.IsEmpty()||C.Layer.Len()>40||
               !F->TryGetArrayField(TEXT("points"),Points)||Points->Num()%3||Points->Num()>3072||
               !F->TryGetNumberField(TEXT("size"),C.Size)||!FMath::IsFinite(C.Size)||C.Size<1||C.Size>10000||
               !F->TryGetBoolField(TEXT("closed"),C.Closed)||!F->TryGetBoolField(TEXT("locked"),C.Lock)||
               !F->TryGetBoolField(TEXT("curve"),C.Curve)||!F->TryGetBoolField(TEXT("visible"),C.Visible)||
               Points->Num()<(C.Closed?9:6))return TEXT("Check dimensions, IDs and vertices.");
            Seen.Add(C.Id);
            for(int i=0;i<Points->Num();i+=3){
                FVector P;
                for(int j=0;j<3;j++)if(!(*Points)[i+j]->TryGetNumber(P[j])||!FMath::IsFinite(P[j])||FMath::Abs(P[j])>1.e10)return TEXT("Invalid coordinate.");
                if(C.P.Num()&&FVector::Dist2D(C.P.Last(),P)<1)return TEXT("Overlapping vertices.");
                C.P.Add(P);
            }
            if(C.Closed&&FVector::Dist2D(C.P.Last(),C.P[0])<1)return TEXT("Last vertex repeats the first.");
            if(auto* A=Index.FindRef(C.Id);A&&A->Locked){
                if(C.Lock||Items->Num()!=1||Remove.Num())return TEXT("Unlock this item first.");
                FScopedTransaction Tx(NSLOCTEXT("Genesis","UnlockPlan","Unlock plan item"));
                A->Modify();A->Locked=false;return TEXT("Unlocked.");
            }
            if(!GenesisCore::ValidOutline(C.P,C.Closed))return TEXT("Invalid or crossing outline: ")+C.Id;
            if(!C.Record.Read(C.Meta))return TEXT("Invalid metadata: ")+C.Id;
            Changes.Add(MoveTemp(C));
        }
        bool Automatic=false;Data->TryGetBoolField(TEXT("automatic"),Automatic);
        if(Automatic&&!Remove.IsEmpty())return TEXT("Automatic edits cannot delete features.");
        TSet<FGuid> Roads;
        for(auto& Pair:Index)if(!Seen.Contains(Pair.Key)&&!Pair.Value->Path->IsClosedLoop()&&
            (Pair.Value->Layer==TEXT("Street")||Pair.Value->Layer==TEXT("Alley")))Roads.Add(Pair.Value->FeatureId);
        for(auto& C:Changes)if(!C.Closed&&(C.Layer==TEXT("Street")||C.Layer==TEXT("Alley"))){
            FGuid Id;FGuid::Parse(C.Id,Id);Roads.Add(Id);
        }
        for(auto& C:Changes){
            auto* Existing=Index.FindRef(C.Id);
            if(Automatic&&Existing&&Existing->ManualOverride&&C.Closed)return TEXT("Protected manual parcel: ")+C.Id;
            for(const auto& Road:C.Record.Roads)if(!Roads.Contains(Road))return TEXT("Missing road dependency: ")+C.Id;
        }
        for(auto& Pair:Index)if(!Seen.Contains(Pair.Key))
            for(auto& Road:Pair.Value->RoadDependencies)if(!Roads.Contains(Road))return TEXT("Remove dependent lots first: ")+Pair.Key;
        FScopedTransaction Tx(NSLOCTEXT("Genesis","EditPlan","Genesis city edit"));
        TArray<Actor*> Spawned;
        for(auto& C:Changes){
            Actor* A=Index.FindRef(C.Id);
            if(!A){
                FActorSpawnParameters Params;Params.ObjectFlags|=RF_Transactional;
                A=W->SpawnActor<Actor>(C.P[0],FRotator::ZeroRotator,Params);
                if(!A){
                    for(auto* Temp:Spawned)W->EditorDestroyActor(Temp,true);
                    Tx.Cancel();return TEXT("Spawn failed. Edit discarded.");
                }
                Spawned.Add(A);
                FGuid::Parse(C.Id,A->FeatureId);Index.Add(C.Id,A);
                A->SetActorLabel(TEXT("GP ")+C.Layer+TEXT(" ")+C.Id.Left(6),true);
                A->SetFolderPath(TEXT("Genesis/City Planner"));
            }
        }
        FString GradeResult;
        const Json* Bed=nullptr;
        const Array* TerrainRestore=nullptr;
        if(Data->HasField(TEXT("terrain"))||Data->HasField(TEXT("terrainRestore"))){
            if(Data->HasField(TEXT("terrainRestore")))
                GradeResult=Data->TryGetArrayField(TEXT("terrainRestore"),TerrainRestore)?RestoreRoadTerrain(*TerrainRestore,Index):TEXT("Invalid terrain history");
            else
                GradeResult=Data->TryGetObjectField(TEXT("terrain"),Bed)?GradeCity(*Bed,Index,Get(Data,TEXT("terrainRecord"))):TEXT("Invalid terrain");
            if(!GradeResult.StartsWith(TEXT("Grade |"))){
                for(auto* Temp:Spawned)W->EditorDestroyActor(Temp,true);
                Tx.Cancel();return GradeResult;
            }
        }
        for(auto& C:Changes){
            Actor* A=Index.FindChecked(C.Id);
            A->Modify();
            A->DataVersion=GenesisCore::Schema;++A->FeatureRevision;
            A->RoadDependencies=C.Record.Roads;A->GenerationSeed=C.Record.Seed;
            A->OriginKind=FName(*C.Record.Origin);A->ManualOverride=C.Record.Manual;
            if(C.Record.City.IsValid())A->CityId=C.Record.City;
            if(C.Record.Parent.IsValid())A->ParentId=C.Record.Parent;
            if(!C.Record.Style.IsEmpty())A->Style=FName(*C.Record.Style);
            A->PlanningData=C.Meta;A->Layer=FName(*C.Layer);A->SizeCm=C.Size;A->Locked=C.Lock;A->ShowVolume=C.Visible;
            auto* S=A->Path.Get();S->SetFlags(RF_Transactional);S->Modify();
            bool Rebuild=C.Curve||S->GetNumberOfSplinePoints()!=C.P.Num()||S->IsClosedLoop()!=C.Closed;
            for(int i=0;!Rebuild&&i<C.P.Num();++i)Rebuild=!S->GetLocationAtSplinePoint(i,ESplineCoordinateSpace::World).Equals(C.P[i],.001)||(S->GetSplinePointType(i)!=ESplinePointType::Linear)!=C.Curve;
            if(Rebuild){
                S->SetSplinePoints(C.P,ESplineCoordinateSpace::World,false);
                for(int i=0;i<C.P.Num();i++)S->SetSplinePointType(i,C.Curve?ESplinePointType::CurveClamped:ESplinePointType::Linear,false);
                if(C.Curve){
                    Json Handles;
                    const Array* Tangents=nullptr;
                    if(FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(C.Meta),Handles)&&Handles)
                        Handles->TryGetArrayField(TEXT("handles"),Tangents);
                    int n=C.P.Num();
                    for(int i=0;i<n;++i){
                        auto Prev=C.P[i?i-1:C.Closed?n-1:0];
                        auto Next=C.P[i+1<n?i+1:C.Closed?0:n-1];
                        FVector D=(Next-Prev)*.5;
                        if(Tangents&&Tangents->Num()==n*2){
                            double x,y;
                            if((*Tangents)[2*i]->TryGetNumber(x)&&(*Tangents)[2*i+1]->TryGetNumber(y)&&
                               FMath::Abs(x)<1.e8&&FMath::Abs(y)<1.e8){D.X=x;D.Y=y;}
                        }
                        S->SetTangentAtSplinePoint(i,D,ESplineCoordinateSpace::World,false);
                    }
                }
                S->SetClosedLoop(C.Closed,true);
            }
        }
        if(Remove.Num())GEditor->SelectNone(false,true);
        for(auto& K:Remove){W->EditorDestroyActor(Index[K],true);Index.Remove(K);}
    }else if(Op!=TEXT("plan.select"))return TEXT("Unknown plan command");
    GEditor->SelectNone(false,true);
    for(auto& Id:Selection)if(auto* A=Index.FindRef(Id))GEditor->SelectActor(A,true,false);
    GEditor->NoteSelectionChange();GEditor->RedrawLevelEditingViewports();
    return Op==TEXT("plan.patch")?TEXT("Plan synced to Unreal. Save level to keep changes."):TEXT("Selection synced.");
}
}


