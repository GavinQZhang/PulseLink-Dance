using UnityEngine;
using UnityEngine.UIElements;

namespace PulseLink.UnityUI
{
    public sealed class WristCue : VisualElement
    {
        public Vector2 Wrist=new Vector2(.5f,.5f),Head=new Vector2(.5f,.3f),Direction=Vector2.right,NextDirection;
        public float Remaining=10,Flash;public bool Active,HasNext;public int Grade;
        static readonly Color Mint=new Color(.40f,.97f,.87f),White=new Color(.95f,1,1),Dark=new Color(.02f,.045f,.065f),Gold=new Color(1,.83f,.37f);
        public WristCue(){pickingMode=PickingMode.Ignore;style.position=Position.Absolute;style.left=style.right=style.top=style.bottom=0;generateVisualContent+=Draw;}
        void Line(Painter2D p,Vector2 a,Vector2 b,Color color,float width){p.strokeColor=color;p.lineWidth=width;p.BeginPath();p.MoveTo(a);p.LineTo(b);p.Stroke();}
        void Circle(Painter2D p,Vector2 center,float r,Color color,float width)
        {p.strokeColor=color;p.lineWidth=width;p.BeginPath();for(int i=0;i<=40;i++){float a=i*Mathf.PI/20;var v=center+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*r;if(i==0)p.MoveTo(v);else p.LineTo(v);}p.Stroke();}
        void Diamond(Painter2D p,Vector2 at,float r,Color color){p.fillColor=color;p.BeginPath();p.MoveTo(at+Vector2.up*r);p.LineTo(at+Vector2.right*r*.7f);p.LineTo(at+Vector2.down*r);p.LineTo(at+Vector2.left*r*.7f);p.ClosePath();p.Fill();}
        void Draw(MeshGenerationContext context)
        {
            if(!Active||contentRect.width<1)return;var p=context.painter2D;float s=Mathf.Clamp(contentRect.height/650f,.7f,1.35f);
            var hand=new Vector2(Wrist.x*contentRect.width,Wrist.y*contentRect.height);
            Circle(p,hand,12*s,Dark,7*s);Circle(p,hand,12*s,Mint,3*s);
            if(Remaining<=1.05f&&Remaining>=-.3f)
            {
                var d=new Vector2(Direction.x,-Direction.y).normalized;var side=new Vector2(-d.y,d.x);
                // Shift the whole prompt into a safe area, preserving its actual direction.
                Vector2 start=hand+d*25*s,tip=start+d*102*s;
                var head=new Vector2(Head.x*contentRect.width,Head.y*contentRect.height);
                float t=Mathf.Clamp01(Vector2.Dot(head-start,tip-start)/(tip-start).sqrMagnitude);
                var closest=Vector2.Lerp(start,tip,t);float distance=Vector2.Distance(head,closest);
                if(distance<48*s){float sign=Vector2.Dot((start+tip)*.5f-head,side)>=0?1:-1;var avoid=side*(48*s-distance+12*s)*sign;start+=avoid;tip+=avoid;}
                var shift=new Vector2(Mathf.Clamp(tip.x,34*s,contentRect.width-34*s)-tip.x,Mathf.Clamp(tip.y,34*s,contentRect.height-40*s)-tip.y);
                start+=shift;tip+=shift;
                if(Vector2.Distance(hand,start)>30*s)Line(p,hand,start,new Color(.4f,.97f,.87f,.4f),1.5f*s);
                Line(p,start,tip,Dark,12*s);Line(p,start,tip,Mint,4*s);
                Line(p,tip,tip-d*22*s+side*13*s,Dark,12*s);Line(p,tip,tip-d*22*s-side*13*s,Dark,12*s);
                Line(p,tip,tip-d*22*s+side*13*s,White,4*s);Line(p,tip,tip-d*22*s-side*13*s,White,4*s);
                Circle(p,tip,20*s,Dark,8*s);Circle(p,tip,20*s,Mint,2*s);
                float progress=1-Mathf.Clamp01(Remaining/1.0f);var note=Vector2.Lerp(start,tip,progress);
                Circle(p,tip,(20+24*(1-progress))*s,new Color(.4f,.97f,.87f,.45f),1.5f*s);
                Diamond(p,note,13*s,Dark);Diamond(p,note,8*s,White);
                if(HasNext){var n=new Vector2(NextDirection.x,-NextDirection.y).normalized;var at=hand+new Vector2(0,-52)*s;Line(p,at-n*9*s,at+n*9*s,new Color(.5f,.75f,.8f,.5f),2*s);}
            }
            if(Flash>0)
            {
                Color c=Grade==3?new Color(1,.48f,.61f):Grade==0?Gold:Mint;c.a=Flash;
                Circle(p,hand,(18+(1-Flash)*48)*s,c,3*s);
                for(int i=0;i<10;i++){float a=i*Mathf.PI/5;var at=hand+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*(25+(1-Flash)*65)*s;Diamond(p,at,3*s,c);}
            }
        }
    }
}
