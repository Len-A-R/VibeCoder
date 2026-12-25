using Avalonia;
using Avalonia.Input;

namespace VibeCoder;

internal sealed partial class AnswerMapCanvas
{
    // Track contacts in press order. A third finger can replace either of the
    // first two without changing the viewport until it actually moves.
    readonly List<(int Id,Point Position)> touches=[];
    bool touchGesture,touchDrag,doubleTap;
    KeyModifiers touchModifiers;
    Point touchStart;
    MapPoint Contact(int index)=>new(touches[index].Position.X,touches[index].Position.Y);

    bool DoubleTap(Point p)
    {
        if(scene.PreviewImage(p.X,p.Y))return true;
        int target=scene.Hit(p.X,p.Y);
        if(target<0&&!scene.Interactive(p.X,p.Y)&&scene.LinkAt(p.X,p.Y)==null)
        {scene.AddFloating(p.X,p.Y);return true;}
        if(!scene.SelectionMode&&target>=0&&scene.CanRename(target,p.X,p.Y))
        {scene.QuickTitle(target);return true;}
        return false;
    }

    void TouchStart(int id,Point position,int clicks,KeyModifiers modifiers)
    {
        if(touches.Any(t=>t.Id==id))return;
        touches.Add((id,position));
        if(touches.Count==1)
        {
            // Defer taps (including rename and insert) until we know this isn't a pinch.
            right=touchGesture=touchDrag=false;
            doubleTap=clicks==2&&modifiers==KeyModifiers.None;
            touchStart=position;touchModifiers=modifiers;
        }
        else if(touches.Count==2)
        {
            touchGesture=true;touchDrag=false;
            scene.BeginPinch(Contact(0),Contact(1));
        }
    }

    void PressTouch(Point p)=>scene.Press(p.X,p.Y,(touchModifiers&(KeyModifiers.Control|KeyModifiers.Meta))!=0,
        touchModifiers.HasFlag(KeyModifiers.Shift),touch:true);

    void TouchMove(int id,Point p)
    {
        int i=touches.FindIndex(t=>t.Id==id);
        if(i<0)return;
        if(touches[i].Position==p)return;
        touches[i]=(id,p);
        if(touchGesture)
        {
            if(i<2&&touches.Count>=2)scene.Pinch(Contact(0),Contact(1));
            return;
        }
        var start=touchStart;
        if(!touchDrag)
        {
            if(Math.Abs(p.X-start.X)+Math.Abs(p.Y-start.Y)<5)return;
            touchDrag=true;PressTouch(start);
        }
        scene.Move(p.X,p.Y);
    }

    void TouchEnd(int id,Point? end)
    {
        int i=touches.FindIndex(t=>t.Id==id);
        if(i<0)return;
        var start=touchStart;
        touches.RemoveAt(i);
        if(touchGesture)
        {
            // The last finger still belongs to the gesture, not a new tap.
            if(touches.Count<2)scene.EndPinch();
            else if(i<2)scene.BeginPinch(Contact(0),Contact(1));
            if(touches.Count==0)touchGesture=false;
            return;
        }
        bool dragged=touchDrag;touchDrag=false;
        if(end is not {} p){if(dragged)scene.CancelDrag();return;}
        if(!dragged)
        {
            if(doubleTap&&DoubleTap(start))return;
            PressTouch(start);
        }
        scene.Release(p.X,p.Y);
    }

    void ResetTouches()
    {
        touches.Clear();
        if(touchDrag)scene.CancelDrag();
        touchGesture=touchDrag=false;
        scene.EndPinch();
    }
}
