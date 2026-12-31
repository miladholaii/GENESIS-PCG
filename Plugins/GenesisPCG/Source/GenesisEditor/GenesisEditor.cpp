#include "GenesisSurface.h"
#include "Brushes/SlateRoundedBoxBrush.h"
#include "GenesisLink.h"
#include "GenesisPlanner.h"
#include "LevelEditor.h"
#include "Rendering/DrawElements.h"
#include "Widgets/Input/SCheckBox.h"
#include "Widgets/Input/SSpinBox.h"
#include "GenesisLibrary.h"
#include "Editor.h"
#include "Engine/Selection.h"
#include "Components/SplineComponent.h"
#include "ScopedTransaction.h"
#include "PropertyEditorModule.h"
#include "IDetailsView.h"
#include "ToolMenus.h"
#include "Widgets/Docking/SDockTab.h"
#include "Widgets/Input/SButton.h"
#include "Widgets/Layout/SBorder.h"
#include "Widgets/Layout/SBox.h"
#include "Widgets/Layout/SWidgetSwitcher.h"
#include "Widgets/Images/SImage.h"
#include "Widgets/Text/STextBlock.h"
#include "Widgets/Layout/SUniformGridPanel.h"
#include "Framework/Docking/TabManager.h"
#include "Engine/StaticMesh.h"
#include "Engine/Texture2D.h"
#include "Engine/World.h"
#include "Components/LineBatchComponent.h"
#include "LandscapeProxy.h"
#include "UObject/StrongObjectPtr.h"
#include "Styling/AppStyle.h"
#include "Styling/StyleColors.h"
#include "Modules/ModuleManager.h"
#if WITH_DEV_AUTOMATION_TESTS
#include "Misc/AutomationTest.h"
#endif
#include <limits>

