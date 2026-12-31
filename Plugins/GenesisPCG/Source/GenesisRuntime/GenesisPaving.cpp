#include "GenesisSurface.h"
#include "ImageUtils.h"
#include "ImageCore.h"

bool FGenesisBuffer::Floor(const FGenesisRecipe& R)
{
    FImage Image;
    const bool PNG=R.Pattern==EGenesisPattern::PNG;
    if(PNG){
        FString File=R.Mask.FilePath;
        if(File.IsEmpty() || (!FPaths::FileExists(File) && File.EndsWith(TEXT("GenesisPCG/Content/Python/mask.png"))))
            File=FPaths::ProjectPluginsDir()/TEXT("GenesisPCG/Content/Python/mask.png");
        if(!FImageUtils::LoadImage(*File,Image)||Image.SizeX<2||Image.SizeY<2)return Fail(TEXT("Choose a readable PNG mask"));
        Image.ChangeFormat(ERawImageFormat::G8,EGammaSpace::sRGB);
    }
    FBox2D Bounds(ForceInit);
    if(R.ClipToPath){ for(auto P:R.Path)Bounds+=FVector2D(P); }
    else{Bounds+=FVector2D::ZeroVector;Bounds+=FVector2D(R.Width,R.Depth);}
    const double W=Bounds.GetSize().X,H=Bounds.GetSize().Y;
    if(W<1||H<1||R.StoneSize<1)return Fail(TEXT("Invalid paving dimensions"));
    // Author all markings on one reference lattice. Tessellation is a separate pass.
    constexpr int Res=288;
    int X=FMath::Max(2,FMath::RoundToInt(Res*W/FMath::Max(W,H)))+1;
    int Y=FMath::Max(2,FMath::RoundToInt(Res*H/FMath::Max(W,H)))+1;
    const double Dx=W/(X-1),Dy=H/(Y-1),S=R.StoneSize;
    TArray<int32> Key,Group,Dist;
    Key.Init(-1,X*Y); Group.Init(-1,X*Y);Dist.Init(0,X*Y);
    auto Inside=[&](FVector2D P){
        bool In=false;
        for(int i=0,j=R.Path.Num()-1;i<R.Path.Num();j=i++){
            auto A=R.Path[i],B=R.Path[j];
            const double Cross=(B.X-A.X)*(P.Y-A.Y)-(B.Y-A.Y)*(P.X-A.X);
            if(FMath::Abs(Cross)<.00001 && P.X>=FMath::Min(A.X,B.X)-.000001 && P.X<=FMath::Max(A.X,B.X)+.000001 &&
               P.Y>=FMath::Min(A.Y,B.Y)-.000001 && P.Y<=FMath::Max(A.Y,B.Y)+.000001)return true;
            if((A.Y>P.Y)!=(B.Y>P.Y) && P.X<(B.X-A.X)*(P.Y-A.Y)/(B.Y-A.Y)+A.X)In=!In;
        }
        return In;
    };
    const uint32 Seed=HashCombineFast(R.Seed,R.Tile);
    auto ID=[](int A,int B){return int32(HashCombineFast(A,B)&0x7fffffff);};
    for(int y=0;y<Y;y++)for(int x=0;x<X;x++){
        int i=y*X+x;
        double U=x*Dx,Vy=y*Dy;
        FVector2D Pos=Bounds.Min+FVector2D(U,Vy);
        V.Emplace(Pos.X,Pos.Y,-R.RecessCm);
        UV.Emplace(U/100,Vy/100);Mask.Emplace(0,0);Identity.Emplace(0,0);
        Color.Emplace(.19f,.132f,.087f,1);
        if(R.ClipToPath&&!Inside(Pos)){Key[i]=-2;continue;}
        if(PNG){
            int ix=FMath::RoundToInt(double(x)*(Image.SizeX-1)/(X-1)),iy=FMath::RoundToInt(double(y)*(Image.SizeY-1)/(Y-1));
            if(Image.AsG8()[int64(iy)*Image.SizeX+ix]>=128)Key[i]=1;
        }else if(R.Pattern==EGenesisPattern::Flagstone){
            double Best=DBL_MAX;
            for(int a=int(U/S)-1;a<=int(U/S)+1;a++)for(int b=int(Vy/S)-1;b<=int(Vy/S)+1;b++){
                FRandomStream J(ID(a,b)^Seed);
                double D=FMath::Square(U/S-a-.1-.8*J.FRand())+FMath::Square(Vy/S-b-.1-.8*J.FRand());
                if(D<Best){Best=D;Key[i]=ID(a,b);}
            }
        }else if(R.Pattern==EGenesisPattern::Herringbone){
            int a=int(2*U/S),b=int(2*Vy/S);
            const int M=(a-b+4*Y+4*X)%4;
            if(M==1)--a;
            if(M==2)--b;
            Key[i]=ID(a,b);
        }else{
            int b=int(Vy/(R.Pattern==EGenesisPattern::Square?S:S*.55f));
            Key[i]=ID(int(U/S+(b%2&&R.Pattern==EGenesisPattern::Brick?.5:0)),b);
        }
    }
    auto Adjacent=[X,Y](int i,auto Fn){
        if(i%X)Fn(i-1);
        if(i%X<X-1)Fn(i+1);
        if(i>=X)Fn(i-X);
        if(i<X*(Y-1))Fn(i+X);
    };
    TSet<uint32> Used;
    for(int i=0;i<X*Y;i++){
        if(Key[i]<0||Group[i]>=0)continue;
        ++Stones;
        TArray<int> Cell={i},Front;
        Group[i]=i;
        FVector2D Center(0,0);
        for(int k=0;k<Cell.Num();k++){
            int u=Cell[k]; Center+=FVector2D(u%X,u/X);
            bool Rim=false;
            Adjacent(u,[&](int v){
                if(Key[u]!=Key[v])Rim=true;
                else if(Group[v]<0){Cell.Add(v);Group[v]=i;}
            });
            if(Rim||u%X==0||u%X==X-1||u<X||u>=X*(Y-1)){Front.Add(u);Dist[u]=1;}
        }
        Center/=Cell.Num();
        const int Edges=Front.Num();
        for(int k=0;k<Front.Num();k++){
            int u=Front[k];
            Adjacent(u,[&](int v){if(Group[v]==i&&!Dist[v]){Dist[v]=Dist[u]+1;Front.Add(v);}});
        }
        FRandomStream J(HashCombineFast(Seed,PNG?i:Key[i]));
        double Level=J.FRandRange(-R.Relief,R.Relief);
        const double Angle=J.FRand()*6.283185,Scale=J.FRandRange(.8f,1.3f);
        const FVector2D Shift(J.FRand()*8,J.FRand()*8);
        const float Shade=J.FRandRange(.36f,.93f);
        for(int u:Cell){
            float Face=FMath::Clamp(float(((Dist[u]-.5f)*Dx-R.JointCm*.5f)/FMath::Max(.5f,Dx)),0.f,1.f);
            if(Dist[u]<=2 && J.FRand()<R.ChipChance)Face*=J.FRandRange(.04f,.6f);
            Identity[u]=FVector2D(Stones%1024,Stones/1024);
            V[u].Z=FMath::Lerp(double(-R.RecessCm),Level,double(Face));
            Mask[u]=FVector2D(Face,0);
            Color[u]=FLinearColor::LerpUsingHSV(Color[u],FLinearColor(.74f,.64f,.49f)*Shade,Face);
            Color[u].A=1;
            UV[u]=UV[u].GetRotated(FMath::RadiansToDegrees(Angle))*Scale+Shift;
        }
        if(Cell.Num()<36||Edges==0||J.FRand()>=R.CrackChance)continue;
        for(int Attempt=0;Attempt<8;Attempt++){
            const int Root=Front[J.RandRange(0,Edges-1)];
            FVector2D Start(Root%X,Root/X);
            double Dir=FMath::Atan2(Center.Y-Start.Y,Center.X-Start.X)+J.FRandRange(-.4f,.4f);
            TArray<int> Trace;
            TArray<FVector2D> Samples;
            auto Walk=[&](FVector2D Q,double Theta,int Steps){
                for(int k=0;k<Steps;k++){
                    int a=FMath::RoundToInt(Q.X),b=FMath::RoundToInt(Q.Y),u=a+b*X;
                    if(a<0||b<0||a>=X||b>=Y||Group[u]!=i)break;
                    if(Mask[u].X>.25f){Trace.Add(u);Samples.Add(Q);}
                    Theta+=J.FRandRange(-.39f,.39f);
                    Q+=FVector2D(FMath::Cos(Theta),FMath::Sin(Theta))*.61;
                }
            };
            Walk(Start,Dir,FMath::CeilToInt(FMath::Sqrt(double(Cell.Num()))*J.FRandRange(1.35,2.1)));
            if(Trace.Num()<5)continue;
            int Fork=Trace[Trace.Num()/2];
            Walk(FVector2D(Fork%X,Fork/X),Dir+(J.FRand()<.5?1.1:-1.1),Trace.Num()/2);
            Trace.Sort();
            uint32 Signature=0;
            int Prev=-1;
            for(int u:Trace)if(u!=Prev){Signature=HashCombineFast(Signature,u-Trace[0]);Prev=u;}
            if(Used.Contains(Signature))continue;
            Used.Add(Signature);++Cracks;
            // Sample a continuous, tapering groove instead of punching isolated pixels.
            for(int k=0;k<Samples.Num();k++){
                const FVector2D Q=Samples[k];
                const int X0=FMath::RoundToInt(Q.X),Y0=FMath::RoundToInt(Q.Y);
                for(int y=FMath::Max(0,Y0-1);y<=FMath::Min(Y-1,Y0+1);y++)
                for(int x=FMath::Max(0,X0-1);x<=FMath::Min(X-1,X0+1);x++){
                    const int u=x+y*X;
                    if(Group[u]!=i)continue;
                    const double D=FVector2D::Distance(FVector2D(x,y),Q);
                    const double Groove=FMath::Clamp((1.38-D)*(.99-.24*k/Samples.Num()),0.,1.)*Mask[u].X;
                    Mask[u].Y=FMath::Max(Mask[u].Y,Groove);
                }
            }
            for(int u:Cell){
                float Cut=Mask[u].Y;
                V[u].Z-=R.RecessCm*.64*Cut;
                Color[u]*=1.f-.56f*Cut;
                Color[u].A=1.f;
            }
            break;
        }
    }
    if(!Stones)return Fail(TEXT("No white stone found within boundary"));
    DetailHash=FCrc::MemCrc32(Identity.GetData(),Identity.Num()*sizeof(FVector2D));
    DetailHash=FCrc::MemCrc32(Mask.GetData(),Mask.Num()*sizeof(FVector2D),DetailHash);
    const int Target=FMath::Clamp(R.Resolution,32,512);
    if(Target!=Res){
        const int NX=FMath::Max(2,FMath::RoundToInt(Target*W/FMath::Max(W,H)))+1;
        const int NY=FMath::Max(2,FMath::RoundToInt(Target*H/FMath::Max(W,H)))+1;
        auto OldV=MoveTemp(V); auto OldUV=MoveTemp(UV); auto OldID=MoveTemp(Identity);
        auto OldMask=MoveTemp(Mask); auto OldColor=MoveTemp(Color);
        Key.SetNumZeroed(NX*NY);
        V.Reserve(NX*NY); UV.Reserve(NX*NY); Identity.Reserve(NX*NY); Mask.Reserve(NX*NY); Color.Reserve(NX*NY);
        for(int y=0;y<NY;y++)for(int x=0;x<NX;x++){
            double fx=double(x)/(NX-1),fy=double(y)/(NY-1);
            FVector2D P=Bounds.Min+FVector2D(W*fx,H*fy);
            double U=fx*(X-1),D=fy*(Y-1);
            int k=FMath::RoundToInt(U)+X*FMath::RoundToInt(D);
            int ax=FMath::Min(int(U),X-2),ay=FMath::Min(int(D),Y-2),b=ax+ay*X;
            auto Blend=[&](const auto& Array){
                return FMath::Lerp(FMath::Lerp(Array[b],Array[b+1],float(U-ax)),FMath::Lerp(Array[b+X],Array[b+X+1],float(U-ax)),float(D-ay));
            };
            Key[x+y*NX]=(R.ClipToPath&&!Inside(P))?-2:0;
            V.Emplace(P.X,P.Y,Blend(OldV).Z);
            Identity.Add(OldID[k]); Mask.Add(Blend(OldMask)); Color.Add(Blend(OldColor));
            bool Same=OldID[b]==OldID[k]&&OldID[b+1]==OldID[k]&&OldID[b+X]==OldID[k]&&OldID[b+X+1]==OldID[k];
            UV.Add(Same?Blend(OldUV):OldUV[k]);
        }
        X=NX;Y=NY;
    }
    for(int y=0;y<Y-1;y++)for(int x=0;x<X-1;x++){
        int a=y*X+x,b=a+1,c=a+X,d=c+1;
        if(Key[a]!=-2&&Key[b]!=-2&&Key[c]!=-2)I.Append({a,c,b});
        if(Key[b]!=-2&&Key[c]!=-2&&Key[d]!=-2)I.Append({b,c,d});
    }
    for(int u=0;u<V.Num();u++){
        FVector A=V[u%X<X-1?u+1:u]-V[u%X?u-1:u];
        FVector B=V[u<X*(Y-1)?u+X:u]-V[u>=X?u-X:u];
        N.Add((A^B).GetSafeNormal());T.Emplace(A.GetSafeNormal(),false);
    }
    return I.Num()>0||Fail(TEXT("Boundary too narrow for resolution"));
}



