// Read an additive edit layer separately. Each pass recomputes from the underlying height.
static double RefreshGradeAt=0;
static FBox2D GradeRefreshRegion(ForceInit);
static bool RefreshAllGradePreviews=false;
static const FName GradeName(TEXT("Genesis Grade 07"));
struct FGradeGrid {
    int X=0,Y=0,W=0,H=0;
    FTransform T;
    TArray<uint16> Old,Base;
    ULandscapeEditLayerBase* Layer=nullptr;
    FString Init(ALandscape* L,FName TargetLayer=GradeName,const FBox2D* Region=nullptr){
        if(!L||!L->GetLandscapeInfo())return TEXT("Capture a single Landscape.");
        T=L->LandscapeActorToWorld();
        if(T.GetScale3D().GetMin()<.01||!T.GetRotation().GetUpVector().Equals(FVector::UpVector,.0001))return TEXT("Requires upright positive-scale terrain.");
        int U,V;auto* Info=L->GetLandscapeInfo();
        if(!Info->GetLandscapeExtent(X,Y,U,V))return TEXT("Load the terrain cells.");
        if(Region){
            FBox2D Local(ForceInit);
            for(int Corner=0;Corner<4;++Corner)
                Local+=FVector2D(T.InverseTransformPosition(FVector(Corner&1?Region->Min.X:Region->Max.X,
                    Corner&2?Region->Min.Y:Region->Max.Y,T.GetLocation().Z)));
            X=FMath::Max(X,FMath::FloorToInt(Local.Min.X)-1);
            Y=FMath::Max(Y,FMath::FloorToInt(Local.Min.Y)-1);
            U=FMath::Min(U,FMath::CeilToInt(Local.Max.X)+1);
            V=FMath::Min(V,FMath::CeilToInt(Local.Max.Y)+1);
        }
        W=U-X+1;H=V-Y+1;
        if(W<2||H<2||int64(W)*H>4194304)return TEXT("Grade supports up to 4M loaded terrain vertices.");
        Layer=L->GetEditLayer(TargetLayer);
        if(Layer&&(!Layer->IsVisible()||Layer->IsLocked()||!FMath::IsNearlyEqual(Layer->GetAlphaForTargetType(ELandscapeToolTargetType::Heightmap),1.f)))
            return FString::Printf(TEXT("Enable %s, unlock it and set alpha to 1."),*TargetLayer.ToString());
        Old.Init(32768,W*H);Base.Init(32768,W*H);
        if(Layer){
            if(!L->Tags.Contains(FName(*(TEXT("GenesisGrade_")+Layer->GetGuid().ToString()))))return TEXT("Reserved layer name in use.");
            FLandscapeEditDataInterface Read(Info,Layer->GetGuid(),false);
            Read.GetHeightDataFast(X,Y,U,V,Old.GetData(),W);
        }
        FLandscapeEditDataInterface Combined(Info,FGuid(),false);
        Combined.GetHeightDataFast(X,Y,U,V,Base.GetData(),W);
        for(int i=0;i<Base.Num();i++)Base[i]=uint16(FMath::Clamp(int(Base[i])-int(Old[i])+32768,0,65535));
        return {};
    }
    double WorldZ(int i)const{return T.GetLocation().Z+(int(Base[i])-32768)*T.GetScale3D().Z/128.;}
    double Natural(FVector2D P,double Default)const{
        if(!Layer||!Base.Num())return Default;
        auto A=T.InverseTransformPosition(FVector(P,0));
        double x=A.X-X,y=A.Y-Y;
        if(x<0||y<0||x>W-1||y>H-1)return Default;
        int u=FMath::Min(W-2,int(x)),v=FMath::Min(H-2,int(y)),k=v*W+u;
        return FMath::Lerp(FMath::Lerp(WorldZ(k),WorldZ(k+1),x-u),FMath::Lerp(WorldZ(k+W),WorldZ(k+W+1),x-u),y-v);
    }
};
struct FRoadTerrainSample { int32 Index; uint16 Before,After; };
struct FRoadTerrainRecord {
    TWeakObjectPtr<ALandscape> Landscape;
    FBox2D Bounds;
    FIntRect Grid;
    TArray<FRoadTerrainSample> Samples;
};
static TMap<FString,FRoadTerrainRecord> RoadTerrainHistory;
static TArray<FString> RoadTerrainOrder;

