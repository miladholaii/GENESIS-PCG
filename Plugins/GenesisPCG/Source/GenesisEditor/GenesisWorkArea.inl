class SGenesisAreaMap final : public SLeafWidget
{
#if WITH_DEV_AUTOMATION_TESTS
    friend class FGenesisTerrainOverviewTest;
#endif
    FBox2D WorldBounds{ForceInit};
    FBox2D Selected{ForceInit};
    FVector2D Start;
    TWeakObjectPtr<UWorld> PreviewWorld;
    TArray<GenesisPlanner::FOverviewTile> Tiles;
    TArray<float> Heights;
    FIntPoint Grid{0,0};
    int32 SampleIndex=0,ValidSamples=0;
    float Low=0,High=0;
    TSharedPtr<FActiveTimerHandle> Sampling;
    TStrongObjectPtr<UTexture2D> TerrainImage;
    TStrongObjectPtr<ULineBatchComponent> Outline;
    FSlateBrush TerrainBrush;
    bool bShowSelection=true;

    void ClearOutline(){
        if(Outline.IsValid())Outline->DestroyComponent();
        Outline.Reset();
    }

    void UpdateOutline(){
        auto* W=PreviewWorld.Get();
        if(!W||!bShowSelection)return;
        if(!Selected.bIsValid||Selected.GetSize().GetMin()<=0.){ClearOutline();return;}
        if(!Outline.IsValid()){
            Outline.Reset(NewObject<ULineBatchComponent>(W,NAME_None,RF_Transient));
            Outline->RegisterComponentWithWorld(W);
        }
        Outline->Flush();
        auto At=[&](FVector2D P){
            double Z=ValidSamples?Low:0.;
            if(ValidSamples){
                const FVector2D T=(P-WorldBounds.Min)/WorldBounds.GetSize();
                const int32 X=FMath::Clamp(FMath::RoundToInt(T.X*(Grid.X-1)),0,Grid.X-1);
                const int32 Y=FMath::Clamp(FMath::RoundToInt(T.Y*(Grid.Y-1)),0,Grid.Y-1);
                const float Height=Heights[Y*Grid.X+X];
                if(FMath::IsFinite(Height))Z=Height;
            }
            return FVector(P,Z+150.);
        };
        const FVector2D A=Selected.Min,B=Selected.Max;
        const FVector2D Ring[]={A,{B.X,A.Y},B,{A.X,B.Y}};
        TArray<FBatchedLine> Edges;
        for(int32 Side=0;Side<4;++Side){
            FVector Last=At(Ring[Side]);
            for(int32 Part=1;Part<=24;++Part){
                const FVector Next=At(FMath::Lerp(Ring[Side],Ring[(Side+1)%4],Part/24.));
                Edges.Emplace(Last,Next,FStyleColors::AccentBlue.GetSpecifiedColor(),-1.f,4.f,SDPG_Foreground);
                Last=Next;
            }
        }
        Outline->DrawLines(Edges);
        GEditor->RedrawLevelEditingViewports();
    }

    EActiveTimerReturnType SampleTerrain(double, float){
        const double Deadline=FPlatformTime::Seconds()+.002;
        for(int32 Count=0;SampleIndex<Heights.Num()&&Count<384;++Count,++SampleIndex){
            if(Count>0&&FPlatformTime::Seconds()>Deadline)break;
            const FVector2D UV(double(SampleIndex%Grid.X)/(Grid.X-1),double(SampleIndex/Grid.X)/(Grid.Y-1));
            const FVector2D P=WorldBounds.Min+WorldBounds.GetSize()*UV;
            for(const auto& Tile:Tiles){
                const auto* Proxy=Tile.Proxy.Get();
                if(!Proxy||!Tile.Bounds.IsInsideOrOn(P))continue;
                auto Z=Proxy->GetHeightAtLocation(FVector(P,0));
                if(!Z.IsSet())Z=Proxy->GetHeightAtLocation(FVector(FMath::Lerp(P,Tile.Bounds.GetCenter(),.000001),0));
                if(!Z.IsSet()||!FMath::IsFinite(*Z))continue;
                Heights[SampleIndex]=*Z;
                if(ValidSamples++==0)Low=High=*Z;
                Low=FMath::Min(Low,*Z);High=FMath::Max(High,*Z);
                break;
            }
        }
        if(SampleIndex<Heights.Num())return EActiveTimerReturnType::Continue;
        Sampling.Reset();
        if(ValidSamples){
            TArray<FColor> Image;
            Image.Reserve(Heights.Num());
            const float Range=FMath::Max(1.f,High-Low);
            for(int32 I=0;I<Heights.Num();++I){
                const float H=Heights[I];
                if(!FMath::IsFinite(H)){Image.Emplace(22,22,22);continue;}
                auto HeightAt=[&](int32 J){return Heights.IsValidIndex(J)&&FMath::IsFinite(Heights[J])?Heights[J]:H;};
                const float Light=FMath::Clamp((HeightAt(I>=Grid.X?I-Grid.X:I)-HeightAt(I%Grid.X?I-1:I))/Range,-.14f,.14f);
                const float Value=FMath::Clamp(.2f+.68f*(H-Low)/Range+Light,.12f,.96f);
                const uint8 Gray=FMath::RoundToInt(Value*255);
                Image.Emplace(Gray,Gray,Gray);
            }
            TerrainImage.Reset(UTexture2D::CreateTransient(Grid.X,Grid.Y,PF_B8G8R8A8,NAME_None,
                TConstArrayView64<uint8>(reinterpret_cast<const uint8*>(Image.GetData()),int64(Image.Num())*sizeof(FColor))));
            if(TerrainImage.IsValid()){
                TerrainImage->UpdateResource();
                TerrainBrush.SetResourceObject(TerrainImage.Get());
                TerrainBrush.DrawAs=ESlateBrushDrawType::Image;
                TerrainBrush.ImageSize=FVector2D(Grid);
            }
            UpdateOutline();
        }
        Invalidate(EInvalidateWidgetReason::Paint);
        return EActiveTimerReturnType::Stop;
    }

    FBox2D Canvas(const FGeometry& G) const
    {
        const FVector2D Space=G.GetLocalSize()-FVector2D(12,12);
        const auto WorldSize=WorldBounds.GetSize();
        if(!WorldBounds.bIsValid||WorldSize.GetMin()<=0||Space.GetMin()<=0)return FBox2D(ForceInit);
        const double Scale=FMath::Min(Space.X/WorldSize.X,Space.Y/WorldSize.Y);
        const auto Size=WorldSize*Scale;
        const auto Offset=(G.GetLocalSize()-Size)/2;
        return FBox2D(Offset,Offset+Size);
    }

    FVector2D ToWorld(const FGeometry& G,const FPointerEvent& E) const
    {
        const auto Box=Canvas(G);
        const auto P=(G.AbsoluteToLocal(E.GetScreenSpacePosition())-Box.Min)/Box.GetSize();
        return WorldBounds.Min+WorldBounds.GetSize()*FVector2D(FMath::Clamp(P.X,0.,1.),FMath::Clamp(P.Y,0.,1.));
    }

public:
    SLATE_BEGIN_ARGS(SGenesisAreaMap) {} SLATE_END_ARGS()
    void Construct(const FArguments&){
        FEditorDelegates::OnMapOpened.AddSP(this,&SGenesisAreaMap::OnMapOpened);
    }
    ~SGenesisAreaMap(){ClearOutline();FEditorDelegates::OnMapOpened.RemoveAll(this);}
    void ShowSelection(bool bVisible){
        bShowSelection=bVisible;
        if(bVisible)UpdateOutline();
        else ClearOutline();
    }
    void OnMapOpened(const FString&,bool){Refresh(GEditor->GetEditorWorldContext().World());}
    void Refresh(UWorld* W)
    {
        ClearOutline();
        if(Sampling){UnRegisterActiveTimer(Sampling.ToSharedRef());Sampling.Reset();}
        PreviewWorld=W;
        WorldBounds=GenesisPlanner::LandscapeOverview(W,Tiles);
        TerrainBrush.SetResourceObject(nullptr);
        TerrainImage.Reset();
        Selected=FBox2D(ForceInit);
        SampleIndex=ValidSamples=0;
        Heights.Reset();
        if(WorldBounds.bIsValid&&WorldBounds.GetSize().GetMin()>0.){
            const auto Size=WorldBounds.GetSize();
            constexpr int32 Resolution=144;
            Grid=FIntPoint(FMath::Max(2,FMath::RoundToInt(Resolution*Size.X/Size.GetMax())),
                           FMath::Max(2,FMath::RoundToInt(Resolution*Size.Y/Size.GetMax())));
            Heights.Init(std::numeric_limits<float>::quiet_NaN(),Grid.X*Grid.Y);
            Sampling=RegisterActiveTimer(0.f,FWidgetActiveTimerDelegate::CreateSP(this,&SGenesisAreaMap::SampleTerrain));
        }
        Invalidate(EInvalidateWidgetReason::Paint);
    }
    FBox2D Region() const { return Selected; }
    FText Summary() const
    {
        if(!WorldBounds.bIsValid)return LOCTEXT("AreaNoLand","Load a Landscape.");
        if(Sampling)return LOCTEXT("AreaGenerating","Reading terrain…");
        if(!ValidSamples)return LOCTEXT("AreaNoHeight","Load terrain cells and refresh.");
        const auto Size=(Selected.bIsValid?Selected:WorldBounds).GetSize()/100.;
        return FText::FromString(FString::Printf(TEXT("%s %.0f × %.0f m"),Selected.bIsValid?TEXT("Selected area:"):TEXT("Landscape"),Size.X,Size.Y));
    }
    FVector2D ComputeDesiredSize(float) const override { return FVector2D(290,200); }
    int32 OnPaint(const FPaintArgs&,const FGeometry& G,const FSlateRect&,FSlateWindowElementList& Out,int32 Layer,
        const FWidgetStyle&,bool) const override
    {
        const auto* Brush=FAppStyle::GetBrush("WhiteBrush");
        FSlateDrawElement::MakeBox(Out,Layer,G.ToPaintGeometry(),Brush,ESlateDrawEffect::None,FStyleColors::Recessed.GetSpecifiedColor());
        const auto Box=Canvas(G);
        if(!Box.bIsValid)return Layer;
        auto Draw=[&](FBox2D R,int32 Order,FLinearColor Color){
            FSlateDrawElement::MakeBox(Out,Layer+Order,
                G.ToPaintGeometry(FVector2f(R.GetSize()),FSlateLayoutTransform(FVector2f(R.Min))),Brush,ESlateDrawEffect::None,Color);
        };
        if(TerrainImage.IsValid())FSlateDrawElement::MakeBox(Out,Layer+1,
            G.ToPaintGeometry(FVector2f(Box.GetSize()),FSlateLayoutTransform(FVector2f(Box.Min))),&TerrainBrush);
        else Draw(Box,1,FStyleColors::Panel.GetSpecifiedColor());
        if(Selected.bIsValid){
            auto Project=[&](FVector2D P){return Box.Min+(P-WorldBounds.Min)/WorldBounds.GetSize()*Box.GetSize();};
            const auto A=Project(Selected.Min),B=Project(Selected.Max);
            const FLinearColor Highlight=FStyleColors::AccentBlue.GetSpecifiedColor();
            Draw(FBox2D(A,B),3,Highlight.CopyWithNewOpacity(.20f));
            TArray<FVector2D> Line{A,FVector2D(B.X,A.Y),B,FVector2D(A.X,B.Y),A};
            FSlateDrawElement::MakeLines(Out,Layer+4,G.ToPaintGeometry(),Line,ESlateDrawEffect::None,Highlight,true,1.5f);
        }
        return Layer+4;
    }
    FReply OnMouseButtonDown(const FGeometry& G,const FPointerEvent& E) override
    {
        const auto Box=Canvas(G);
        if(E.GetEffectingButton()!=EKeys::LeftMouseButton||!TerrainImage.IsValid()||
           !Box.bIsValid||!Box.IsInsideOrOn(G.AbsoluteToLocal(E.GetScreenSpacePosition())))return FReply::Unhandled();
        Start=ToWorld(G,E);Selected=FBox2D(Start,Start);
        ClearOutline();
        Invalidate(EInvalidateWidgetReason::Paint);
        return FReply::Handled().CaptureMouse(SharedThis(this));
    }
    FReply OnMouseMove(const FGeometry& G,const FPointerEvent& E) override
    {
        if(!HasMouseCapture()||!Canvas(G).bIsValid)return FReply::Unhandled();
        Selected=FBox2D(Start,Start);Selected+=ToWorld(G,E);
        UpdateOutline();
        Invalidate(EInvalidateWidgetReason::Paint);
        return FReply::Handled();
    }
    FReply OnMouseButtonUp(const FGeometry& G,const FPointerEvent& E) override
    {
        if(E.GetEffectingButton()!=EKeys::LeftMouseButton||!HasMouseCapture())return FReply::Unhandled();
        OnMouseMove(G,E);
        return FReply::Handled().ReleaseMouseCapture();
    }
};
