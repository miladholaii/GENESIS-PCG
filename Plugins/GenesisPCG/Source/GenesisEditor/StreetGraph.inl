// World-space seams. Built once per dirty snapshot, shared by every participating mesh.
struct FStreetPath {
    Actor* Owner;
    TArray<FVector> P;
    TArray<double> Dist;
    TArray<bool> Trim;
    double Half,L,R,Drain,Inner=300,Divider=0;
    TArray<int> Bends;
    FVector Side(int i) const {
        return FVector::UpVector^(P[FMath::Min(i+1,P.Num()-1)]-P[FMath::Max(0,i-1)]).GetSafeNormal2D();
    }
};
struct FStreetArm {
    FVector End,Out,Side;
    double Half,Left,Right,Drain,Divider;
};
struct FStreetNode {
    FVector Pos;
    TMap<int,int> Hits;
    TArray<FStreetArm> Arms;
    Actor* Owner=nullptr;
};
struct FStreetGraph {
    TArray<FStreetPath> Paths;
    TArray<FStreetNode> Nodes;
    TMap<Actor*,int> Index;
    void Build(UWorld* W){
        TArray<Actor*> Roads;
        for(TActorIterator<Actor> It(W);It;++It)
            if(It->ShowVolume&&!It->Path->IsClosedLoop()&&It->Path->GetNumberOfSplinePoints()>1&&
               (It->Layer==TEXT("Street")||It->Layer==TEXT("Alley")))Roads.Add(*It);
        Roads.Sort([](const Actor& A,const Actor& B){return A.FeatureId.ToString()<B.FeatureId.ToString();});
        TArray<ALandscapeProxy*> Land;
        for(TActorIterator<ALandscapeProxy> It(W);It;++It)Land.Add(*It);
        struct FSeg {int Path,I; FBox2D Box;};
        TArray<FSeg> Segs;
        for(auto* A:Roads){
            auto* S=A->Path.Get();
            bool Main=A->Layer==TEXT("Street");
            FStreetPath F;
            F.Owner=A; F.Half=A->SizeCm*.5; F.Drain=0.;
            F.L=F.R=Main?325.:200.;
            Json J;
            if(FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(A->PlanningData),J)&&J){
                double SectionVer=0,Angle=0;
                double Inner=0,Median=160;bool Divide=true;
                if(J->TryGetNumberField(TEXT("bendRadius"),Inner)&&Inner>0)F.Inner=FMath::Clamp(Inner,50.,3000.);
                J->TryGetNumberField(TEXT("median"),Median);J->TryGetBoolField(TEXT("divide"),Divide);
                if(Main&&Divide&&F.Half>=400)F.Divider=FMath::Clamp(Median*.5,50.,F.Half-300.);
                J->TryGetNumberField(TEXT("sectionVersion"),SectionVer);J->TryGetNumberField(TEXT("arcAngle"),Angle);
                if(SectionVer>0||Angle>0){J->TryGetNumberField(TEXT("walkL"),F.L);J->TryGetNumberField(TEXT("walkR"),F.R);}
            }
            const bool Graded=A->PlanningData.Contains(TEXT("\"engineered\":true"));
            // Keep kilometre-scale blockouts within the editor's mesh and package budget.
            double StepCm=S->GetSplineLength()>40000.?110.:50.;
            for(int i=0;i<S->GetNumberOfSplinePoints();++i){
                bool LastPoint=i+1==S->GetNumberOfSplinePoints();
                if(i>0&&!LastPoint&&S->GetSplinePointType(i-1)==ESplinePointType::Linear&&S->GetSplinePointType(i)==ESplinePointType::Linear){
                    auto Prev=S->GetLocationAtSplinePoint(i-1,ESplineCoordinateSpace::World);
                    auto Here=S->GetLocationAtSplinePoint(i,ESplineCoordinateSpace::World);
                    auto Next=S->GetLocationAtSplinePoint(i+1,ESplineCoordinateSpace::World);
                    if(((Here-Prev).GetSafeNormal2D()|(Next-Here).GetSafeNormal2D())<.96)F.Bends.Add(F.P.Num());
                }
                int N=LastPoint?1:FMath::Clamp(FMath::CeilToInt((S->GetDistanceAlongSplineAtSplinePoint(i+1)-S->GetDistanceAlongSplineAtSplinePoint(i))/StepCm),S->GetSplinePointType(i)==ESplinePointType::Linear?1:12,512);
                for(int j=0;j<N;++j){
                    FVector Q=S->GetLocationAtSplineInputKey(i+float(j)/N,ESplineCoordinateSpace::World);
                    if(Graded&&!LastPoint){
                        FVector B=S->GetLocationAtSplinePoint(i,ESplineCoordinateSpace::World),C=S->GetLocationAtSplinePoint(i+1,ESplineCoordinateSpace::World);
                        double Len=FVector::Dist2D(B,C),Flat=FMath::Min(500.,Len*.22);
                        double U=FMath::Clamp((Len*j/N-Flat)/FMath::Max(.01,Len-2*Flat),0.,1.);
                        Q.Z=FMath::Lerp(B.Z,C.Z,U*U*(3.-2.*U));
                    }else if(!Graded)for(auto* L:Land){
                        auto Z=L->GetHeightAtLocation(Q);if(Z.IsSet()){Q.Z=Z.GetValue();break;}
                    }
                    Q.Z+=22.;
                    F.Dist.Add(F.P.IsEmpty()?0.:F.Dist.Last()+FVector::Dist2D(F.P.Last(),Q));
                    F.P.Add(Q);
                }
            }
            if(F.P.Num()>=12000)continue;
            F.Trim.Init(false,F.P.Num());
            for(int i=1;i<F.P.Num();++i){
                FBox2D Box(ForceInit);Box+=FVector2D(F.P[i-1]);Box+=FVector2D(F.P[i]);
                Segs.Add({Paths.Num(),i,Box.ExpandBy(1.)});
            }
            Index.Add(A,Paths.Num());Paths.Add(MoveTemp(F));
        }
        // 2D broad phase. Test endpoints too, including collinear continuations.
        TMap<FIntPoint,TArray<int>> Cells,Clusters;
        auto Cell=[](FVector2D P,double Step){return FIntPoint(FMath::FloorToInt(P.X/Step),FMath::FloorToInt(P.Y/Step));};
        for(int k=0;k<Segs.Num();++k){
            const auto& A=Segs[k];
            auto Lo=Cell(A.Box.Min,500),Hi=Cell(A.Box.Max,500);
            for(int x=Lo.X;x<=Hi.X;x++)for(int y=Lo.Y;y<=Hi.Y;y++){
                auto& Bin=Cells.FindOrAdd(FIntPoint(x,y));
                for(int h:Bin){
                    const auto& B=Segs[h];
                    if(A.Path==B.Path||!A.Box.Intersect(B.Box))continue;
                    const auto& U=Paths[A.Path].P;const auto& V=Paths[B.Path].P;
                    FVector2D a(U[A.I-1]),b(U[A.I]),c(V[B.I-1]),d(V[B.I]);
                    FVector2D E=b-a,G=d-c,Q;
                    double Den=E^G;
                    if(FMath::Abs(Den)>.00001){
                        double t=((c-a)^G)/Den,u=((c-a)^E)/Den;
                        if(t<-.00001||t>1.00001||u<-.00001||u>1.00001){
                            // Projection onto an independently sampled curve may differ by sub-centimetres.
                            auto Touch=[](FVector2D Pt,FVector2D P,FVector2D D){
                                double Param=FMath::Clamp(((Pt-P)|D)/FMath::Max(.0001,D.SizeSquared()),0.,1.);
                                return (Pt-P-D*Param).SizeSquared()<=1.;
                            };
                            if(A.I==1&&Touch(a,c,G))Q=a;
                            else if(A.I==U.Num()-1&&Touch(b,c,G))Q=b;
                            else if(B.I==1&&Touch(c,a,E))Q=c;
                            else if(B.I==V.Num()-1&&Touch(d,a,E))Q=d;
                            else continue;
                        }else Q=a+t*E;
                    }else if(a.Equals(c,1.)||a.Equals(d,1.))Q=a;
                    else if(b.Equals(c,1.)||b.Equals(d,1.))Q=b;
                    else continue;
                    auto Key=Cell(Q,50);int Found=INDEX_NONE;
                    for(int dx=-1;dx<=1;dx++)for(int dy=-1;dy<=1;dy++)
                        if(auto* Ids=Clusters.Find(Key+FIntPoint(dx,dy)))for(int Id:*Ids)
                            if((FVector2D(Nodes[Id].Pos)-Q).Size()<25)Found=Id;
                    if(Found==INDEX_NONE){
                        Found=Nodes.AddDefaulted();Clusters.FindOrAdd(Key).Add(Found);Nodes[Found].Pos=FVector(Q,0);
                    }
                    auto& Node=Nodes[Found];
                    Node.Hits.Add(A.Path,A.I-((a-Q).SizeSquared()<(b-Q).SizeSquared()));
                    Node.Hits.Add(B.Path,B.I-((c-Q).SizeSquared()<(d-Q).SizeSquared()));
                }
                Bin.Add(k);
            }
        }
        for(int p=0;p<Paths.Num();++p)for(int i:Paths[p].Bends){
            if(Nodes.ContainsByPredicate([&](const FStreetNode& N){return N.Hits.Contains(p)&&FVector::Dist2D(N.Pos,Paths[p].P[i])<25.;}))continue;
            auto& N=Nodes.AddDefaulted_GetRef();N.Pos=Paths[p].P[i];N.Hits.Add(p,i);
        }
        TArray<TArray<int>> Stops;Stops.SetNum(Paths.Num());
        for(auto& Node:Nodes)for(auto H:Node.Hits)Stops[H.Key].AddUnique(H.Value);
        for(auto& Row:Stops)Row.Sort();
        for(auto& Node:Nodes){
            double Z=0,Radius=0;int First=MAX_int32;
            for(auto H:Node.Hits){
                auto& F=Paths[H.Key];Z+=F.P[H.Value].Z;First=FMath::Min(First,H.Key);
                Radius=FMath::Max(Radius,F.Half+F.Drain+FMath::Max(F.L,F.R)+120.);
            }
            Node.Pos.Z=Z/Node.Hits.Num();Node.Owner=Paths[First].Owner;
            TArray<FVector> Directions;
            double Desired=0;
            for(auto H:Node.Hits){
                auto& F=Paths[H.Key];int i=H.Value;
                Desired=FMath::Max(Desired,F.Half+FMath::Max(F.Inner,F.Drain+FMath::Max(F.L,F.R)+35.));
                for(int d:{-1,1})if(F.P.IsValidIndex(i+d))Directions.Add((F.P[i+d]-F.P[i]).GetSafeNormal2D());
            }
            if(Directions.Num()==2){
                double Cos=FMath::Clamp(Directions[0]|Directions[1],-.999,.999);
                if(Cos<.85&&Cos>-.999)Radius=FMath::Max(Radius,Desired*FMath::Sqrt((1+Cos)/(1-Cos)));
            }
            for(auto H:Node.Hits){
                auto& F=Paths[H.Key];int i=H.Value;
                const auto& Row=Stops[H.Key];int Slot=Row.Find(i);
                F.P[i].Z=Node.Pos.Z;
                for(int Dir:{-1,1}){
                    int j=i;
                    int Limit=Dir<0?0:F.P.Num()-1;
                    if(Row.IsValidIndex(Slot+Dir)){
                        int Span=FMath::Abs(i-Row[Slot+Dir]);
                        Limit=i+Dir*FMath::Max(1,(Span-1)/2);
                    }
                    if(i==Limit)continue;
                    while(j!=Limit&&FMath::Abs(F.Dist[j]-F.Dist[i])<Radius){
                        F.Trim[FMath::Max(j,j+Dir)]=true;j+=Dir;
                    }
                    // Blend both ends of each approach to the same horizontal cross section.
                    for(int t=j;;t+=Dir){
                        double w=FMath::Clamp(FMath::Abs(F.Dist[t]-F.Dist[j])/450.,0.,1.);
                        F.P[t].Z=FMath::Lerp(Node.Pos.Z,F.P[t].Z,w*w*(3-2*w));
                        if(t==Limit||w>=1)break;
                    }
                    FVector Out=(F.P[j]-Node.Pos).GetSafeNormal2D();
                    Node.Arms.Add({F.P[j],Out,F.Side(j)*Dir,F.Half,Dir>0?F.L:F.R,Dir>0?F.R:F.L,F.Drain,F.Divider});
                }
            }
            if(Node.Arms.Num()>1)UE_LOG(LogTemp,Verbose,TEXT("Genesis082 junction arms=%d"),Node.Arms.Num());
            Node.Arms.Sort([](const FStreetArm& A,const FStreetArm& B){return FMath::Atan2(A.Out.Y,A.Out.X)<FMath::Atan2(B.Out.Y,B.Out.X);});
        }
    }
};