static bool InGradeRefresh(const Actor* Feature){
    if(RefreshAllGradePreviews)return true;
    const FBox Bounds=Feature->Path->Bounds.GetBox().ExpandBy(Feature->SizeCm*.5+850.);
    return GradeRefreshRegion.Intersect(FBox2D(FVector2D(Bounds.Min),FVector2D(Bounds.Max)));
}

static void WriteGrade(ALandscape* L,const FGradeGrid& G,const TArray<uint16>& Delta,const TMap<FString,Actor*>& Index,bool Local){
    FIntRect EditRect(0,0,G.W-1,G.H-1);
    if(Local){
        EditRect=FIntRect(G.W,G.H,-1,-1);
        for(int32 i=0;i<Delta.Num();++i)if(Delta[i]!=G.Old[i]){
            const FIntPoint P(i%G.W,i/G.W);
            EditRect.Min=EditRect.Min.ComponentMin(P);
            EditRect.Max=EditRect.Max.ComponentMax(P);
        }
        if(EditRect.Max.X<0)return;
        for(int32 Corner=0;Corner<4;++Corner)
            GradeRefreshRegion+=FVector2D(G.T.TransformPosition(FVector(
                G.X+(Corner&1?EditRect.Min.X:EditRect.Max.X),G.Y+(Corner&2?EditRect.Min.Y:EditRect.Max.Y),0)));
        GradeRefreshRegion=GradeRefreshRegion.ExpandBy(FMath::Max(G.T.GetScale3D().X,G.T.GetScale3D().Y)*2.);
    }else RefreshAllGradePreviews=true;
    {
        FLandscapeEditDataInterface Edit(L->GetLandscapeInfo(),G.Layer->GetGuid());
        Edit.SetHeightData(G.X+EditRect.Min.X,G.Y+EditRect.Min.Y,G.X+EditRect.Max.X,G.Y+EditRect.Max.Y,
            Delta.GetData()+EditRect.Min.Y*G.W+EditRect.Min.X,G.W,false);
        Edit.Flush();
    }
    L->RequestLayersContentUpdateForceAll(ELandscapeLayerUpdateMode::Update_Heightmap_All,true);
    L->ForceLayersFullUpdate();L->MarkPackageDirty();
    for(auto& Pair:Index)if(InGradeRefresh(Pair.Value))Pair.Value->PreviewKey=0;
    RefreshGradeAt=FPlatformTime::Seconds()+1.5;
}

static FString RestoreRoadTerrain(const Array& Commands,const TMap<FString,Actor*>& Index){
    if(Commands.IsEmpty()||Commands.Num()>100)return TEXT("Invalid road terrain history.");
    auto* L=CutTarget.Get();
    FGradeGrid G;
    const FString Error=G.Init(L,GradeName,&CutBounds);
    if(!Error.IsEmpty())return Error;
    auto Delta=G.Old;
    for(const auto& Command:Commands){
        const Json* Step=nullptr;
        bool Redo=false;
        if(!Command->TryGetObject(Step)||!Step||!(*Step)->TryGetBoolField(TEXT("redo"),Redo))
            return TEXT("Invalid road terrain history.");
        const auto* Record=RoadTerrainHistory.Find(Get(*Step,TEXT("id")));
        if(!Record||Record->Landscape.Get()!=L||Record->Bounds.Min!=CutBounds.Min||Record->Bounds.Max!=CutBounds.Max||
            Record->Grid!=FIntRect(G.X,G.Y,G.X+G.W,G.Y+G.H))
            return TEXT("Road terrain history needs the original landscape and capture area.");
        for(const auto& Sample:Record->Samples){
            if(Delta[Sample.Index]!=(Redo?Sample.Before:Sample.After))
                return TEXT("The grading layer changed after this road edit. Restore that terrain edit first.");
            Delta[Sample.Index]=Redo?Sample.After:Sample.Before;
        }
    }
    if(Delta!=G.Old){
        if(!G.Layer)return TEXT("The road grading layer is missing.");
        L->Modify();
        WriteGrade(L,G,Delta,Index,true);
    }
    return TEXT("Grade | terrain history restored");
}

