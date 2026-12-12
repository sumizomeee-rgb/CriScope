using Avalonia;
using Avalonia.Media;
using Avalonia.Input;
using CriScope.Core;

namespace CriScope.App;

internal sealed record VoiceComparison(string Names, double? Offset, (double Start,double End)[] Windows,
    double? Gap, bool Complete)
{
    public double Overlap => Windows.Sum(w=>w.End-w.Start);
    public string Label => !Complete ? "Voice 记录不完整" : Gap is {} g ? $"间隔 {g*1000:0.##} ms" : $"重叠 {Overlap*1000:0.##} ms";
    public string Summary => Label+(Offset is {} d?$"     ·     起点相差 {d*1000:0.##} ms":"")+"     |     "+Names;

    public static VoiceComparison Measure(PlaybackGroup a, PlaybackGroup b, WireEvent[] gaps)
    {
        var names=a.Name+"   /   "+b.Name;
        var delta=a.StartedAt is {} x && b.StartedAt is {} y ? Math.Abs(x-y) : (double?)null;
        PlaybackActivityRange[] Ranges(PlaybackGroup group) =>
            group.VoiceIntervals.Select(v=>PlaybackActivityPresentation.Voice(v.Begin,v.End,group.End,group.ObservedThrough,gaps)).ToArray();
        var left=Ranges(a);var right=Ranges(b);
        if(delta==null || a.HasEvidenceGap || b.HasEvidenceGap ||
           left.Concat(right).Any(r=>r.UnknownStart || !r.HasObservedEnd || r.End<r.Start))
            return new(names,delta,[],null,false);
        // Merge overlapping voices within each instance before intersecting the two sets.
        left=PlaybackActivityPresentation.Union(left);right=PlaybackActivityPresentation.Union(right);
        var windows=new List<(double,double)>();
        var distance=double.PositiveInfinity;
        for(int i=0,j=0;i<left.Length && j<right.Length;)
        {
            var start=Math.Max(left[i].Start,right[j].Start);
            var end=Math.Min(left[i].End,right[j].End);
            if(end>start)windows.Add((start,end));
            distance=Math.Min(distance,start-end);
            if(left[i].End<right[j].End)i++;else j++;
        }
        return new(names,delta,windows.ToArray(),distance>0?distance:null,true);
    }
}

public sealed partial class TimelineControl
{
    internal static string DurationLabel(double seconds) => seconds is >0 and <1 ? $"{seconds*1000:0.#} ms" : $"{seconds:0.000} 秒";
    private double? _probeX;
    private bool _resizeSelection;
    private double _fixedEdge;
    private WireEvent? _lastPress;
    internal WireEvent? Peer { get; set; }
    internal double RetainedFrom { get; set; }
    private (PlaybackGroup A,PlaybackGroup B,VoiceComparison Value)? _measurement;
    private static string? CueId(WireEvent? item) => item?.entity switch
    {
        "voice"=>item.parentId,"cue"=>item.objectId,_=>null
    };
    private PlaybackGroup? GroupFor(WireEvent? item)
    {
        var id=CueId(item);
        return string.IsNullOrEmpty(id)?null:PlaybackGroups().FirstOrDefault(g=>g.Id==id &&
            (g.Request?.session??g.VoiceIntervals.FirstOrDefault().Begin?.session??g.End?.session)==item!.session);
    }
    internal VoiceComparison? Comparison
    {
        get
        {
            if(Peer==null || Mode!="Timeline" || GroupFor(Selected) is not {} a || GroupFor(Peer) is not {} b || a==b)return null;
            if(_measurement is {} cached && ReferenceEquals(a,cached.A) && ReferenceEquals(b,cached.B))return cached.Value;
            var result=VoiceComparison.Measure(a,b,Discontinuities);
            _measurement=(a,b,result);
            return result;
        }
    }

    internal void SetViewport(double from,double to)
    {
        Live=false;End=to;Span=Math.Max(.25,to-from);
        ViewChanged?.Invoke();InvalidateVisual();
    }

