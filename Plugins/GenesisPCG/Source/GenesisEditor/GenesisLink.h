#pragma once
#include "CoreMinimal.h"
class AGenesisSurface;
namespace GenesisLink { AGenesisSurface* Current(); void Start(); void Stop(); FString Launch(); FText Review(); FString CaptureRegion(const FBox2D& Region); }
