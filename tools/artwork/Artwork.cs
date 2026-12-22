using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

public static class LauncherArtwork
{
    private static Color C(string hex) { return ColorTranslator.FromHtml(hex); }
    private static Color A(int a, string hex) { return Color.FromArgb(a, C(hex)); }
    private static void Poly(Graphics g, Brush b, params PointF[] p) { g.FillPolygon(b, p); }
    private static PointF P(float x, float y) { return new PointF(x, y); }
    private static void Glow(Graphics g, float x, float y, float w, float h, Color center) {
        using (var path = new GraphicsPath()) {
            path.AddEllipse(x-w/2,y-h/2,w,h);
            using (var brush = new PathGradientBrush(path)) {
                brush.CenterColor=center;
                brush.SurroundColors=new Color[] { Color.FromArgb(0,center.R,center.G,center.B) };
                g.FillPath(brush,path);
            }
        }
    }
    private static void Line(Graphics g, Color c, float width, float x1, float y1, float x2, float y2) {
        using (var p = new Pen(c,width)) g.DrawLine(p,x1,y1,x2,y2);
    }
    private static void Building(Graphics g, Random r, int x, int baseline, int w, int h, int depth, int layer) {
        int y=baseline-h, dy=depth/2;
        string[] fronts={"#2C2451","#36265F","#302652","#242343","#382D68"};
        string[] tops={"#7252A9","#5B50A4","#7752B6","#405B9F"};
        Color front=C(fronts[r.Next(fronts.Length)]);
        using (var face=new LinearGradientBrush(new Rectangle(x,y,w,h),front,C("#17182F"),90f))
            Poly(g,face,P(x,y),P(x+w,y),P(x+w,baseline),P(x,baseline));
        using (var side=new SolidBrush(C("#19192F")))
            Poly(g,side,P(x+w,y),P(x+w+depth,y-dy),P(x+w+depth,baseline-dy),P(x+w,baseline));
        using (var roof=new SolidBrush(C(tops[r.Next(tops.Length)])))
            Poly(g,roof,P(x,y),P(x+depth,y-dy),P(x+w+depth,y-dy),P(x+w,y));
        Color edge=layer==0 ? A(130,"#7C65CB") : A(210,r.Next(2)==0 ? "#AF76FF" : "#719CFF");
        Line(g,edge,1.3f,x,y,x+w,y);
        Line(g,A(95,"#7958BC"),.9f,x+w,y,x+w,baseline);
        Line(g,A(100,"#8A67D0"),.8f,x+w,y,x+w+depth,y-dy);
        int stepX=layer==0 ? 6 : 8, stepY=layer==0 ? 8 : 10;
        string[] lights={"#AA7DF5","#7A99FF","#C995FF","#725FB8","#5B62A0"};
        for(int yy=y+6;yy<baseline-4;yy+=stepY) {
            bool band=r.NextDouble()>.16;
            for(int xx=x+4;xx<x+w-3;xx+=stepX) {
                if (!band || r.NextDouble()<.36) continue;
                Color light=C(lights[r.Next(lights.Length)]);
                using(var brush=new SolidBrush(Color.FromArgb(layer==0?100:180,light))) {
                    g.FillRectangle(brush,xx,yy,layer==0?2:3,layer==0?3:4);
                }
            }
        }
        if(layer>0 && r.NextDouble()>.55) {
            float ax=x+w*.65f;
            Line(g,A(190,"#AD82FF"),1,ax,y-2,ax,y-15);
            using(var dot=new SolidBrush(C("#D9B4FF"))) g.FillEllipse(dot,ax-1.5f,y-17,3,3);
        }
        if(layer==2 && r.NextDouble()>.5) {
            Line(g,A(200,"#9C6CFF"),1.5f,x+2,y+3,x+2,baseline-2);
        }
        if(layer==2 && w>26 && r.NextDouble()>.48) {
            Color neon=A(225,r.Next(2)==0 ? "#DB79FF" : "#648FFF");
            int sy=y+12;
            using(var sign=new SolidBrush(Color.FromArgb(135,neon.R,neon.G,neon.B)))
                g.FillRectangle(sign,x+5,sy,w-11,8);
            Line(g,neon,1,x+6,sy+2,x+w-7,sy+2);
            Line(g,neon,1,x+7,sy+5,x+w-11,sy+5);
        }
    }
    public static void Save(string path) {
        const int width=1600, height=410;
        using(var bitmap=new Bitmap(width,height,PixelFormat.Format32bppPArgb))
        using(var g=Graphics.FromImage(bitmap)) {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            var r=new Random(4127);
            using(var sky=new LinearGradientBrush(new Rectangle(0,0,width,height),C("#171126"),C("#161429"),90f)) {
                var blend=new ColorBlend();
                blend.Positions=new float[] {0,.36f,.72f,1};
                blend.Colors=new Color[] {C("#171126"),C("#30214F"),C("#674197"),C("#17152B")};
                sky.InterpolationColors=blend;
                g.FillRectangle(sky,0,0,width,height);
            }
            Glow(g,1240,180,850,440,A(135,"#8159F0"));
            Glow(g,1430,245,520,240,A(125,"#416DFF"));
            for(int i=0;i<290;i++) {
                int x=r.Next(550,width), y=r.Next(5,235);
                int alpha=r.Next(35,150);
                using(var star=new SolidBrush(Color.FromArgb(alpha,210,195,255)))
                    g.FillEllipse(star,x,y,r.Next(1,3),r.Next(1,3));
            }
            Glow(g,1324,86,225,225,A(70,"#AE78FF"));
            using(var moon=new LinearGradientBrush(new Rectangle(1260,23,128,128),A(210,"#B28DFF"),A(130,"#6642A9"),90f))
                g.FillEllipse(moon,1260,23,128,128);
            using(var disk=new GraphicsPath()) {
                disk.AddEllipse(1260,23,128,128);
                var saved=g.Save(); g.SetClip(disk,CombineMode.Intersect);
                for(int yy=92;yy<155;yy+=7)
                    Line(g,A(95,"#513481"),1.6f,1255,yy,1392,yy);
                g.Restore(saved);
            }
            using(var ring=new Pen(A(120,"#C0A1FF"),1.4f)) {
                g.DrawEllipse(ring,1249,12,150,150);
                g.DrawArc(ring,1240,3,168,168,205,108);
            }
            using(var mountain=new SolidBrush(C("#39285F")))
                Poly(g,mountain,P(550,300),P(680,246),P(735,259),P(835,195),P(902,226),P(978,183),
                    P(1050,223),P(1124,207),P(1210,243),P(1300,198),P(1380,226),P(1480,179),P(1600,226),P(1600,340),P(550,340));
            for(int layer=0;layer<3;layer++) {
                int x=580+layer*38, baseY=292+layer*20;
                while(x<1600) {
                    int w=r.Next(14+layer*4,29+layer*9);
                    int h=r.Next(24+layer*15,84+layer*49);
                    Building(g,r,x,baseY,w,h,4+layer*3,layer);
                    x+=w+r.Next(3,13);
                }
            }
            using(var ground=new LinearGradientBrush(new Rectangle(0,335,width,75),C("#211938"),C("#121224"),90f))
                g.FillRectangle(ground,0,335,width,75);
            for(int y=337;y<height;y+=8+(y-337)/5)
                Line(g,A(105,"#7653C3"),1,600,y,1600,y);
            for(int x=480;x<2150;x+=58)
                Line(g,A(85,"#7956CE"),1,1140,325,x,410);
            Glow(g,1230,337,740,38,A(110,"#9958FF"));
            Glow(g,1450,332,310,28,A(95,"#467BFF"));
            Glow(g,920,332,220,24,A(75,"#D765FF"));
            Line(g,A(165,"#AB7AFF"),1.5f,640,335,1600,335);
            using(var fade=new LinearGradientBrush(new Rectangle(0,0,1080,height),C("#211631"),Color.FromArgb(0,33,22,49),0f))
                g.FillRectangle(fade,0,0,1080,height);
            bitmap.Save(path,ImageFormat.Png);
        }
    }
}