static FString GradeCity(const Json& Data,const TMap<FString,Actor*>& Index,const FString& TerrainRecord={}){
    if(!FApp::CanEverRender()||FParse::Param(FCommandLine::Get(),TEXT("nullrhi")))return TEXT("Grading requires a rendering editor. Restart without NullRHI.");
    auto* L=CutTarget.Get();
    if(!L||CaptureId.IsEmpty()||Get(Data,TEXT("capture"))!=CaptureId)return TEXT("Capture terrain first.");
    double CutM,FillM;
    const Array* Values=nullptr;
    int32 NX=0,NY=0;
    if(!Data->TryGetNumberField(TEXT("cut"),CutM)||!(CutM>=0&&CutM<=25)||
       !Data->TryGetNumberField(TEXT("fill"),FillM)||!(FillM>=0&&FillM<=25)||
       !Data->TryGetNumberField(TEXT("nx"),NX)||NX<2||NX>513||
       !Data->TryGetNumberField(TEXT("ny"),NY)||NY<2||NY>513||
       !Data->TryGetArrayField(TEXT("bed"),Values)||Values->Num()!=NX*NY)return TEXT("Invalid prepared terrain.");
    TArray<double> Z;
    for(const auto& V:*Values){
        double H;
        if(!V->TryGetNumber(H)||!FMath::IsFinite(H)||FMath::Abs(H)>1.e11)return TEXT("Invalid elevation.");
        Z.Add(H);
    }
    bool Sculpt=false;
    Data->TryGetBoolField(TEXT("sculpt"),Sculpt);
    const FName TargetLayer=Sculpt?FName(TEXT("Genesis Sculpt 081")):GradeName;
    FGradeGrid G;FString Error=G.Init(L,TargetLayer,&CutBounds);if(!Error.IsEmpty())return Error;
    const auto Scale=G.T.GetScale3D();
    const int W=G.W,H=G.H;
    TArray<int32> Protection;
    FString Encoded;
    const int32 Stride=NX+1;
    if(Data->TryGetStringField(TEXT("gaeaProtection"),Encoded)){
        TArray<uint8> Samples;
        if(Encoded.Len()>(NX*NY+2)/3*4||!FBase64::Decode(Encoded,Samples)||Samples.Num()!=NX*NY)
            return TEXT("Invalid Gaea protection mask.");
        Protection.Init(0,Stride*(NY+1));
        for(int32 Row=0;Row<NY;++Row)for(int32 Column=0;Column<NX;++Column){
            const int32 K=(Row+1)*Stride+Column+1;
            Protection[K]=(Samples[Row*NX+Column]!=0)+Protection[K-1]+Protection[K-Stride]-Protection[K-Stride-1];
        }
    }
    const auto XStep=G.T.TransformVector(FVector(1,0,0));
    const auto YStep=G.T.TransformVector(FVector(0,1,0));
    const auto RegionSize=CutBounds.GetSize();
    // A native Landscape vertex also affects adjacent interpolated positions.
    // Protect its whole support when a detailed mask overlaps a coarse quad.
    const double GuardX=(FMath::Abs(XStep.X)+FMath::Abs(YStep.X))*(NX-1)/RegionSize.X;
    const double GuardY=(FMath::Abs(XStep.Y)+FMath::Abs(YStep.Y))*(NY-1)/RegionSize.Y;
    auto AffectsProtection=[&](double U,double V){
        if(Protection.IsEmpty())return false;
        const int32 Left=FMath::Clamp(FMath::FloorToInt(U-GuardX),0,NX-1);
        const int32 Right=FMath::Clamp(FMath::CeilToInt(U+GuardX)+1,1,NX);
        const int32 Top=FMath::Clamp(FMath::FloorToInt(V-GuardY),0,NY-1);
        const int32 Bottom=FMath::Clamp(FMath::CeilToInt(V+GuardY)+1,1,NY);
        return Protection[Bottom*Stride+Right]-Protection[Top*Stride+Right]
            -Protection[Bottom*Stride+Left]+Protection[Top*Stride+Left]>0;
    };
    auto Delta=G.Old;double CutV=0,FillV=0;int Limit=0,Changed=0;
    for(int k=0;k<W*H;k++){
        FVector2D R(G.T.TransformPosition(FVector(G.X+k%W,G.Y+k/W,0)));
        if(!InCapture(R))continue;
        FVector2D UV=(R-CutBounds.Min)/CutBounds.GetSize();
        double U=UV.X*(NX-1),V=UV.Y*(NY-1);
        if(AffectsProtection(U,V))continue;
        int X=FMath::Clamp(FMath::FloorToInt(U),0,NX-2),Y=FMath::Clamp(FMath::FloorToInt(V),0,NY-2);
        int N=X+NX*Y;
        // Protected vertices never contribute to a new elevation, including at the mask edge.
        if(FMath::Min(FMath::Min(Z[N],Z[N+1]),FMath::Min(Z[N+NX],Z[N+NX+1]))< -1.e10)continue;
        double Target=FMath::Lerp(FMath::Lerp(Z[N],Z[N+1],U-X),FMath::Lerp(Z[N+NX],Z[N+NX+1],U-X),V-Y);
        double D=Target-G.WorldZ(k);
        double Cap=FMath::Clamp(D,-100*CutM,100*FillM);
        if(FMath::Abs(D-Cap)>.1)Limit++;
        int Steps=FMath::Clamp(FMath::TruncToInt(Cap*128./Scale.Z),-int(G.Base[k]),65535-int(G.Base[k]));
        Steps=FMath::Clamp(Steps,-32768,32767);
        Delta[k]=32768+Steps;
        (Steps<0?CutV:FillV)+=FMath::Abs(Steps)*Scale.X*Scale.Y*Scale.Z/128.e6;
        if(FMath::Abs(int(Delta[k])-int(G.Old[k]))>1)Changed++;
    }
    if(Changed){
        FScopedTransaction Tx(NSLOCTEXT("Genesis","GradeCity","Genesis road grading"));
        L->Modify();
        if(!G.Layer){
            int Slot=L->CreateLayer(TargetLayer);
            if(Slot==INDEX_NONE)return TEXT("Cannot add edit layer.");
            G.Layer=L->GetEditLayer(Slot);
            L->Tags.AddUnique(FName(*(TEXT("GenesisGrade_")+G.Layer->GetGuid().ToString())));
        }
        WriteGrade(L,G,Delta,Index,!TerrainRecord.IsEmpty());
    }
    if(!TerrainRecord.IsEmpty()){
        FRoadTerrainRecord Record{L,CutBounds,FIntRect(G.X,G.Y,G.X+W,G.Y+H),{}};
        if(Changed)for(int32 i=0;i<Delta.Num();++i)
            if(Delta[i]!=G.Old[i])Record.Samples.Add({i,G.Old[i],Delta[i]});
        RoadTerrainHistory.Add(TerrainRecord,MoveTemp(Record));
        RoadTerrainOrder.Add(TerrainRecord);
        if(RoadTerrainOrder.Num()>100){
            RoadTerrainHistory.Remove(RoadTerrainOrder[0]);
            RoadTerrainOrder.RemoveAt(0);
        }
    }
    return FString::Printf(TEXT("Grade | cut %.1f m3 | fill %.1f m3 | %d limited | %d changed"),CutV,FillV,Limit,Changed);
}
