using System;
namespace RMV1.Materials
{
    public static class PaperGeometry
    {
        // Lines/points have legitimate zero-width extents. Give their strokes a small
        // occupied area; never treat invalid or unbounded AS extents as blank paper.
        public static PaperBox FromExtents(double x0,double y0,double x1,double y1,string source,string layer)
        {
            foreach(double v in new[]{x0,y0,x1,y1})
                if(!double.IsFinite(v)||Math.Abs(v)>=1E15)throw new InvalidOperationException("Limites não finitos/ilimitados: "+source);
            if(x1<x0||y1<y0)throw new InvalidOperationException("Limites invertidos: "+source);
            if(x1-x0<0.1){double x=(x0+x1)/2;x0=x-0.05;x1=x+0.05;}
            if(y1-y0<0.1){double y=(y0+y1)/2;y0=y-0.05;y1=y+0.05;}
            return new PaperBox{X0=x0,Y0=y0,X1=x1,Y1=y1,Source=source,Layer=layer};
        }
    }
}
