#pragma once
#include "CoreMinimal.h"
#include "Dom/JsonObject.h"
class ALandscapeProxy;
namespace GenesisPlanner {
using Json=TSharedPtr<FJsonObject>;
FString Apply(UWorld* W,const Json& Cmd,const FString& Dir);
void RestorePreview(UWorld* W);
FString ExportHoudiniLayout(UWorld* W,const FString& Filename);
struct FOverviewTile { TWeakObjectPtr<ALandscapeProxy> Proxy; FBox2D Bounds; };
FBox2D LandscapeOverview(UWorld* W,TArray<FOverviewTile>& OutTiles);
FString CaptureRegion(UWorld* W,const FString& Dir,const FBox2D& Region);
void Publish(UWorld* W,Json State,const FString& Dir,const FString& Session,bool Command);
}
