#pragma once
#include "CoreMinimal.h"
#include "Dom/JsonObject.h"
#include "Serialization/JsonSerializer.h"

// The bridge and the editor share the same validation boundary. No UObject writes here.
namespace GenesisCore {
constexpr int32 Schema=7;
struct FRecord {
    int32 Seed=0;
    bool Manual=false;
    FString Origin=TEXT("Manual"),Style;
    FGuid City,Parent;
    TArray<FGuid> Roads;
    bool Read(const FString& Meta) {
        if(Meta.IsEmpty()){Origin=TEXT("Legacy");return true;}
        TSharedPtr<FJsonObject> Root;
        if(!FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(Meta),Root)||!Root)return false;
        int32 Format=0;
        if(Root->HasField(TEXT("schema"))&&(!Root->TryGetNumberField(TEXT("schema"),Format)||Format<0||Format>Schema))return false;
        Root->TryGetNumberField(TEXT("seed"),Seed);
        Root->TryGetBoolField(TEXT("manual"),Manual);
        Root->TryGetStringField(TEXT("source"),Origin);
        Root->TryGetStringField(TEXT("style"),Style);
        FString Id;
        if(Root->TryGetStringField(TEXT("city"),Id)&&!FGuid::Parse(Id,City))return false;
        if(Root->TryGetStringField(TEXT("block"),Id)&&!FGuid::Parse(Id,Parent))return false;
        TArray<FString> Refs;
        if(Root->TryGetStringArrayField(TEXT("roads"),Refs)){
            if(Refs.Num()>256)return false;
            for(const FString& Value:Refs){
                FGuid Road;
                if(!FGuid::Parse(Value,Road)||!Road.IsValid())return false;
                Roads.AddUnique(Road);
            }
        }
        return Style.Len()<=80&&Origin.Len()<=48;
    }
};
inline bool ValidOutline(const TArray<FVector>& Points,bool Loop){
    const int32 N=Points.Num(),Count=Loop?N:N-1;
    double Area=0;
    for(int32 I=0;I<Count;++I){
        FVector2D A(Points[I]),B(Points[(I+1)%N]);
        Area+=(A-FVector2D(Points[0]))^(B-FVector2D(Points[0]));
        for(int32 J=I+2;J<Count;++J){
            if(Loop&&I==0&&J==Count-1)continue;
            FVector2D C(Points[J]),D(Points[(J+1)%N]);
            FBox2D Box(ForceInit),Other(ForceInit);Box+=A;Box+=B;Other+=C;Other+=D;
            if(Box.Intersect(Other)&&((B-A)^(C-A))*((B-A)^(D-A))<=0&&
               ((D-C)^(A-C))*((D-C)^(B-C))<=0)return false;
        }
    }
    return !Loop||FMath::Abs(Area)>1;
}
}
