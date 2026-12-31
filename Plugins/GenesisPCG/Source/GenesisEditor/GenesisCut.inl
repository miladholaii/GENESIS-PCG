// Included inside GenesisPlanner. All distances in centimetres.
static FString Cut(const Json& Data,const TArray<FString>& Selection,const TMap<FString,Actor*>& Index){
    ALandscape* Land=CutTarget.Get();
    double Grade,Depth;
    if(!Land||CaptureId.IsEmpty()||Get(Data,TEXT("capture"))!=CaptureId)
        return TEXT("Capture a single loaded Landscape before cutting.");
    if(!Data->TryGetNumberField(TEXT("grade"),Grade)||!(Grade>=1&&Grade<=25)||
       !Data->TryGetNumberField(TEXT("depth"),Depth)||!(Depth>=.1&&Depth<=10))
        return TEXT("Use grade 1-25% and depth 0.1-10 m.");
    const FName Name(TEXT("Genesis Cut"));
    if(Land->GetEditLayer(Name))return TEXT("Genesis Cut already exists. Delete that edit layer and recapture before a new cut.");
    auto* Info=Land->GetLandscapeInfo();
    const auto T=Land->LandscapeActorToWorld();
    const auto Scale=T.GetScale3D();
    if(!Info||Scale.GetMin()<=0||!T.GetRotation().GetUpVector().Equals(FVector::UpVector,.00001))
        return TEXT("Use an upright Landscape with positive scale.");
    const double Step=FMath::Clamp(FMath::Min(Scale.X,Scale.Y),50.,200.);
    Grade/=100;Depth*=100;
    struct FSample{FVector P;double Radius;};
    TArray<FSample> Samples;
    FBox2D Box(ForceInit);
    int Roads=0;
    for(const auto& Pair:Index){
        auto* A=Pair.Value;
        auto* S=A->Path.Get();
        if((!Selection.IsEmpty()&&!Selection.Contains(Pair.Key))||A->Locked||S->IsClosedLoop()||
           (A->Layer!=TEXT("Street")&&A->Layer!=TEXT("Alley")))continue;
        const double Len=S->GetSplineLength();
        if(Len<1||Len>2000000)continue;
        const int N=FMath::CeilToInt(Len/Step);
        if(Samples.Num()+N>50000)return TEXT("Select a smaller road network.");
        int First=Samples.Num();
        for(int i=0;i<=N;i++){
            FVector P=S->GetLocationAtDistanceAlongSpline(Len*i/N,ESplineCoordinateSpace::World);
            if(!InCapture(FVector2D(P))){Samples.SetNum(First);break;}
            auto Z=Land->GetHeightAtLocation(P);
            if(!Z.IsSet()){Samples.SetNum(First);break;}
            P.Z=Z.GetValue();
            Samples.Add({P,A->SizeCm*.5});
        }
        if(Samples.Num()==First)continue;
        ++Roads;
        // Largest cut-only profile satisfying the longitudinal grade along this road.
        auto Lower=[&](int i,int j){
            auto& P=Samples[i].P;auto Q=Samples[j].P;
            P.Z=FMath::Min(P.Z,Q.Z+Grade*FVector::Dist2D(P,Q));
        };
        for(int i=First+1;i<Samples.Num();i++)Lower(i,i-1);
        for(int i=Samples.Num()-2;i>=First;i--)Lower(i,i+1);
        for(int i=First;i<Samples.Num();i++){
            auto& V=Samples[i];FVector2D C(T.InverseTransformPosition(V.P));
            FVector2D R((V.Radius+250)/FMath::Min(Scale.X,Scale.Y));
            Box+=C-R;Box+=C+R;
        }
    }
    if(!Roads)return TEXT("Select unlocked roads inside the capture, or clear selection for all roads.");
    int X,Y,U,V;
    if(!Info->GetLandscapeExtent(X,Y,U,V))return TEXT("No Landscape extent.");
    X=FMath::Max(X,FMath::FloorToInt(Box.Min.X));Y=FMath::Max(Y,FMath::FloorToInt(Box.Min.Y));
    U=FMath::Min(U,FMath::CeilToInt(Box.Max.X));V=FMath::Min(V,FMath::CeilToInt(Box.Max.Y));
    int W=U-X+1,H=V-Y+1;
    if(W<1||H<1||int64(W)*H>4194304)return TEXT("Select a smaller area (up to 4M vertices).");
    TArray<double> Bed;Bed.Init(DBL_MAX,W*H);
    TArray<uint8> Core;Core.Init(0,W*H);
    int64 Work=0;
    for(auto& S:Samples){
        FVector C=T.InverseTransformPosition(S.P);
        double R=S.Radius+200;
        int rx=FMath::CeilToInt(R/Scale.X),ry=FMath::CeilToInt(R/Scale.Y);
        if((Work+=int64(2*rx+1)*(2*ry+1))>30000000)return TEXT("Select fewer or narrower roads.");
        for(int j=FMath::Max(Y,FMath::RoundToInt(C.Y)-ry);j<=FMath::Min(V,FMath::RoundToInt(C.Y)+ry);j++)
        for(int i=FMath::Max(X,FMath::RoundToInt(C.X)-rx);i<=FMath::Min(U,FMath::RoundToInt(C.X)+rx);i++){
            double Dist=FVector2D((i-C.X)*Scale.X,(j-C.Y)*Scale.Y).Size();
            if(Dist>=R)continue;
            int k=(j-Y)*W+i-X;
            if(Dist<=S.Radius)Core[k]=1;
            double Shoulder=FMath::Max(0.,Dist-S.Radius);
            Bed[k]=FMath::Min(Bed[k],S.P.Z+Grade*Dist+Shoulder*Depth/200.);
        }
    }
    // Carry the cut across intersecting carriageways before applying the depth cap.
    // The lower envelope is continuous along connected grid edges, including bends.
    struct FFront { double Z; int K; bool operator<(const FFront& B) const{return Z<B.Z;} };
    TArray<FFront> Heap;
    for(int k=0;k<Bed.Num();k++){
        if(!Core[k])continue;
        FVector P=T.TransformPosition(FVector(X+k%W,Y+k/W,0));
        if(!InCapture(FVector2D(P))){Core[k]=0;continue;}
        Heap.Add({Bed[k],k});
    }
    Heap.Heapify();
    while(Heap.Num()){
        FFront F;Heap.HeapPop(F,EAllowShrinking::No);
        if(F.Z>Bed[F.K])continue;
        const int x=F.K%W,y=F.K/W;
        for(int v=-1;v<=1;v++)for(int u=-1;u<=1;u++){
            if(x+u<0||x+u>=W||y+v<0||y+v>=H||(!u&&!v))continue;
            int k=F.K+v*W+u;
            if(!Core[k])continue;
            double NewZ=F.Z+Grade*FVector2D(u*Scale.X,v*Scale.Y).Size();
            if(NewZ<Bed[k]){Bed[k]=NewZ;Heap.HeapPush(FFront{NewZ,k});}
        }
    }
    TArray<uint16> Delta;Delta.Init(32768,W*H);
    int Count=0,Limited=0;double Volume=0;
    for(int k=0;k<Bed.Num();k++){
        if(Bed[k]==DBL_MAX)continue;
        FVector P=T.TransformPosition(FVector(X+k%W,Y+k/W,0));
        if(!InCapture(FVector2D(P)))continue;
        auto Z=Land->GetHeightAtLocation(P);
        if(!Z.IsSet())continue;
        double D=Z.GetValue()-Bed[k];
        if(D<1)continue;
        if(D>Depth)Limited++;
        int Steps=FMath::Min(32767,FMath::FloorToInt(FMath::Min(D,Depth)*128/Scale.Z));
        if(Steps<=0)continue;
        Delta[k]-=Steps;Count++;Volume+=Steps*Scale.Z/128*Scale.X*Scale.Y/1.e6;
    }
    if(!Count)return TEXT("No cut needed at this grade and terrain resolution.");
    FScopedTransaction Tx(NSLOCTEXT("Genesis","Cut","Genesis road excavation"));
    Land->Modify();
    const int Layer=Land->CreateLayer(Name);
    if(Layer==INDEX_NONE)return TEXT("Cannot add a Landscape edit layer.");
    {
        FLandscapeEditDataInterface Edit(Info,Land->GetEditLayer(Layer)->GetGuid());
        Edit.SetHeightData(X,Y,U,V,Delta.GetData(),0,false);
        Edit.Flush();
    }
    Land->RequestLayersContentUpdateForceAll(ELandscapeLayerUpdateMode::Update_Heightmap_All,true);
    Land->ForceLayersFullUpdate();
    Land->MarkPackageDirty();
    for(auto& Pair:Index)Pair.Value->PreviewKey=0;
    CaptureId.Reset();
    return FString::Printf(TEXT("Genesis Cut | %d roads | %d vertices | ~%.1f m3 | %d depth limited. Recapture terrain."),Roads,Count,Volume,Limited);
}
