// Fill a single shared intersection, in polar order. Reuse the exact cut edges.
for(const auto& Node:Graph.Nodes)if(Node.Owner==A&&Node.Arms.Num()>=2){
    auto Patch=[&](FVector a,FVector b,FVector c,FVector d,FColor Color){
        Quad(T.InverseTransformPosition(a),T.InverseTransformPosition(b),T.InverseTransformPosition(c),T.InverseTransformPosition(d));
        for(int s=0;s<4;++s)StripColors.Add(Color);
    };
    auto Fan=[&](FVector a,FVector b){
        Patch(Node.Pos,a,(a+b)*.5,b,Asphalt);
    };
    const FVector Up=FVector::UpVector;
    // A bend is a swept road, not two fans meeting at the centre.
    if(Node.Arms.Num()==2){
        const auto& X=Node.Arms[0];const auto& Y=Node.Arms[1];
        const double Cos=FMath::Clamp(X.Out|Y.Out,-1.,1.);
        const double L0=FVector::Dist2D(Node.Pos,X.End),L1=FVector::Dist2D(Node.Pos,Y.End);
        const double Theta=FMath::Acos(-Cos);
        const double BendR=FMath::Min(L0,L1)/FMath::Max(.001,FMath::Tan(Theta*.5));
        if(Cos<.85&&Cos>-.9999&&BendR>FMath::Max(X.Half,Y.Half)+10.){
            const double K=4./3.*FMath::Tan(Theta*.25)/FMath::Max(.001,FMath::Tan(Theta*.5));
            FVector C0=X.End,C1=X.End-X.Out*(K*L0),C2=Y.End-Y.Out*(K*L1),C3=Y.End;
            int Steps=FMath::Clamp(FMath::CeilToInt(Theta*24.),16,96);
            FVector Prior=C0,PriorSide=-X.Side;
            for(int j=1;j<=Steps;++j){
                double t=double(j)/Steps,u=1.-t,v=double(j-1)/Steps;
                FVector Center=C0*(u*u*u)+C1*(3*u*u*t)+C2*(3*u*t*t)+C3*(t*t*t);
                FVector Dir=((C1-C0)*(u*u)+(C2-C1)*(2*u*t)+(C3-C2)*(t*t)).GetSafeNormal2D();
                FVector Side=j==Steps?Y.Side:Up^Dir;
                auto Band=[&](double A0,double A1,double B0,double B1,double Z0,double Z1,FColor Tint){
                    Patch(Prior+PriorSide*FMath::Lerp(A0,A1,v)+Up*Z0,Center+Side*FMath::Lerp(A0,A1,t)+Up*Z0,
                          Center+Side*FMath::Lerp(B0,B1,t)+Up*Z1,Prior+PriorSide*FMath::Lerp(B0,B1,v)+Up*Z1,Tint);
                };
                Band(-X.Half,-Y.Half,X.Half,Y.Half,0,0,Asphalt);
                for(int d:{-1,1}){
                    const double x=d*X.Half,y=d*Y.Half;
                    const double w=d>0?X.Left:X.Right,h=d>0?Y.Right:Y.Left;
                    if(w>0||h>0){
                        const double c=x+(w>0?15*d:0),l=y+(h>0?15*d:0);
                        Band(x,y,x,y,0,15,Lip);Band(x,y,c,l,15,15,Lip);
                        Band(c,l,c+d*w,l+d*h,15,15,Stone);
                    }
                }
                Prior=Center;PriorSide=Side;
            }
            continue;
        }
    }
    for(int k=0;k<Node.Arms.Num();++k){
        const auto& X=Node.Arms[k];const auto& Y=Node.Arms[(k+1)%Node.Arms.Num()];
        FVector Start=X.End+X.Side*X.Half,Finish=Y.End-Y.Side*Y.Half;
        Fan(X.End-X.Side*X.Half,Start);
        double Reach=FMath::Min(600.,FVector::Dist2D(Start,Finish)*.4);
        auto Point=[&](double t,double LipWidth,double Walk,double Z){
            double u=1-t;
            FVector a=Start+X.Side*((X.Right>0?LipWidth:0)+X.Right*Walk);
            FVector b=Finish-Y.Side*((Y.Left>0?LipWidth:0)+Y.Left*Walk);
            double Len=FMath::Min(Reach,FVector::Dist2D(a,b)*.4);
            return a*(u*u*u)+(a-X.Out*Len)*(3*u*u*t)+(b-Y.Out*Len)*(3*u*t*t)+b*(t*t*t)+Up*Z;
        };
        for(int j=0;j<12;++j){
            double t=j/12.,u=(j+1)/12.;
            Fan(Point(t,0,0,0),Point(u,0,0,0));
            if(X.Right>0||Y.Left>0){
                Patch(Point(t,0,0,0),Point(u,0,0,0),Point(u,0,0,15),Point(t,0,0,15),Lip);
                Patch(Point(t,0,0,15),Point(u,0,0,15),Point(u,15,0,15),Point(t,15,0,15),Lip);
                Patch(Point(t,15,0,15),Point(u,15,0,15),Point(u,15,1,15),Point(t,15,1,15),Stone);
            }
        }
    }
}
