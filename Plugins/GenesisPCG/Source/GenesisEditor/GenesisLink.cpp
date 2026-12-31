#include "GenesisLink.h"
#include "GenesisPlanner.h"
#include "GenesisSurface.h"
#include "GenesisLibrary.h"
#include "Components/SplineComponent.h"
#include "Dom/JsonObject.h"
#include "Editor.h"
#include "Engine/Selection.h"
#include "Engine/StaticMesh.h"
#include "Engine/Texture2D.h"
#include "ContentBrowserModule.h"
#include "IContentBrowserSingleton.h"
#include "EngineUtils.h"
#include "Interfaces/IPluginManager.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"
#include "ScopedTransaction.h"
#include "Serialization/JsonSerializer.h"
#include "Containers/Ticker.h"
#include "UObject/UnrealType.h"

namespace GenesisLink {
using J=TSharedPtr<FJsonObject>;
static FString Dir,Session,LastState,Ack,Result,Note;
FText Review(){return FText::FromString(Note);}
static double LastPublish=0;
static FTSTicker::FDelegateHandle Handle;
static FString Encode(const J& Value)
{
    FString Text;
    auto Writer=TJsonWriterFactory<TCHAR,TCondensedJsonPrintPolicy<TCHAR>>::Create(&Text);
    FJsonSerializer::Serialize(Value.ToSharedRef(),Writer);
    return Text;
}
static FString Id(AGenesisSurface* S){return S?S->GetActorGuid().ToString():FString();}
static FString Get(const J& Obj,const TCHAR* Key){FString V;if(Obj)Obj->TryGetStringField(Key,V);return V;}
struct FRange{const TCHAR* Name;double Min,Max;};
static const FRange Fields[]={
    {TEXT("PreviewGrid"),32,192},{TEXT("PreviewMs"),40,200},
    {TEXT("Height"),10,10000},{TEXT("Thickness"),1,500},{TEXT("DoorEdge"),-1,2047},
    {TEXT("DoorWidth"),10,1000},{TEXT("DoorHeight"),10,2000},{TEXT("WindowWidth"),10,1000},
    {TEXT("WindowHeight"),10,2000},{TEXT("Sill"),0,2000},{TEXT("Frame"),0,100},
    {TEXT("SampleCm"),5,1000},{TEXT("Width"),10,100000},{TEXT("Depth"),10,100000},
    {TEXT("StoneSize"),8,5000},{TEXT("JointCm"),.1,100},{TEXT("RecessCm"),0,100},
    {TEXT("Seed"),-2147483647,2147483647},{TEXT("Tile"),-2147483647,2147483647},
    {TEXT("CrackChance"),0,1},{TEXT("ChipChance"),0,1},{TEXT("Relief"),0,100},
    {TEXT("Wetness"),0,1},{TEXT("Dirt"),0,1},{TEXT("Resolution"),32,512}
};
static J Values(FGenesisRecipe& R)
{
    J O=MakeShared<FJsonObject>();
    for(auto& E:Fields){
        auto* P=FindFProperty<FNumericProperty>(FGenesisRecipe::StaticStruct(),E.Name);
        check(P); auto* V=P->ContainerPtrToValuePtr<void>(&R);
        O->SetNumberField(E.Name,P->IsInteger()?double(P->GetSignedIntPropertyValue(V)):P->GetFloatingPointPropertyValue(V));
    }
    O->SetNumberField(TEXT("Pattern"),int32(R.Pattern));
    O->SetBoolField(TEXT("Closed"),R.Closed);O->SetBoolField(TEXT("FollowGround"),R.FollowGround);
    O->SetBoolField(TEXT("Collision"),R.Collision);O->SetBoolField(TEXT("Windows"),R.Windows);
    O->SetBoolField(TEXT("ClipToPath"),R.ClipToPath);
    O->SetStringField(TEXT("Stone"),GetNameSafe(R.Stone));
    O->SetStringField(TEXT("Cement"),GetNameSafe(R.Cement));
    O->SetStringField(TEXT("Soil"),GetNameSafe(R.Soil));
    O->SetStringField(TEXT("Mortar"),GetNameSafe(R.Mortar));
    O->SetStringField(TEXT("NormalMap"),GetNameSafe(R.NormalMap));
    O->SetStringField(TEXT("RoughMap"),GetNameSafe(R.RoughMap));
    O->SetStringField(TEXT("OcclusionMap"),GetNameSafe(R.OcclusionMap));
    O->SetBoolField(TEXT("AutoOpenings"),R.AutoOpenings);
    TArray<FString> Solid;
    for(int E:R.SolidEdges)Solid.Add(FString::FromInt(E));
    O->SetStringField(TEXT("SolidEdges"),FString::Join(Solid,TEXT(",")));
    O->SetStringField(TEXT("Mask"),R.Mask.FilePath);
    return O;
}
static bool Edit(FGenesisRecipe& R,const J& Patch)
{
    if(!Patch||!Patch->Values.Num())return false;
    for(const auto& Field:Patch->Values){
        FString K(Field.Key);
        if(K==TEXT("Mask")){
            FString Path=Get(Patch,TEXT("Mask"));
            if(!Path.IsEmpty() && (Path.Len()>500||!Path.EndsWith(TEXT(".png"))||Path.Len()<4||Path[1]!=':'||!FPaths::FileExists(Path)))return false;
            R.Mask.FilePath=Path;continue;
        }
        if(K==TEXT("SolidEdges")){
            TArray<FString> Parts;Get(Patch,TEXT("SolidEdges")).ParseIntoArray(Parts,TEXT(","));
            R.SolidEdges.Reset();
            for(auto& P:Parts){
                int32 Edge;
                if(!LexTryParseString(Edge,*P)||Edge<0||Edge>2047)return false;
                R.SolidEdges.AddUnique(Edge);
            }
            continue;
        }
        bool B;
        if(Field.Value->Type==EJson::Boolean && Patch->TryGetBoolField(K,B)){
            if(K==TEXT("Closed"))R.Closed=B;
            else if(K==TEXT("AutoOpenings"))R.AutoOpenings=B;
            else if(K==TEXT("Windows"))R.Windows=B;
            else if(K==TEXT("Collision"))R.Collision=B;
            else if(K==TEXT("FollowGround"))R.FollowGround=B;
            else if(K==TEXT("ClipToPath"))R.ClipToPath=B;
            else return false;
            continue;
        }
        double D=0;
        if(Field.Value->Type!=EJson::Number||!Patch->TryGetNumberField(K,D)||!FMath::IsFinite(D))return false;
        if(K==TEXT("Pattern")&&D>=0&&D<=4&&D==int(D)){R.Pattern=EGenesisPattern(int(D));continue;}
        bool Found=false;
        for(auto& E:Fields)if(K==E.Name){
            if(D<E.Min||D>E.Max)return false;
            auto* P=FindFProperty<FNumericProperty>(FGenesisRecipe::StaticStruct(),E.Name);
            check(P); auto* V=P->ContainerPtrToValuePtr<void>(&R);
            if(P->IsInteger()){if(int64(D)!=D)return false;P->SetIntPropertyValue(V,int64(D));}
            else P->SetFloatingPointPropertyValue(V,D);
            Found=true;break;
        }
        if(!Found)return false;
    }
    return true;
}
AGenesisSurface* Current(){
    auto* Selection=GEditor->GetSelectedActors();
    if(auto* S=Selection->GetTop<AGenesisSurface>())return S;
    auto* Path=Selection->GetTop<AActor>();
    if(!Path||!Path->FindComponentByClass<USplineComponent>())return nullptr;
    AGenesisSurface* Match=nullptr;
    for(TActorIterator<AGenesisSurface> It(Path->GetWorld());It;++It)if(It->SplineSource==Path){
        if(Match)return nullptr;
        Match=*It;
    }
    return Match;
}
struct FLive {
    uint32 Hash=0;
    double Changed=0,Preview=0;
    bool Dirty=false;
    TUniquePtr<FProcMeshSection> Backup;
    ECollisionEnabled::Type Collision=ECollisionEnabled::NoCollision;
};
static TMap<TWeakObjectPtr<AGenesisSurface>,FLive> Tracked;
static uint32 Shape(AGenesisSurface* S){
    auto* C=IsValid(S->SplineSource)?S->SplineSource->FindComponentByClass<USplineComponent>():nullptr;
    if(!C)return 0;
    uint32 H=HashCombine(GetTypeHash(C),GetTypeHash(C->IsClosedLoop()));
    auto Add=[&](FVector V){H=HashCombine(H,GetTypeHash(V));};
    for(int k=0;k<C->GetNumberOfSplinePoints();++k){
        Add(C->GetLocationAtSplinePoint(k,ESplineCoordinateSpace::World));
        Add(C->GetArriveTangentAtSplinePoint(k,ESplineCoordinateSpace::World));
        Add(C->GetLeaveTangentAtSplinePoint(k,ESplineCoordinateSpace::World));
        H=HashCombine(H,uint32(C->GetSplinePointType(k)));
    }
    Add(S->GetActorLocation());Add(S->GetActorScale3D());Add(S->GetActorRotation().Euler());
    return H;
}
static void Live(UWorld* W){
    const double Now=FPlatformTime::Seconds();
    for(auto I=Tracked.CreateIterator();I;++I)if(!I.Key().IsValid()||I.Key()->GetWorld()!=W||!IsValid(I.Key()->SplineSource))I.RemoveCurrent();
    static TWeakObjectPtr<UWorld> LastWorld;
    static double Scan=0;
    static TArray<TWeakObjectPtr<AGenesisSurface>> Linked;
    if(LastWorld.Get()!=W||Now>=Scan){
        LastWorld=W; Scan=Now+.5; Linked.Reset();
        for(TActorIterator<AGenesisSurface> It(W);It;++It)if(IsValid(It->SplineSource))Linked.Add(*It);
    }
    for(auto Weak:Linked){
        auto* S=Weak.Get();
        if(!S)continue;
        if(!IsValid(S->SplineSource)||S->Locked)continue;
        uint32 H=Shape(S);
        if(!Tracked.Contains(S)){
            auto& Initial=Tracked.Add(S);
            Initial.Hash=H;
            if(S->Mesh->GetNumSections()>0&&!S->Report.StartsWith(TEXT("Preview")))continue;
            Initial.Dirty=true;
        }
        auto& L=Tracked.FindChecked(S);
        if(H!=L.Hash){
            L.Hash=H;L.Dirty=true;L.Changed=Now;
        }
        if(!L.Dirty)continue;
        if(Now-L.Changed>=.19&&!GEditor->IsTransactionActive()){
            L.Dirty=false;
            if(!S->Generate(false)&&L.Backup){
                S->Mesh->SetProcMeshSection(0,*L.Backup);
                S->Mesh->SetCollisionEnabled(L.Collision);
            }
            L.Backup.Reset();
            GEditor->RedrawLevelEditingViewports();
        }else if(L.Preview<L.Changed && (Now-L.Preview)*1000>=S->Recipe.PreviewMs){
            if(!L.Backup)if(auto* Section=S->Mesh->GetProcMeshSection(0)){
                L.Backup=MakeUnique<FProcMeshSection>(*Section);
                L.Collision=S->Mesh->GetCollisionEnabled();
            }
            L.Preview=Now;
            if(S->Generate(true))GEditor->RedrawLevelEditingViewports();
        }
    }
}
static void Select(AActor* S){GEditor->SelectNone(false,true);GEditor->SelectActor(S,true,true);}
static FString Revision(AGenesisSurface* S){
    if(!S)return FString();
    FString Text;
    FGenesisRecipe::StaticStruct()->ExportText(Text,&S->Recipe,nullptr,S,PPF_None,nullptr);
    return FString::Printf(TEXT("%08x"),FCrc::StrCrc32(*(Text+FString::FromInt(Shape(S))+GetPathNameSafe(S->SplineSource)+FString::FromInt(S->Paving+2*S->Locked))));
}
template<class T> static T* BrowserSelection()
{
    TArray<FAssetData> Selection;
    FModuleManager::LoadModuleChecked<FContentBrowserModule>("ContentBrowser").Get().GetSelectedAssets(Selection);
    return Selection.Num()==1 && Selection[0].IsInstanceOf(T::StaticClass()) ? Cast<T>(Selection[0].GetAsset()) : nullptr;
}
static FString Apply(UWorld* W,const J& Cmd)
{
    const FString Op=Get(Cmd,TEXT("op")),Target=Get(Cmd,TEXT("id"));
    if(Op.StartsWith(TEXT("plan.")))return GenesisPlanner::Apply(W,Cmd,Dir);
    if(Op==TEXT("select")){
        for(TActorIterator<AGenesisSurface> It(W);It;++It)if(Id(*It)==Target){Select(*It);return TEXT("Selected");}
        return TEXT("Surface no longer exists");
    }
    auto* S=Current();
    if(Id(S)!=Target||Revision(S)!=Get(Cmd,TEXT("rev")))return TEXT("Selection or settings changed. Edit again.");
    FScopedTransaction Tx(NSLOCTEXT("Genesis","StudioChange","Genesis Studio edit"));
    if(Op==TEXT("wall")||Op==TEXT("paving")){
        auto* Pick=GEditor->GetSelectedActors()->GetTop<AActor>();
        auto* Curve=Pick?Pick->FindComponentByClass<USplineComponent>():nullptr;
        bool Paving=Op==TEXT("paving");
        auto* New=W->SpawnActor<AGenesisSurface>(Curve?Curve->GetComponentLocation():FVector(0,Paving?-400:0,0),FRotator::ZeroRotator);
        if(!New)return TEXT("Cannot create actor");
        New->SetFlags(RF_Transactional);New->Mesh->SetFlags(RF_Transactional);
        New->SetActorLabel(Paving?TEXT("Genesis Paving"):TEXT("Genesis Wall"),true);
        New->Paving=Paving;if(Curve)New->SplineSource=Pick;
        New->Generate();Select(New);return New->Report;
    }
    if(!S||S->GetWorld()!=W)return TEXT("Select a Genesis surface");
    if(Op==TEXT("lock")){
        S->Modify(); S->Locked=!S->Locked;
        return S->Locked?TEXT("Locked"):TEXT("Unlocked");
    }
    if(S->Locked)return TEXT("Locked. No changes applied.");
    if(Op==TEXT("bake")){
        UStaticMesh* Asset=UGenesisLibrary::Bake(S);
        return Asset?Asset->GetPathName():TEXT("Bake failed");
    }
    if(Op==TEXT("path")){
        if(auto* Path=UGenesisLibrary::MakePath(S)){Select(Path);return TEXT("Move spline points in Unreal. Live rebuild is on.");}
        return TEXT("Cannot create spline");
    }
    FGenesisRecipe Old=S->Recipe,Next=Old;
    if(Op==TEXT("store")){
        auto* Preset=UGenesisLibrary::StorePreset(S);
        if(!Preset)return TEXT("Preset save failed");
        S->Modify(); S->Preset=Preset;
        return Preset->GetPathName();
    }
    TMap<FString,TObjectPtr<UTexture2D>*> Slots={
        {TEXT("Stone"),&Next.Stone},{TEXT("Mortar"),&Next.Mortar},{TEXT("Cement"),&Next.Cement},{TEXT("Soil"),&Next.Soil},
        {TEXT("NormalMap"),&Next.NormalMap},{TEXT("RoughMap"),&Next.RoughMap},{TEXT("OcclusionMap"),&Next.OcclusionMap}};
    FString Feedback;
    if(Op==TEXT("import")){
        const J* Files=nullptr;
        if(!Cmd->TryGetObjectField(TEXT("values"),Files)||!(*Files)->Values.Num())return TEXT("No images to import.");
        for(auto& Item:(*Files)->Values){
            FString SlotName(Item.Key);
            if(!Slots.Contains(SlotName))return TEXT("Unknown slot");
            auto* Texture=UGenesisLibrary::ImportMap(Get(*Files,*SlotName),SlotName);
            if(!Texture)return TEXT("Import failed for ")+SlotName+TEXT(". Check file format or size. Surface unchanged.");
            *Slots[SlotName]=Texture;
            Feedback+=SlotName+TEXT(" ");
        }
        Feedback=TEXT("Imported into /Game/Genesis/Generated  /  ")+Feedback;
    }else if(Op==TEXT("preset")){
        auto* Preset=BrowserSelection<UGenesisPreset>();
        if(!Preset)return TEXT("Select a single Genesis preset in Unreal Content Browser first.");
        if(S->Paving!=Preset->Paving)return TEXT("Preset and surface types differ.");
        Next=Preset->Recipe;
    }else if(Op.StartsWith(TEXT("use."))||Op.StartsWith(TEXT("clear."))){
        UTexture2D* Tex=Op.StartsWith(TEXT("use."))?BrowserSelection<UTexture2D>():nullptr;
        if(!Tex&&Op.StartsWith(TEXT("use.")))return TEXT("Select one Texture2D in the Unreal Content Browser.");
        FString Key=Op.RightChop(Op.Find(TEXT("."))+1);
        if(!Slots.Contains(Key))return TEXT("Unknown texture slot");
        *Slots[Key]=Tex;
        Feedback=Key+TEXT("  /  ")+GetNameSafe(Tex);
    }else if(Op==TEXT("technical")){
        const J* Changes=nullptr;
        if(!Cmd->TryGetObjectField(TEXT("values"),Changes)||(*Changes)->Values.Num()!=1||
          (!(*Changes)->HasField(TEXT("PreviewGrid"))&&!(*Changes)->HasField(TEXT("PreviewMs")))||
          !Edit(Next,*Changes))return TEXT("Automatic change blocked.");
        S->Modify();S->Recipe=Next;
        return TEXT("Auto tuned preview only. Final mesh unchanged.");
    }else if(Op==TEXT("edit")){
        const J* Changes=nullptr;
        if(!Cmd->TryGetObjectField(TEXT("values"),Changes)||!Edit(Next,*Changes))return TEXT("Invalid value. Check limits or PNG path.");
    }else if(Op!=TEXT("generate")&&Op!=TEXT("preview"))return TEXT("Unsupported operation");
    S->Modify(); S->Recipe=Next;
    bool MaterialOnly=!Feedback.IsEmpty();
    if(Op==TEXT("edit")){
        const J* Patch=nullptr;
        if(Cmd->TryGetObjectField(TEXT("values"),Patch)){
            MaterialOnly=true;
            for(auto& Pair:(*Patch)->Values){
                FString K(Pair.Key);
                if(K!=TEXT("Dirt")&&K!=TEXT("Wetness")&&K!=TEXT("PreviewGrid")&&K!=TEXT("PreviewMs"))MaterialOnly=false;
            }
        }
    }
    if(MaterialOnly&&S->Mesh->GetNumSections()>0){
        S->Mesh->Modify();S->RefreshMaterial();GEditor->RedrawLevelEditingViewports();
        return Feedback.IsEmpty()?TEXT("Settings updated without remeshing"):Feedback;
    }
    if(!S->Generate(Op==TEXT("preview"))){S->Recipe=Old;return S->Report;}
    GEditor->RedrawLevelEditingViewports();
    return Feedback.IsEmpty()?S->Report:Feedback;
}
static bool Tick(float)
{
    if(!GEditor||IsGarbageCollecting()||GEditor->PlayWorld)return true;
    UWorld* W=GEditor->GetEditorWorldContext().World();
    if(!W||!W->IsEditorWorld())return true;
    if(UE::IsSavingPackage()||GIsTransacting)return true;
    GenesisPlanner::RestorePreview(W);
    Live(W);
    if(GEditor->IsTransactionActive())return true;
    const auto Now=FDateTime::UtcNow();
    const auto Alive=[&](FString File){return (Now-IFileManager::Get().GetTimeStamp(*File)).GetTotalSeconds()<6;};
    if(!Alive(Dir/TEXT("client"))){Note.Reset();return true;}
    FString In=Dir/TEXT("command.json");
    static double NextPublish=0;
    const bool Command=IFileManager::Get().FileExists(*In);
    if(!Command&&FPlatformTime::Seconds()<NextPublish)return true;
    NextPublish=FPlatformTime::Seconds()+.16;
    if(Command){
        FString Text;J Cmd;
        if(IFileManager::Get().FileSize(*In)<8388608&&FFileHelper::LoadFileToString(Text,*In)
           &&FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(Text),Cmd)&&Cmd){
            FString Token=Get(Cmd,TEXT("token"));
            if(!Token.IsEmpty()&&Token!=Ack && Get(Cmd,TEXT("session"))==Session){
                Ack=Token;Result=Alive(In)?Apply(W,Cmd):TEXT("Edit expired");
            }
        }
        IFileManager::Get().Delete(*In,false,false,true);
    }
    auto* S=Current();
    Note.Reset();
    const FString ReviewFile=Dir/TEXT("review.json");
    if(S&&IFileManager::Get().FileExists(*ReviewFile)&&IFileManager::Get().FileSize(*ReviewFile)<4096){
        J Response; FString ReviewText;
        if(FFileHelper::LoadFileToString(ReviewText,*ReviewFile)&&FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(ReviewText),Response)
           &&Get(Response,TEXT("session"))==Session&&Get(Response,TEXT("id"))==Id(S)&&Get(Response,TEXT("rev"))==Revision(S)){
            Note=Get(Response,TEXT("source"))+TEXT("   /   ")+Get(Response,TEXT("proposal"))+TEXT("  ")+Get(Response,TEXT("reason"));
        }
    }
    J State=MakeShared<FJsonObject>();
    State->SetStringField(TEXT("session"),Session);
    State->SetStringField(TEXT("world"),W->GetName());
    State->SetStringField(TEXT("project"),FApp::GetProjectName());
    State->SetStringField(TEXT("workspace"),FString::Printf(TEXT("%08x"),FCrc::StrCrc32(*FPaths::ConvertRelativePathToFull(FPaths::ProjectDir()))));
    State->SetStringField(TEXT("ack"),Ack); State->SetStringField(TEXT("result"),Result);
    State->SetStringField(TEXT("id"),Id(S));State->SetStringField(TEXT("rev"),Revision(S));
    static TArray<TSharedPtr<FJsonValue>> List;
    static double NextRoster=0;
    static TWeakObjectPtr<UWorld> RosterWorld;
    if(Command||RosterWorld.Get()!=W||FPlatformTime::Seconds()>NextRoster){
    NextRoster=FPlatformTime::Seconds()+1;RosterWorld=W;List.Reset();
    for(TActorIterator<AGenesisSurface> It(W);It;++It){
        J Entry=MakeShared<FJsonObject>();
        Entry->SetStringField(TEXT("id"),Id(*It));
        Entry->SetStringField(TEXT("label"),It->GetActorLabel());
        Entry->SetBoolField(TEXT("paving"),It->Paving);
        List.Add(MakeShared<FJsonValueObject>(Entry));
    }
    }
    State->SetArrayField(TEXT("actors"),List);
    if(S){
        State->SetBoolField(TEXT("locked"),S->Locked);
        State->SetBoolField(TEXT("paving"),S->Paving);
        State->SetStringField(TEXT("label"),S->GetActorLabel());
        State->SetStringField(TEXT("report"),S->Report);
        State->SetObjectField(TEXT("values"),Values(S->Recipe));
        State->SetBoolField(TEXT("spline"),IsValid(S->SplineSource));
    }
    GenesisPlanner::Publish(W,State,Dir,Session,Command);
    const FString Data=Encode(State);
    const double Clock=FPlatformTime::Seconds();
    if(Data!=LastState||Clock-LastPublish>1){
        FString Temp=Dir/TEXT("state.tmp"),Out=Dir/TEXT("state.json");
        if(FFileHelper::SaveStringToFile(Data,*Temp,FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM)
            &&IFileManager::Get().Move(*Out,*Temp,true,false,false,true)){
            LastState=Data; LastPublish=Clock;
        }
    }
    return true;
}
void Start()
{
    Session=FGuid::NewGuid().ToString();
    Dir=FPlatformMisc::GetEnvironmentVariable(TEXT("LOCALAPPDATA"))/TEXT("GenesisStudio")/FString::FromInt(FPlatformProcess::GetCurrentProcessId());
    IFileManager::Get().MakeDirectory(*Dir,true);
    FFileHelper::SaveStringToFile(Session,*(Dir/TEXT("session")));
    Handle=FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateStatic(&Tick),.04f);
}
void Stop()
{
    Tracked.Reset();
    FTSTicker::GetCoreTicker().RemoveTicker(Handle);
    for(const TCHAR* File:{TEXT("state.json"),TEXT("session"),TEXT("command.json"),TEXT("client"),TEXT("review.json")})IFileManager::Get().Delete(*(Dir/File),false,false,true);
}
FString CaptureRegion(const FBox2D& Region)
{
    return GenesisPlanner::CaptureRegion(GEditor?GEditor->GetEditorWorldContext().World():nullptr,Dir,Region);
}
FString Launch()
{
    auto Plugin=IPluginManager::Get().FindPlugin(TEXT("GenesisPCG"));
    const FString App=FPaths::ConvertRelativePathToFull(Plugin->GetBaseDir()/TEXT("Studio/GenesisStudio.exe"));
    if(!FPaths::FileExists(App))return TEXT("GenesisStudio.exe not found");
    FProcHandle AppHandle=FPlatformProcess::CreateProc(*App,*FString::FromInt(FPlatformProcess::GetCurrentProcessId()),true,false,false,nullptr,0,nullptr,nullptr);
    if(!AppHandle.IsValid())return TEXT("Could not start Studio");
    FPlatformProcess::CloseProc(AppHandle);
    return TEXT("Studio started. Select a Genesis surface.");
}
}