    internal bool CompareWith(WireEvent item)
    {
        if(Mode!="Timeline" || GroupFor(Selected) is not {} a || GroupFor(item) is not {} b || a==b)return false;
        SetSelection(null,null);
        Peer=item;
        SetViewport(Start,End);
        return true;
    }

    internal bool ZoomCue(WireEvent item)
    {
        if(Mode!="Timeline" || GroupFor(item) is not {} group)return false;
        var from=group.RequestAt??group.StartedAt??item.time;
        var to=group.EndedAt??group.InstanceEndedAt??group.Discontinuity?.time??End;
        var span=Math.Max(2,(to-from)*1.4);
        var center=(from+to)*.5;
        var right=Math.Max(TimeOrigin+span,center+span*.5);
        SetViewport(right-span,right);
        FocusEvent(group.Request??item);
        _vertical=Math.Max(0,_vertical-PlaybackRowHeight*2);
        return true;
    }

    private double At(double x) => Start+Math.Clamp((x-LabelWidth)/PlotWidth,0,1)*ViewSpan;
    private bool GrabEdge(Point point,PointerPressedEventArgs e)
    {
        if(Mode!="Timeline" || point.Y<34 || point.Y>Bounds.Height-24 ||
            SelectionStart is not {} a || SelectionEnd is not {} b)return false;
        double da=Math.Abs(X(a)-point.X),db=Math.Abs(X(b)-point.X);
        if(Math.Min(da,db)>10)return false;
        _fixedEdge=da<db?b:a;_resizeSelection=true;
        e.Pointer.Capture(this);e.Handled=true;return true;
    }
    private void DrawMeasurement(DrawingContext c)
    {
        if(Bounds.Height<=100)return;
        var bottom=Bounds.Height-33;
        void Badge(double x,string value, double y)
        {
            var width=TextWidth(value,12)+18;
            var left=Math.Clamp(x-width/2,LabelWidth,Math.Max(LabelWidth,Bounds.Width-width-5));
            c.DrawRectangle(Palette.Selection,null,new Rect(left,y,width,23),4,4);
            Text(c,value,left+9,y+3,Palette.Canvas,12);
        }
        void Band(double a,double b,bool handles)
        {
            if(a>End || b<Start)return;
            var l=X(Math.Max(a,Start));var r=X(Math.Min(b,End));
            using(c.PushOpacity(.09))c.FillRectangle(Palette.Selection,new Rect(l,68,Math.Max(1,r-l),bottom-68));
            foreach(var t in new[]{a,b})
            {
                if(t<Start||t>End)continue;
                var x=X(t);
                c.DrawLine(new Pen(Palette.Selection,1.1),new Point(x,65),new Point(x,bottom));
                if(handles)c.DrawRectangle(Palette.Canvas,new Pen(Palette.Selection,1.4),new Rect(x-3,bottom-10,6,12),1,1);
            }
        }
        if(SelectionStart is {} a && SelectionEnd is {} b && Math.Abs(a-b)>.000001)
        {
            Band(Math.Min(a,b),Math.Max(a,b),true);
            if(Math.Min(a,b)<=End && Math.Max(a,b)>=Start)Badge(X((a+b)/2),$"{Math.Abs(b-a)*1000:0.##} ms",39);
        }
        else if(Comparison is {} pair)
        {
            foreach(var (start,end) in pair.Windows)Band(start,end,false);
            var visible=pair.Windows.Where(w=>w.Start<=End && w.End>=Start).ToArray();
            var center=visible.Length==1?X((visible[0].Start+visible[0].End)/2):LabelWidth+PlotWidth*.5;
            Badge(center,(pair.Windows.Length>1?"合计 ":"")+pair.Label,39);
        }
        if(_probeX is {} px && px>=LabelWidth && px<=LabelWidth+PlotWidth && _drag==null && !_resizeSelection)
        {
            using(c.PushOpacity(.65))c.DrawLine(new Pen(Palette.Selection,1),new Point(px,28),new Point(px,bottom));
            Badge(px,ControlRowStamp(At(px)),3);
        }
    }
}
