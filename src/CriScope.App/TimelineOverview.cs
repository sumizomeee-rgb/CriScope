using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using CriScope.Core;
using System.Globalization;

namespace CriScope.App;

// Keep one horizontal time base for a gesture, even as the next live batch arrives.
internal sealed class TimelineOverview : Control
{
    private readonly TimelineControl timeline;
    private readonly Palette palette;
    private enum Drag { None, Pan, Left, Right }
    private Drag drag;
    private WireEvent[]? source;
    private double min, max, origin, duration, start, end, pressed;
    private double[] marks = [];
    private const double Left = UiMetrics.TimelineLabelWidth;
    private double WidthOfPlot => Math.Max(1, Bounds.Width-Left-22);
    private double X(double t) => Left + (t-origin)/duration*WidthOfPlot;
    private double Time(double x) => origin + Math.Clamp((x-Left)/WidthOfPlot,0,1)*duration;

    public TimelineOverview(TimelineControl owner, Palette colors)
    {
        timeline=owner; palette=colors;
        Height=46; ClipToBounds=true;
        ToolTip.SetTip(this,"竖线表示 Cue 请求与 Voice 分配。拖动视窗或两端手柄调整范围，双击全览。");
        Avalonia.Automation.AutomationProperties.SetName(this,"时间概览，Home 全览，L 返回实时");
        PointerCaptureLost+=(_,_)=>drag=Drag.None;
    }

    private void ReadDomain()
    {
        var events=timeline.AssociationEvents;
        if(!ReferenceEquals(source,events))
        {
            source=events;
            min=double.PositiveInfinity;max=double.NegativeInfinity;
            var starts=new List<double>();
            foreach(var item in events)
            {
                // The connection greeting may be timestamped zero. Carried active cues
                // retain their original start and must not widen the live viewport.
                if(item.time<timeline.RetainedFrom || item.baseline || CueCatalogIndex.IsMetadata(item))continue;
                min=Math.Min(min,item.time);max=Math.Max(max,item.time);
                if((item is {entity:"cue",kind:"request"} or {entity:"voice",kind:"play"}) &&
                    !PlaybackPresentation.IsUnknownStart(item))starts.Add(item.time);
            }
            marks=starts.ToArray();
        }
        if(drag!=Drag.None)return;
        origin=Math.Min(min,timeline.Start);
        duration=Math.Max(.25,Math.Max(max,timeline.End)-origin);
    }

    public override void Render(DrawingContext c)
    {
        c.FillRectangle(palette.Canvas,new Rect(Bounds.Size));
        ReadDomain();
        var track=new Rect(Left,10,WidthOfPlot,26);
        var text=double.IsFinite(min)?$"全览   {max-min:0.##} 秒":"时间概览";
        c.DrawText(new FormattedText(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI, Microsoft YaHei UI"),13,palette.Text),new Point(16,14));
        c.DrawRectangle(palette.Alternate,new Pen(palette.Border),track,4,4);
        if(!double.IsFinite(min))return;
        var bins=new int[(int)WidthOfPlot+1];
        foreach(var t in marks)
            if(t>=origin && t<=origin+duration)bins[Math.Clamp((int)(X(t)-Left),0,bins.Length-1)]++;
        for(int i=0;i<bins.Length;i++)
        {
            if(bins[i]==0)continue;
            var h=Math.Min(19,7+Math.Log2(bins[i])*4);
            c.FillRectangle(palette.Muted,new Rect(Left+i,23-h/2,1.4,h));
        }
        var a=X(timeline.Start);var b=X(timeline.End);
        var window=new Rect(a,7,Math.Max(1,b-a),32);
        using(c.PushOpacity(.09))c.FillRectangle(palette.Selection,window);
        c.DrawRectangle(null,new Pen(palette.Selection,1.2),window,3,3);
        foreach(var x in new[]{a,b})
            c.DrawRectangle(palette.Canvas,new Pen(palette.Selection,1.4),new Rect(x-2.5,16,5,14),1,1);
    }

    private Drag Target(double x)
    {
        double left=Math.Abs(x-X(timeline.Start)),right=Math.Abs(x-X(timeline.End));
        if(Math.Min(left,right)>9)return Drag.Pan;
        if(X(timeline.End)-X(timeline.Start)<24 && x>=X(timeline.Start)&&x<=X(timeline.End))return Drag.Pan;
        return left<right?Drag.Left:Drag.Right;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var x=e.GetPosition(this).X;
        if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || x<Left-9 || x>Left+WidthOfPlot+9 || !double.IsFinite(min))return;
        e.Handled=true;
        if(e.ClickCount==2){timeline.SetViewport(min,Math.Max(min+.25,max));return;}
        start=timeline.Start;end=timeline.End;pressed=Time(x);
        drag=Target(x);
        if(drag==Drag.Pan && (pressed<start || pressed>end))pressed=(start+end)/2;
        e.Pointer.Capture(this);MoveWindow(x);
    }

    private void MoveWindow(double x)
    {
        double t=Time(x);
        if(drag==Drag.Left)timeline.SetViewport(Math.Min(t,end-.25),end);
        else if(drag==Drag.Right)timeline.SetViewport(start,Math.Max(t,start+.25));
        else
        {
            var d=Math.Clamp(t-pressed,origin-start,Math.Max(0,origin+duration-end));
            timeline.SetViewport(start+d,end+d);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var x=e.GetPosition(this).X;
        if(drag!=Drag.None)MoveWindow(x);
        else Cursor=x<Left-9 || !double.IsFinite(min)?null:Target(x)==Drag.Pan?PanCursor:ResizeCursor;
    }
    private static readonly Cursor PanCursor=new(StandardCursorType.SizeAll);
    private static readonly Cursor ResizeCursor=new(StandardCursorType.SizeWestEast);
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if(drag==Drag.None)return;
        drag=Drag.None;e.Pointer.Capture(null);InvalidateVisual();
    }
}