#define LOCTEXT_NAMESPACE "Genesis"
namespace {
const FName TabID(TEXT("GenesisStudio"));
#include "GenesisWorkArea.inl"
#if WITH_DEV_AUTOMATION_TESTS
IMPLEMENT_SIMPLE_AUTOMATION_TEST(FGenesisTerrainOverviewTest,"Genesis.Terrain.SelectionMap",
    EAutomationTestFlags::EditorContext|EAutomationTestFlags::EngineFilter)
bool FGenesisTerrainOverviewTest::RunTest(const FString&)
{
    const auto Panel=SNew(SGenesisAreaMap);
    Panel->Refresh(GEditor->GetEditorWorldContext().World());
    if(!TestTrue(TEXT("Landscape overview bounds are valid"),Panel->WorldBounds.bIsValid))return false;
    if(Panel->Sampling){
        Panel->UnRegisterActiveTimer(Panel->Sampling.ToSharedRef());
        Panel->Sampling.Reset();
    }
    while(Panel->SampleTerrain(0.,0.f)==EActiveTimerReturnType::Continue){}
    TestTrue(TEXT("Live Landscape samples produced a renderable texture"),Panel->ValidSamples>0&&
        Panel->TerrainImage.IsValid()&&Panel->TerrainImage->GetResource()!=nullptr);
    TestTrue(TEXT("Test terrain has elevation variation"),Panel->High>Panel->Low);
    const FVector2D Center=Panel->WorldBounds.GetCenter();
    Panel->Selected=FBox2D(Center-FVector2D(50000),Center+FVector2D(50000));
    TestEqual(TEXT("Only selected dimensions"),Panel->Summary().ToString(),FString(TEXT("Selected area: 1000 × 1000 m")));
    Panel->UpdateOutline();
    TestTrue(TEXT("Transient viewport outline was drawn"),Panel->Outline.IsValid()&&
        Panel->Outline->IsRegistered()&&Panel->Outline->BatchedLines.Num()==96);
    return true;
}
#endif
class SGenesisPanelIcon final : public SLeafWidget
{
    bool bLaunch=false,bRefresh=false;
public:
    SLATE_BEGIN_ARGS(SGenesisPanelIcon):_Launch(false),_Refresh(false){} SLATE_ARGUMENT(bool,Launch) SLATE_ARGUMENT(bool,Refresh) SLATE_END_ARGS()
    void Construct(const FArguments& Args){bLaunch=Args._Launch;bRefresh=Args._Refresh;}
    FVector2D ComputeDesiredSize(float) const override{return FVector2D(14,14);}
    int32 OnPaint(const FPaintArgs&,const FGeometry& G,const FSlateRect&,FSlateWindowElementList& Out,
        int32 Layer,const FWidgetStyle& Style,bool) const override
    {
        if(bRefresh){
            for(float Sign:{1.f,-1.f}){
                auto Point=[Sign](double X,double Y){return FVector2D(7+Sign*X,7+Sign*Y);};
                TArray<FVector2D> Arc;
                for(int32 I=0;I<=14;++I){
                    const double Angle=FMath::DegreesToRadians(180.+150.*I/14.);
                    Arc.Add(Point(5.5*FMath::Cos(Angle),5.5*FMath::Sin(Angle)));
                }
                Arc.Append({Point(5,-2.5),Point(5,-5.7)});
                FSlateDrawElement::MakeLines(Out,Layer,G.ToPaintGeometry(),Arc,ESlateDrawEffect::None,Style.GetForegroundColor(),true,1.4f);
                TArray<FVector2D> Head{Point(5,-2.5),Point(1.7,-2.5)};
                FSlateDrawElement::MakeLines(Out,Layer,G.ToPaintGeometry(),Head,ESlateDrawEffect::None,Style.GetForegroundColor(),true,1.4f);
            }
            return Layer;
        }
        if(bLaunch){
            const FLinearColor Color=FStyleColors::AccentBlue.GetSpecifiedColor();
            auto Stroke=[&](TArray<FVector2D> Points){
                FSlateDrawElement::MakeLines(Out,Layer,G.ToPaintGeometry(),Points,ESlateDrawEffect::None,Color,true,1.3f);
            };
            Stroke({{11,8},{11,12},{2,12},{2,3},{6,3}});
            Stroke({{7,2},{12,2},{12,7}});
            Stroke({{6,8},{12,2}});
            return Layer;
        }
        const auto* Brush=FAppStyle::GetBrush("WhiteBrush");
        for(const FVector2D Corner:{FVector2D(2,2),FVector2D(9,2),FVector2D(2,9),FVector2D(9,9)})
            FSlateDrawElement::MakeBox(Out,Layer,G.ToPaintGeometry(FVector2f(3,3),FSlateLayoutTransform(FVector2f(Corner))),
                Brush,ESlateDrawEffect::None,Style.GetForegroundColor());
        return Layer;
    }
};
class SGenesisStudio : public SCompoundWidget
{
#if WITH_DEV_AUTOMATION_TESTS
    friend class FGenesisPanelTabsTest;
#endif
    TSharedPtr<SGenesisAreaMap> AreaMap;
    TSharedPtr<SWidgetSwitcher> Pages;
    TSharedPtr<IDetailsView> Details[2];
    TWeakObjectPtr<AGenesisSurface> Active;
    FString Message,TerrainMessage;
    FCheckBoxStyle TabStyle;
    int32 Tab=0;
    bool CaptureArea()
    {
        TerrainMessage=GenesisLink::CaptureRegion(AreaMap->Region());
        if(!TerrainMessage.StartsWith(TEXT("Captured ")))return false;
        TerrainMessage.Reset();
        return true;
    }
    void SetTab(int32 Index)
    {
        Tab=Index;Pages->SetActiveWidgetIndex(Index);
        AreaMap->ShowSelection(Index==0);
        Selection(nullptr);
    }
    void Selection(UObject*)
    {
        if(!GEditor||Tab==0){Active.Reset();return;}
        auto* Surface=GenesisLink::Current();
        const bool Floor=Tab==2;
        Active=Surface&&Surface->Paving==Floor?Surface:nullptr;
        Details[Floor?1:0]->SetObject(Active.Get());
        Message=Active.IsValid()?Active->Report:Floor?TEXT("Select paving."):TEXT("Select a wall.");
    }
    void Add(bool Floor)
    {
        auto* World=GEditor->GetEditorWorldContext().World();
        auto* Pick=GEditor->GetSelectedActors()->GetTop<AActor>();
        auto* Spline=Pick?Pick->FindComponentByClass<USplineComponent>():nullptr;
        FVector Origin=Spline?Spline->GetComponentLocation():FVector(0,Floor?-400:0,0);
        auto* S=World->SpawnActor<AGenesisSurface>(Origin,FRotator::ZeroRotator);
        if(!S)return;
        S->SetFlags(RF_Transactional);
        S->Mesh->SetFlags(RF_Transactional);
        S->Paving=Floor;
        if(Spline)S->SplineSource=Pick;
        S->SetActorLabel(Floor?TEXT("Genesis Paving"):TEXT("Genesis Wall"),true);
        S->Generate();
        GEditor->SelectNone(false,true);
        GEditor->SelectActor(S,true,true);
        Selection(nullptr);
    }
    bool bLive=true;
    TSharedRef<SWidget> Dial(const FText& Label,float FGenesisRecipe::*Property,float Min,float Max)
    {
        return SNew(SHorizontalBox)
        +SHorizontalBox::Slot().VAlign(VAlign_Center).Padding(0,0,8,0)[SNew(STextBlock).Text(Label)]
        +SHorizontalBox::Slot().FillWidth(1.0f)[SNew(SSpinBox<float>).MinValue(Min).MaxValue(Max)
            .IsEnabled_Lambda([this]{return Active.IsValid()&&!Active->Locked;})
            .Value_Lambda([=,this]{auto* S=Active.Get();return S?S->Recipe.*Property:Min;})
            .OnValueCommitted_Lambda([=,this](float V,ETextCommit::Type){
                auto* S=Active.Get();
                if(!S||S->Locked)return;
                float& Val=S->Recipe.*Property;
                if(FMath::IsNearlyEqual(Val,V))return;
                FScopedTransaction Tx(LOCTEXT("Dial","Genesis parameter"));
                S->Modify();Val=V;
                if(bLive)S->Generate();
                Message=S->Report;
            })];
    }
    FReply Act(int Op)
    {
        FScopedTransaction Tx(LOCTEXT("Edit","Edit Genesis surfaces"));
        if(Op<2){Add(Op==1);return FReply::Handled();}
        auto* S=Active.Get();
        if(!S){Message=TEXT("Select a Genesis surface first.");return FReply::Handled();}
        if(Op==4){
            int Count=0;
            for(FSelectionIterator It(*GEditor->GetSelectedActors());It;++It)
                if(auto* Target=Cast<AGenesisSurface>(*It);Target&&Target->Paving==S->Paving)Count+=Target->Generate()?1:0;
            Message=FString::Printf(TEXT("Updated %d selected surfaces. Locked actors skipped."),Count);
        }else if(Op==6){
            auto* P=UGenesisLibrary::StorePreset(S);
            if(P){S->Modify(); S->Preset=P;}
            Message=P?P->GetPathName():TEXT("Could not save preset.");
        }else if(S->Locked){Message=TEXT("Unlock this actor to change it.");}
        else if(Op==9){
            if(auto* Path=UGenesisLibrary::MakePath(S)){
                GEditor->SelectNone(false,true);
                GEditor->SelectActor(Path,true,true);
                Message=TEXT("Edit spline points in the viewport. Live spline updates are on.");
            }else Message=TEXT("Cannot create spline.");
        }
        else if(Op==5){
            auto* Asset=UGenesisLibrary::Bake(S);
            Message=Asset?Asset->GetPathName():TEXT("Bake failed. ")+S->Report;
            if(Asset)GEditor->SyncBrowserToObjects(TArray<UObject*>{Asset});
        }else if(Op==7){
            S->ApplyPreset();Message=S->Preset?S->Report:TEXT("Choose a preset first.");
        }else{
            if(Op==8){S->Modify();S->Recipe=GetDefault<AGenesisSurface>()->Recipe; S->SplineSource=nullptr;}
            S->Generate(Op==2);Message=S->Report;
        }
        Details[Tab==2?1:0]->ForceRefresh();
        GEditor->RedrawLevelEditingViewports();
        return FReply::Handled();
    }
    TSharedRef<SWidget> SurfacePage(bool Floor)
    {
        FDetailsViewArgs Args;
        Args.bAllowSearch=true; Args.bUpdatesFromSelection=false;
        Args.NameAreaSettings=FDetailsViewArgs::HideNameArea;
        auto& Detail=Details[Floor?1:0];
        Detail=FModuleManager::LoadModuleChecked<FPropertyEditorModule>("PropertyEditor").CreateDetailView(Args);
        Detail->SetIsPropertyVisibleDelegate(FIsPropertyVisible::CreateLambda([Floor](const FPropertyAndParent& P){
            if(P.Property.GetOwnerStruct()==FGenesisRecipe::StaticStruct()&&
               P.Property.GetMetaData(TEXT("Category"))==(Floor?TEXT("Wall"):TEXT("Paving")))return false;
            if(P.Property.GetFName()==GET_MEMBER_NAME_CHECKED(AGenesisSurface,Paving))return false;
            return P.Property.GetOwnerStruct()==AGenesisSurface::StaticClass() || P.Property.GetOwnerStruct()==FGenesisRecipe::StaticStruct() || P.ParentProperties.Num()>0;
        }));
        TSharedRef<SUniformGridPanel> Grid=SNew(SUniformGridPanel).SlotPadding(FMargin(3));
        const TCHAR* Buttons[]={TEXT("Preview"),TEXT("Generate"),TEXT("Regenerate selected"),TEXT("Bake static mesh"),TEXT("Save preset"),TEXT("Apply preset"),TEXT("Reset recipe"),TEXT("Edit spline")};
        for(int32 I=0;I<UE_ARRAY_COUNT(Buttons);++I){
            Grid->AddSlot(I%2,I/2)[SNew(SButton).HAlign(HAlign_Center).ContentPadding(FMargin(6,3))
                .Text(FText::FromString(Buttons[I])).OnClicked(this,&SGenesisStudio::Act,I+2)];
        }
        Detail->OnFinishedChangingProperties().AddLambda([this](const FPropertyChangedEvent& Ev){
            auto* S=Active.Get();
            if(bLive && S && !S->Locked && Ev.MemberProperty && Ev.MemberProperty->GetFName()!=TEXT("Locked")){
                S->Generate();Message=S->Report;
            }
        });
        return SNew(SVerticalBox)
            +SVerticalBox::Slot().AutoHeight().HAlign(HAlign_Left).Padding(3)
                [SNew(SButton).Text(Floor?LOCTEXT("AddPaving","Add paving"):LOCTEXT("AddWall","Add wall"))
                    .OnClicked(this,&SGenesisStudio::Act,Floor?1:0)]
            +SVerticalBox::Slot().AutoHeight().Padding(3)[SNew(STextBlock).AutoWrapText(true).Text_Lambda([this]{return FText::FromString(Message);})]
            +SVerticalBox::Slot().AutoHeight().Padding(3)[SNew(SCheckBox)
              .IsChecked_Lambda([this]{return bLive?ECheckBoxState::Checked:ECheckBoxState::Unchecked;})
              .OnCheckStateChanged_Lambda([this](ECheckBoxState C){bLive=C==ECheckBoxState::Checked;})
              [SNew(STextBlock).Text(LOCTEXT("Auto","Rebuild on edit"))]]
            +SVerticalBox::Slot().AutoHeight().Padding(3)[Floor?Dial(LOCTEXT("Stone","Stone size"),&FGenesisRecipe::StoneSize,10,3000):
                Dial(LOCTEXT("Height","Height"),&FGenesisRecipe::Height,10,3000)]
            +SVerticalBox::Slot().AutoHeight().Padding(3)[Floor?Dial(LOCTEXT("Joint","Joint width"),&FGenesisRecipe::JointCm,.1f,200):
                Dial(LOCTEXT("Thickness","Thickness"),&FGenesisRecipe::Thickness,.1f,200)]
            +SVerticalBox::Slot().AutoHeight().Padding(3)[Floor?Dial(LOCTEXT("Crack","Crack chance"),&FGenesisRecipe::CrackChance,0,1):
                Dial(LOCTEXT("Dirt","Dirt"),&FGenesisRecipe::Dirt,0,1)]
            +SVerticalBox::Slot().AutoHeight().Padding(3)[SNew(STextBlock).AutoWrapText(true).Text_Static(&GenesisLink::Review)]
            +SVerticalBox::Slot().AutoHeight()[Grid]
            +SVerticalBox::Slot().FillHeight(1)[Detail.ToSharedRef()];
    }

