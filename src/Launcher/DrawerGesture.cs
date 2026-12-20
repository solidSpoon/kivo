using System;
using System.Windows;

namespace Kivo;

internal sealed class DrawerGesture
{
    Point origin;
    double initialOffset;
    public bool Active {get;private set;}
    public bool CanTap {get;private set;}
    public void Begin(Point point,double scroll)
    {
        origin=point;
        initialOffset=scroll;
        CanTap=Active=true;
    }
    public double Move(Point point)
    {
        var delta=point-origin;
        if(delta.LengthSquared>=12*12) CanTap=false;
        return CanTap?initialOffset:initialOffset-delta.Y;
    }
    public void Cancel()=>Active=CanTap=false;
}

// Remote touchpads can emit many wheel deltas for a single stroke.
// Two rows are available immediately, then replenish at four rows per second.
internal sealed class DrawerWheel
{
    const double Row=92;
    double budget=2*Row;
    long last;
    int direction;
    public double Distance(int delta,long now)
    {
        if(delta==0)return 0;
        int sign=Math.Sign(delta);
        if(sign!=direction || now-last>=220)budget=2*Row;
        else budget=Math.Min(2*Row,budget+Math.Max(0,now-last)*.004*Row);
        last=now;
        direction=sign;
        var amount=Math.Min(budget,Math.Min(1,Math.Abs((double)delta)/120)*Row*.62);
        budget-=amount;
        return -sign*amount;
    }
}