    TSharedRef<SWidget> TerrainPage()
    {
        return SNew(SVerticalBox)
            +SVerticalBox::Slot().AutoHeight().Padding(3,5)[SNew(STextBlock).Text(LOCTEXT("DrawArea","Drag on the map."))]
            +SVerticalBox::Slot().FillHeight(1).Padding(3)[SAssignNew(AreaMap,SGenesisAreaMap)]
            +SVerticalBox::Slot().AutoHeight().Padding(3)[SNew(SHorizontalBox)
                +SHorizontalBox::Slot().AutoWidth().Padding(0,0,4,0)
                    [SNew(SButton).ContentPadding(FMargin(6,2))
                        .ToolTipText(LOCTEXT("RefreshArea","Refresh map"))
                        .OnClicked_Lambda([this]{AreaMap->Refresh(GEditor->GetEditorWorldContext().World());TerrainMessage.Reset();return FReply::Handled();})
                        [SNew(SHorizontalBox)
                            +SHorizontalBox::Slot().AutoWidth().VAlign(VAlign_Center).Padding(0,0,4,0)[SNew(SGenesisPanelIcon).Refresh(true)]
                            +SHorizontalBox::Slot().AutoWidth().VAlign(VAlign_Center)[SNew(STextBlock).Text(LOCTEXT("RefreshArea","Refresh map"))]]]
                +SHorizontalBox::Slot().AutoWidth()
                    [SNew(SButton).ContentPadding(FMargin(6,2))
                        .IsEnabled_Lambda([this]{return AreaMap->Region().bIsValid&&AreaMap->Region().GetSize().GetMin()>=100.;})
                        .OnClicked_Lambda([this]{CaptureArea();return FReply::Handled();})
                        [SNew(SHorizontalBox)
                            +SHorizontalBox::Slot().AutoWidth().VAlign(VAlign_Center).Padding(0,0,4,0)[SNew(SGenesisPanelIcon)]
                            +SHorizontalBox::Slot().AutoWidth().VAlign(VAlign_Center)[SNew(STextBlock).Text(LOCTEXT("CaptureArea","Capture area"))]]]]
            +SVerticalBox::Slot().AutoHeight().Padding(3)[SNew(STextBlock).AutoWrapText(true).Text_Lambda([this]{return AreaMap->Summary();})]
            +SVerticalBox::Slot().AutoHeight()[SNew(STextBlock).AutoWrapText(true)
                .Visibility_Lambda([this]{return TerrainMessage.IsEmpty()?EVisibility::Collapsed:EVisibility::Visible;})
                .Text_Lambda([this]{return FText::FromString(TerrainMessage);})]
            +SVerticalBox::Slot().AutoHeight().HAlign(HAlign_Center).Padding(3,24,3,2)
                [SNew(SButton).ContentPadding(FMargin(7,3)).OnClicked_Lambda([this]{
                    if(AreaMap->Region().bIsValid&&!CaptureArea())return FReply::Handled();
                    TerrainMessage=GenesisLink::Launch();
                    if(TerrainMessage.StartsWith(TEXT("Studio started.")))TerrainMessage.Reset();
                    return FReply::Handled();
                })[SNew(SHorizontalBox)
                    +SHorizontalBox::Slot().AutoWidth().VAlign(VAlign_Center).Padding(0,0,5,0)
                        [SNew(SGenesisPanelIcon).Launch(true)]
                    +SHorizontalBox::Slot().AutoWidth().VAlign(VAlign_Center)[SNew(STextBlock).Text(LOCTEXT("Desk","Open Genesis"))]]];
    }
public:
    SLATE_BEGIN_ARGS(SGenesisStudio){} SLATE_END_ARGS()
    void Construct(const FArguments&)
    {
        const FText Names[]={LOCTEXT("TerrainArea","Terrain Selection"),LOCTEXT("WallTab","Wall"),LOCTEXT("PavingTab","Paving")};
        const FVector4 Radius(4,4,0,0);
        const FSlateRoundedBoxBrush Idle(FStyleColors::Background,Radius);
        const FSlateRoundedBoxBrush Hover(FStyleColors::Header,Radius);
        const FSlateRoundedBoxBrush ActiveTab(FStyleColors::Panel,Radius);
        TabStyle.SetCheckBoxType(ESlateCheckBoxType::ToggleButton)
            .SetUncheckedImage(Idle).SetUncheckedHoveredImage(Hover).SetUncheckedPressedImage(ActiveTab)
            .SetCheckedImage(ActiveTab).SetCheckedHoveredImage(Hover).SetCheckedPressedImage(ActiveTab);
        const auto Tabs=SNew(SHorizontalBox);
        for(int32 I=0;I<UE_ARRAY_COUNT(Names);++I)
            Tabs->AddSlot().AutoWidth().Padding(0,0,3,0)
                [SNew(SCheckBox).Style(&TabStyle).Padding(0)
                    .IsChecked_Lambda([this,I]{return Tab==I?ECheckBoxState::Checked:ECheckBoxState::Unchecked;})
                    .OnCheckStateChanged_Lambda([this,I](ECheckBoxState State){if(State==ECheckBoxState::Checked)SetTab(I);})
                    [SNew(SVerticalBox)
                        +SVerticalBox::Slot().AutoHeight().Padding(4,0)
                            [SNew(SBox).HeightOverride(2)[SNew(SImage).Image(FAppStyle::GetBrush("WhiteBrush"))
                                .ColorAndOpacity(FStyleColors::AccentBlue)
                                .Visibility_Lambda([this,I]{return Tab==I?EVisibility::HitTestInvisible:EVisibility::Hidden;})]]
                        +SVerticalBox::Slot().AutoHeight().Padding(10,4,10,5)[SNew(STextBlock).Text(Names[I])]]];
        ChildSlot[SNew(SBorder).BorderImage(FAppStyle::GetBrush("Brushes.Panel")).Padding(7)[SNew(SVerticalBox)
            +SVerticalBox::Slot().AutoHeight().HAlign(HAlign_Center).Padding(2,4,2,7)
                [SNew(STextBlock).Font(FCoreStyle::GetDefaultFontStyle("Bold",18)).Text(LOCTEXT("Heading","Genesis PCG"))]
            +SVerticalBox::Slot().AutoHeight().Padding(3,0,3,4)
                [SNew(SBorder).Padding(0,3,0,0).BorderImage(FAppStyle::GetBrush("WhiteBrush")).BorderBackgroundColor(FStyleColors::Recessed)[Tabs]]
            +SVerticalBox::Slot().FillHeight(1)
                [SAssignNew(Pages,SWidgetSwitcher)
                    +SWidgetSwitcher::Slot()[TerrainPage()]
                    +SWidgetSwitcher::Slot()[SurfacePage(false)]
                    +SWidgetSwitcher::Slot()[SurfacePage(true)]]]];
        AreaMap->Refresh(GEditor->GetEditorWorldContext().World());
        USelection::SelectionChangedEvent.AddSP(this,&SGenesisStudio::Selection);
    }
};
#if WITH_DEV_AUTOMATION_TESTS
IMPLEMENT_SIMPLE_AUTOMATION_TEST(FGenesisPanelTabsTest,"Genesis.Terrain.PanelTabs",
    EAutomationTestFlags::EditorContext|EAutomationTestFlags::EngineFilter)
bool FGenesisPanelTabsTest::RunTest(const FString&)
{
    const auto Panel=SNew(SGenesisStudio);
    TestEqual(TEXT("Terrain tab is open by default"),Panel->Pages->GetActiveWidgetIndex(),0);
    Panel->SetTab(1);
    TestEqual(TEXT("Wall opens its own page"),Panel->Pages->GetActiveWidgetIndex(),1);
    Panel->SetTab(2);
    TestEqual(TEXT("Paving opens its own page"),Panel->Pages->GetActiveWidgetIndex(),2);
    TestTrue(TEXT("Surface tabs have independent details"),Panel->Details[0]!=Panel->Details[1]);
    Panel->SetTab(0);
    TestEqual(TEXT("Terrain tab can be reopened"),Panel->Pages->GetActiveWidgetIndex(),0);
    return true;
}
#endif
}
class FGenesisEditorModule final : public IModuleInterface
{
    TWeakPtr<SDockTab> AreaTab;
    void ToggleArea()
    {
        if(auto Tab=AreaTab.Pin()){Tab->RequestCloseTab();return;}
        auto Manager=FModuleManager::LoadModuleChecked<FLevelEditorModule>("LevelEditor").GetLevelEditorTabManager();
        if(!Manager)return;
        auto Tab=SNew(SDockTab).TabRole(ETabRole::PanelTab).Label(LOCTEXT("DockLabel","Genesis PCG"))[SNew(SGenesisStudio)];
        AreaTab=Tab;
        Manager->InsertNewDocumentTab(LevelEditorTabIds::LevelEditorSceneOutliner,TabID,FTabManager::FLiveTabSearch(),Tab);
    }
public:
    void StartupModule() override
    {
        if(IsRunningCommandlet())return;
        GenesisLink::Start();
        UToolMenus::RegisterStartupCallback(FSimpleMulticastDelegate::FDelegate::CreateRaw(this,&FGenesisEditorModule::Register));
    }
    void Register()
    {
        FToolMenuOwnerScoped Owner(this);
        auto* Menu=UToolMenus::Get()->ExtendMenu("LevelEditor.MainMenu.Tools");
        Menu->FindOrAddSection("Genesis").AddMenuEntry("GenesisOpen",LOCTEXT("Menu","Genesis PCG Studio"),
            LOCTEXT("Tip","Select a working area for Genesis"),FSlateIcon(),FUIAction(FExecuteAction::CreateRaw(this,&FGenesisEditorModule::ToggleArea)));
        auto* Bar=UToolMenus::Get()->ExtendMenu("LevelEditor.LevelEditorToolBar.PlayToolBar");
        Bar->FindOrAddSection("Genesis").AddEntry(FToolMenuEntry::InitToolBarButton("GenesisWorkArea",
            FUIAction(FExecuteAction::CreateRaw(this,&FGenesisEditorModule::ToggleArea)),LOCTEXT("Toolbar","Genesis"),
            LOCTEXT("ToolbarTip","Toggle the Genesis working-area panel"),FSlateIcon(FAppStyle::GetAppStyleSetName(),"LevelEditor.Tabs.Outliner")));
    }
    void ShutdownModule() override
    {
        if(IsRunningCommandlet())return;
        GenesisLink::Stop();
        UToolMenus::UnRegisterStartupCallback(this);
        UToolMenus::UnregisterOwner(this);
        if(auto Tab=AreaTab.Pin())Tab->RequestCloseTab();
    }
};
IMPLEMENT_MODULE(FGenesisEditorModule,GenesisEditor)
#undef LOCTEXT_NAMESPACE

