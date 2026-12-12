using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using CriScope.Core;
namespace CriScope.App;

public sealed partial class TimelineControl : Control
{
    internal Palette Palette { get; set; } = new(false);
    public WireEvent[] Events { get; set; } = [];
    public WireEvent[] AssociationEvents { get; set; } = [];
    public Func<WireEvent, (PlaybackGroup[] Owners, string EmptyLabel)>? ResolveSettingEvidence { get; set; }
    public WireEvent[] Discontinuities { get; set; } = [];
    public WireEvent[] SupplementMetrics { get; set; } = [];
    public WireEvent? Selected { get; set; }
    public ControlIdentityLabels ControlLabels { get; set; } = new();
    public double End { get; set; } = 30;
    public double Span { get; set; } = 30;
    public bool Live { get; set; } = true;
    public bool SourceConnected { get; set; } = true;
    public string PlaybackEmptyTitle { get; set; } = "尚未收到播放事件";
    public string PlaybackEmptyDescription { get; set; } = "内存、资源和原始协议消息不会直接生成播放轨道。";
    public bool PlaybackEmptyVisible => Mode == "Timeline" && !PlaybackGroups().Any(group =>
        (group.End?.time ?? group.Discontinuity?.time) is not { } ended || ended >= Start);
    public bool BusHistoryIsSparse { get; set; }
    public double TimeOrigin { get; set; }
    public HashSet<string> ControlKinds { get; } = new(ControlPresentation.Kinds, StringComparer.Ordinal);
    public bool ShowSources { get; set; } = true;
    public bool ShowDistanceListeners { get; set; } = true;
    public bool ShowBaseListeners { get; set; }
    public Func<double,string>? WallStamp { get; set; }
    public Func<double,DateTimeOffset?>? ClockTimeAt { get; set; }
    public bool PreferWallTime { get; set; } = true;
    public bool ShowingWallTime => PreferWallTime && ClockTimeAt?.Invoke(End) is not null;
    public Rect TimeAxisToggleBounds => new(8,(UiMetrics.TimelineRulerHeight-UiMetrics.IconTarget)/2,UiMetrics.IconTarget,UiMetrics.IconTarget);
    public bool TimeAxisToggleHovered => _axisToggleHovered;
    public string DisplayStamp(double time) => ShowingWallTime && ClockTimeAt?.Invoke(time) is { } value
        ? value.ToLocalTime().ToString("MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture) : Stamp(time);
    private string ControlRowStamp(double time) => ShowingWallTime && ClockTimeAt?.Invoke(time) is { } value
        ? value.ToLocalTime().ToString("HH:mm:ss.fff",CultureInfo.InvariantCulture) : Stamp(time);
    private string ControlRowTipStamp(double time) => ShowingWallTime && ClockTimeAt?.Invoke(time) is { } value
        ? value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture) : Stamp(time);
    public event Action<bool>? TimeAxisModeChanged;
    public string Stamp(double time) => TimeLabel(time-TimeOrigin);
    public void SetControlKind(string kind, bool enabled)
    { if(!ControlPresentation.Kinds.Contains(kind))throw new ArgumentException("未知控制类型",nameof(kind));if(enabled)ControlKinds.Add(kind);else ControlKinds.Remove(kind);_vertical=0;ViewChanged?.Invoke();InvalidateVisual(); }
    public void SetSpatialLayer(string layer, bool enabled)
    {
        switch(layer){case "source":ShowSources=enabled;break;case "distance-listener":ShowDistanceListeners=enabled;break;case "listener":ShowBaseListeners=enabled;break;default:throw new ArgumentException("未知空间图层",nameof(layer));}
        _vertical=0;ViewChanged?.Invoke();InvalidateVisual();
    }
    public void ShowVoiceDetails(string id){_expanded.Add("playback:"+id);InvalidateVisual();}
    public string Mode { get; set; } = "Timeline";
    public event Action<WireEvent>? EventSelected;
    public event Action<WireEvent>? PlaybackRequested;
    public event Action? SelectionCleared;
    public event Action? ViewChanged;
    public double? SelectionStart { get; private set; }
    public double? SelectionEnd { get; private set; }
    public void SetSelection(double? start, double? end) { SelectionStart=start; SelectionEnd=end; InvalidateVisual(); }
    private DateTime _flashUntil;
    public string SpatialFocusId { get; set; } = "";
    private readonly List<(Rect Rect, WireEvent Event)> _links = [];
    private static readonly Cursor LinkCursor = new(StandardCursorType.Hand);
    private Rect? _hoverLinkRect;
    public double VerticalOffset { get => _vertical; set => _vertical = Math.Max(0, value); }
    public string[] ExpandedKeys { get => _expanded.ToArray(); set { _expanded.Clear(); foreach(var key in value) _expanded.Add(key); } }
    public void FocusEvent(WireEvent item)
    {
        Selected = item; _flashUntil = DateTime.UtcNow.AddSeconds(1.2); _vertical = 0;
        if(Mode == "Timeline")
        {
            var id = item.entity == "voice" ? item.parentId : item.objectId;
            foreach(var group in PlaybackGroups().Where(g => g.End == null || g.End.time >= Start))
            {
                if(group.Id == id) { if(item.entity == "voice") _expanded.Add("playback:" + id); break; }
                _vertical += PlaybackRowHeight + (_expanded.Contains("playback:"+group.Id) ? Math.Max(1,group.Voices.Count(v=>v.LastOrDefault(e=>e.kind=="stop") is not {} stop || stop.time>=Start))*VoiceRowHeight : 0);
            }
        }
        else if(Mode == "AISAC")
        {
            foreach(var group in ControlRows())
            {
                if(group.Rows.Any(r=>r.Records.Any(e=>e.session==item.session && e.seq==item.seq))) { _expanded.Add(group.Key); break; }
                _vertical += 40 + (_expanded.Contains(group.Key) ? group.Rows.Sum(r=>ControlRowHeight(r)) : 0);
            }
        }
        else if(Mode == "Location")
        {
            SpatialFocusId=item.objectId; SpatialView.Fit();
            ShowSources = true;
            var cluster = SpatialPresentation.Group(Events,End,ShowBaseListeners,true,ShowDistanceListeners).FirstOrDefault(g=>g.Items.Any(e=>e.objectId==item.objectId));
            foreach(var key in _expanded.Where(k=>k.StartsWith("spatial:")).ToArray()) _expanded.Remove(key);
            if(cluster is { Items.Length: > 1 }) { _expanded.Add(cluster.Key); _vertical = Math.Max(0,Array.FindIndex(cluster.Items,e=>e.objectId==item.objectId)*34-34); }
        }
        InvalidateVisual();
    }
    private void Highlight(DrawingContext c, Rect rect)
    {
        c.FillRectangle(Palette.Hover, rect);
        c.DrawRectangle(null, new Pen(Palette.Selection, DateTime.UtcNow < _flashUntil ? 2.5 : 1), rect, 3, 3);
    }
    private void HighlightRow(DrawingContext c, Rect rect)
    {
        c.FillRectangle(Palette.Hover,rect);
        c.FillRectangle(Palette.Muted,new Rect(rect.X,rect.Y+3,3,Math.Max(0,rect.Height-6)));
    }
    private bool IsSelected(WireEvent item) => Selected is {} selected && selected.session==item.session && selected.seq==item.seq;
    public Rect SpatialOverlayBounds { get; private set; }
    public double SpatialOverlayMaxScroll { get; private set; }
    private Rect _spatialListViewport, _spatialClose, _spatialScrollTrack, _spatialScrollThumb;
    private readonly List<(Rect rect, WireEvent item)> _spatialListHits = [];
    private string? _spatialExpandedKey;
    private bool _spatialScrollDragging;
    public void CloseSpatialList()
    {
        foreach(var key in _expanded.Where(k=>k.StartsWith("spatial:",StringComparison.Ordinal)).ToArray())_expanded.Remove(key);
        _vertical=0; SpatialOverlayBounds=default; SpatialOverlayMaxScroll=0; InvalidateVisual();
    }
    private void SetSpatialScrollFromPointer(double y)
    {
        _vertical=Math.Clamp((y-_scrollGrab-_spatialScrollTrack.Y)/Math.Max(1,_spatialScrollTrack.Height-_spatialScrollThumb.Height),0,1)*SpatialOverlayMaxScroll;
        InvalidateVisual();
    }
    private Point? _drag;
    private double _dragEnd, _vertical, _contentHeight;
    private bool _panning, _space, _scrollDragging;
    private double _scrollGrab;
    private int _busCount, _busChannels;
    private readonly List<(Rect rect, WireEvent item)> _hits = [];
    private readonly List<(Rect rect, string tip)> _playbackTips = [];
    private readonly List<Rect> _trackRows = [];
    private readonly List<double> _majorGridXs = [];
    private Rect? _hoverTrackRect;
    private readonly List<Rect> _relatedCueBounds = [];
    private readonly List<(Rect rect, string key)> _expandHits = [];
    private readonly HashSet<string> _expanded = [];
    private readonly List<(Rect rect, string key)> _toggleHits = [];
    private readonly List<(Rect rect, WireEvent? item, string? key)> _spatialHits = [];
    private bool _axisToggleHovered, _axisKeyboardFocus;
    private Rect? _hoverToggleRect;
    private WireEvent[]? _groupEvents, _groupGaps, _controlEvents, _controlAssociationEvents;
    private double _groupEnd=double.NaN, _controlEnd=double.NaN;
    private WireEvent[]? _categoryAssociationEvents;
    private double _categoryEnd=double.NaN;
    private Dictionary<(string Session,string Channel,string Playback),WireEvent[]> _categoriesByPlayback=[];
    private Dictionary<string,WireEvent> _cueInfoByPlayback=[];
    private WireEvent[] _categoryCatalogs=[];
    private CueCatalogIndex _cueCatalogIndex=new([],0);
    private int _controlMask;
    private PlaybackGroup[] _playbackGroups=[];
    private ControlGroup[] _controlRows=[];
    public void InvalidateSettingEvidence()
    {
        _controlEvents=null;
        InvalidateVisual();
    }
    private PlaybackGroup[] PlaybackGroups()
    {
        if(!ReferenceEquals(_groupEvents,Events)||!ReferenceEquals(_groupGaps,Discontinuities)||_groupEnd!=End)
        { _groupEvents=Events;_groupGaps=Discontinuities;_groupEnd=End;_playbackGroups=PlaybackPresentation.Group(Events.Concat(Discontinuities),End); }
        return _playbackGroups;
    }
    private WireEvent[] CategoriesFor(PlaybackGroup group,WireEvent anchor)
    {
        var evidence=AssociationEvents.Length>0?AssociationEvents:Events;
        if(!ReferenceEquals(_categoryAssociationEvents,evidence)||_categoryEnd!=End)
        {
            _categoryAssociationEvents=evidence;_categoryEnd=End;
            _categoriesByPlayback=evidence.Where(e=>e.kind=="category"&&e.parentId.Length>0&&e.time<=End)
                .GroupBy(e=>(e.session,e.channel,e.parentId))
                .ToDictionary(g=>g.Key,g=>g.GroupBy(e=>e.objectId,StringComparer.Ordinal)
                    .Select(items=>items.OrderBy(e=>e.time).ThenBy(e=>e.seq).Last())
                    .OrderBy(e=>e.name,StringComparer.Ordinal).ThenBy(e=>e.objectId,StringComparer.Ordinal).ToArray());
            _cueInfoByPlayback=evidence.Where(e=>e.kind=="cue-info"&&e.time<=End)
                .Select(e=>(Playback:e.parentId.Length>0?e.parentId:e.objectId,Event:e))
                .Where(item=>item.Event.parentId.Length>0||item.Playback.StartsWith("playback:",StringComparison.Ordinal))
                .GroupBy(item=>item.Playback,StringComparer.Ordinal)
                .ToDictionary(g=>g.Key,g=>g.OrderBy(item=>item.Event.time).ThenBy(item=>item.Event.seq).Last().Event,StringComparer.Ordinal);
            _categoryCatalogs=evidence.Where(e=>e.kind=="category-catalog")
                .OrderBy(e=>e.time).ThenBy(e=>e.seq).ToArray();
            _cueCatalogIndex=new CueCatalogIndex(evidence,double.PositiveInfinity);
        }
        return _categoriesByPlayback.GetValueOrDefault((anchor.session,anchor.channel,group.Id))??[];
    }
    private PrimaryGroupCategory? PrimaryCategoryFor(PlaybackGroup group,WireEvent[] categories)
    {
        var observedAt=categories.Length>0?categories.Max(e=>e.time):AssociationPresentation.Anchor(group)?.time??End;
        // The initial SDK catalog can arrive after a hot-join Category observation.
        // It identifies the ACF group; it does not move the runtime event's time.
        var catalog=_categoryCatalogs.LastOrDefault(e=>e.time<=observedAt+.1)??_categoryCatalogs.FirstOrDefault();
        _cueInfoByPlayback.TryGetValue(group.Id,out var cueInfo);
        if(cueInfo?.name!=group.Name)cueInfo=null;
        cueInfo??=_cueCatalogIndex.Resolve(group);
        return PlaybackCategoryPresentation.Resolve(catalog,cueInfo,categories);
    }
    private ControlGroup[] ControlRows()
    {
        var mask=0;for(int i=0;i<ControlPresentation.Kinds.Length;i++)if(ControlKinds.Contains(ControlPresentation.Kinds[i]))mask|=1<<i;
        var relationEvidence=AssociationEvents.Length>0?AssociationEvents:Events;
        if(!ReferenceEquals(_controlEvents,Events)||!ReferenceEquals(_controlAssociationEvents,relationEvidence)||_controlEnd!=End||_controlMask!=mask)
        {
            _controlEvents=Events;_controlAssociationEvents=relationEvidence;_controlEnd=End;_controlMask=mask;
            _controlRows=ControlPresentation.Group(Events,End,ControlKinds,ControlLabels,relationEvidence,ResolveSettingEvidence);
        }
        return _controlRows;
    }
    private const double LabelWidth = UiMetrics.TimelineLabelWidth;
    private const double PlaybackRowHeight = 48;
    private const double VoiceRowHeight = 28;
    private double PlotWidth => Math.Max(40, Bounds.Width-LabelWidth-22);
    private double MixingViewportHeight => Math.Max(1,Bounds.Height-106);
    private double MixingMaxScroll => Math.Max(0,_contentHeight+10-MixingViewportHeight);
    private double ResourcesMaxScroll => Math.Max(0,_contentHeight+28-Bounds.Height);
    private Rect MixingScrollTrack => new(Bounds.Width-18,76,18,MixingViewportHeight);
    private Rect MixingScrollThumb
    {
        get { var track=MixingScrollTrack;var thumb=Math.Max(28,track.Height*track.Height/Math.Max(track.Height,_contentHeight+10));return new Rect(Bounds.Width-16,track.Y+(MixingMaxScroll<=0?0:_vertical/MixingMaxScroll)*(track.Height-thumb),14,thumb); }
    }
    public double ViewSpan => Live?Math.Max(.25,Math.Min(Span,End-TimeOrigin)):Span;
    public double Start => End-ViewSpan;
    private double X(double time) => LabelWidth+(time-Start)/ViewSpan*PlotWidth;
    private static readonly Typeface Font = new("Segoe UI, Microsoft YaHei UI");
    private static readonly Geometry ExpandedChevron=Geometry.Parse("M0,0 L4,4 L8,0");
    private static readonly Geometry CollapsedChevron=Geometry.Parse("M1,0 L5,4 L1,8");
    private static readonly Geometry RequestDiamond=Geometry.Parse("M0,-3.5 L3.5,0 L0,3.5 L-3.5,0 Z");
    private void SelectTimeAxis(bool wall)
    {
        if(PreferWallTime==wall)return;
        PreferWallTime=wall;
        if(_axisToggleHovered)ToolTip.SetTip(this,TimeAxisToggleTip());
        TimeAxisModeChanged?.Invoke(wall);ViewChanged?.Invoke();InvalidateVisual();
    }
    public void SetTimeAxisMode(bool wall) => SelectTimeAxis(wall);
    private bool TimeAxisToggleVisible => (Events.Length>0||SupplementMetrics.Length>0) && (Mode is "Timeline" or "AISAC" or "Performance");
    private string TimeAxisToggleTip() => PreferWallTime
        ? ShowingWallTime ? "当前：钟表时间 · 点击切换为相对时间" : "偏好：钟表时间 · 当前无时钟映射 · 点击切换为相对时间"
        : "当前：相对时间 · 点击切换为钟表时间";
    private void DrawTimeAxisToggle(DrawingContext c)
    {
        var target=TimeAxisToggleBounds;
        if(_axisToggleHovered)c.DrawRectangle(Palette.Hover,null,target,7,7);
        if(_axisKeyboardFocus)c.DrawRectangle(null,new Pen(Palette.Selection,1.5),target.Deflate(1),6,6);
        var center=target.Center;
        var iconBrush=ShowingWallTime?Palette.Text:Palette.Muted;
        var pen=new Pen(iconBrush,1.4);
        c.DrawEllipse(null,pen,center,7.5,7.5);
        c.DrawLine(pen,center,new Point(center.X,center.Y-4));
        c.DrawLine(pen,center,new Point(center.X+3.2,center.Y+1.7));
    }
    private void SetAxisToggleHovered(bool hovered)
    {
        if(_axisToggleHovered==hovered)return;
        _axisToggleHovered=hovered;InvalidateVisual();
    }
    private static double WallTickStep(double span,double width)
    {
        var pixels=span<1?110:span>=3600?100:78;
        var rough=span/Math.Clamp(width/pixels,2,10);
        var magnitude=Math.Pow(10,Math.Floor(Math.Log10(rough)));
        return rough/magnitude<=1?magnitude:rough/magnitude<=2?2*magnitude:rough/magnitude<=5?5*magnitude:10*magnitude;
    }
    private static string WallTickLabel(DateTimeOffset wall,double step)
    {
        var local=wall.ToLocalTime();
        return local.ToString(step<1?"HH:mm:ss.fff":step<60?"HH:mm:ss":step<3600?"HH:mm":"MM-dd HH:mm",CultureInfo.InvariantCulture);
    }
    public static string TimeLabel(double v)
    {
        if(!double.IsFinite(v))return "—";
        var sign=v<0?"−":"";var value=Math.Round(Math.Abs(v)*1000,MidpointRounding.AwayFromZero)/1000;
        return value>=3600?$"{sign}{(long)(value/3600):00}:{(int)(value/60)%60:00}:{value%60:00.000}":$"{sign}{(int)(value/60):00}:{value%60:00.000}";
    }
    private bool VisibleRow(double y,double height,double top=68) => y+height>top&&y<Bounds.Height-28;
    private void ToggleExpansion(string key)
    {
        bool had=_expanded.Contains(key);
        ToolTip.SetTip(this,null);ToolTip.SetIsOpen(this,false);
        SetHoveredTrack(null);SetHoveredLink(null);
        if(key.StartsWith("spatial:",StringComparison.Ordinal)){foreach(var old in _expanded.Where(k=>k.StartsWith("spatial:",StringComparison.Ordinal)).ToArray())_expanded.Remove(old);_vertical=0;}
        if(had)_expanded.Remove(key);else _expanded.Add(key);InvalidateVisual();
    }
    private void SetHoveredTrack(Rect? rect)
    {
        if(_hoverTrackRect==rect)return;
        _hoverTrackRect=rect;InvalidateVisual();
    }
    private void UpdateTrackHover(Point point)
    {
        var row=Mode=="Timeline"&&point.Y>=68?_trackRows.LastOrDefault(rect=>rect.Contains(point)):default;
        SetHoveredTrack(row.Width>0?row:null);
    }
    private void SetHoveredLink(Rect? rect)
    {
        if(_hoverLinkRect==rect)return;
        _hoverLinkRect=rect;
        Cursor=rect.HasValue?LinkCursor:null;
        InvalidateVisual();
    }
    private void SetHoveredToggle(Rect? rect)
    {
        if(_hoverToggleRect==rect)return;
        _hoverToggleRect=rect;InvalidateVisual();
    }
    private static string ToggleTip(string key) => key.StartsWith("control:",StringComparison.Ordinal)
        ? $"筛选 {ControlPresentation.KindLabel(key[8..])} · 可多选"
        : key switch {
            "source"=>"显示或隐藏音源",
            "distance-listener"=>"显示或隐藏衰减监听点",
            _=>"显示或隐藏基础监听器" };
    private WireEvent? UpdateLinkHover(Point point)
    {
        var link=_links.LastOrDefault(h=>h.Rect.Contains(point));
        SetHoveredLink(link.Event==null?null:link.Rect);
        return link.Event;
    }

    public TimelineControl()
    {
        ClipToBounds=true; Focusable=true; MinHeight=220;
        GotFocus += (_,_)=>{_axisKeyboardFocus=true;InvalidateVisual();};
        PointerWheelChanged += (_,e) => {
            SetHoveredTrack(null);SetHoveredLink(null);
            if(Mode=="Location")
            {
                if(SpatialOverlayBounds.Contains(e.GetPosition(this)))_vertical=Math.Clamp(_vertical-e.Delta.Y*34,0,SpatialOverlayMaxScroll);
                else ZoomSpatial(e.GetPosition(this),e.Delta.Y);
                InvalidateVisual();e.Handled=true;return;
            }
            if(Mode!="Mixing" && e.KeyModifiers.HasFlag(KeyModifiers.Control)) {
                var f=Math.Clamp((e.GetPosition(this).X-LabelWidth)/PlotWidth,0,1); var anchor=Start+f*ViewSpan;
                Span=Math.Clamp(Span*(e.Delta.Y>0?.8:1.25),.25,86400); if(!Live)End=anchor+Span*(1-f);
            } else if(Mode!="Mixing" && e.KeyModifiers.HasFlag(KeyModifiers.Shift)){End-=e.Delta.Y*Span*.1;Live=false;}
            else if(Mode=="Performance")
            {
                var next=Math.Clamp(_vertical-e.Delta.Y*36,0,ResourcesMaxScroll);
                if(next==_vertical){e.Handled=true;return;}
                _vertical=next;
            }
            else _vertical=Math.Clamp(_vertical-e.Delta.Y*36,0,Mode=="Mixing"?MixingMaxScroll:Math.Max(0,_contentHeight+100-Bounds.Height));
            if(Mode!="Mixing"||e.KeyModifiers.HasFlag(KeyModifiers.Control)||e.KeyModifiers.HasFlag(KeyModifiers.Shift))ViewChanged?.Invoke();InvalidateVisual();e.Handled=true;
        };
        PointerPressed += (_,e) => {
            Focus();_axisKeyboardFocus=false;var p=e.GetPosition(this);
            if(TimeAxisToggleVisible&&TimeAxisToggleBounds.Contains(p))
            {SelectTimeAxis(!PreferWallTime);e.Handled=true;return;}
            if(Mode=="Location"&&SpatialView.Plot.Contains(p)&&(_space||e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed))
            { _spatialPanStart=p;e.Pointer.Capture(this);e.Handled=true;return; }
            if(Mode=="Location"&&SpatialOverlayBounds.Contains(p))
            {
                SetHoveredLink(null);
                ToolTip.SetTip(this,null);ToolTip.SetIsOpen(this,false);
                if(_spatialClose.Contains(p)){CloseSpatialList();e.Handled=true;return;}
                if(SpatialOverlayMaxScroll>0&&_spatialScrollTrack.Contains(p))
                {
                    _scrollGrab=_spatialScrollThumb.Contains(p)?p.Y-_spatialScrollThumb.Y:_spatialScrollThumb.Height/2;
                    _spatialScrollDragging=true;SetSpatialScrollFromPointer(p.Y);e.Pointer.Capture(this);e.Handled=true;return;
                }
                var row=_spatialListHits.LastOrDefault(h=>h.rect.Contains(p));
                if(_spatialListViewport.Contains(p)&&row.item!=null){Selected=row.item;EventSelected?.Invoke(row.item);InvalidateVisual();}
                e.Handled=true;return;
            }
            var link = _links.LastOrDefault(h=>h.Rect.Contains(p)); if(link.Event!=null){PlaybackRequested?.Invoke(link.Event);e.Handled=true;return;}
            var toggle=_toggleHits.LastOrDefault(h=>h.rect.Contains(p));
            if(toggle.key!=null)
            {
                if(toggle.key.StartsWith("control:")){var kind=toggle.key[8..];SetControlKind(kind,!ControlKinds.Contains(kind));}
                else if(toggle.key=="source")SetSpatialLayer(toggle.key,!ShowSources);
                else if(toggle.key=="distance-listener")SetSpatialLayer(toggle.key,!ShowDistanceListeners);
                else SetSpatialLayer(toggle.key,!ShowBaseListeners);
                e.Handled=true;return;
            }
            if(Mode=="Location")
            {
                var spatial=_spatialHits.LastOrDefault(h=>h.rect.Contains(p));
                if(spatial.key!=null){ToggleExpansion(spatial.key);e.Handled=true;return;}
                if(spatial.item!=null){Selected=spatial.item;EventSelected?.Invoke(spatial.item);InvalidateVisual();e.Handled=true;return;}
                if(SpatialView.Plot.Contains(p)&&e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                { _spatialPanStart=p;e.Pointer.Capture(this);e.Handled=true;return; }
                e.Handled=true;return;
            }
            if(Mode=="Mixing"&&MixingMaxScroll>0&&MixingScrollTrack.Contains(p)&&e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            { var thumb=MixingScrollThumb;_scrollGrab=thumb.Contains(p)?p.Y-thumb.Y:thumb.Height/2;_scrollDragging=true;SetMixingScrollFromPointer(p.Y);e.Pointer.Capture(this);e.Handled=true;return; }
            _panning=_space||e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed;
            if(!_panning && GrabEdge(p,e))return;
            if(!_panning && Mode=="Timeline" && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                Peer=null;
                SetViewport(Start,End);
            }
            if(_panning||e.KeyModifiers.HasFlag(KeyModifiers.Shift)){_drag=p;_dragEnd=End;e.Pointer.Capture(this);return;}
            var expand=_expandHits.LastOrDefault(h=>h.rect.Contains(p));
            if(expand.key!=null){ToggleExpansion(expand.key);return;}
            var hit=_hits.LastOrDefault(h=>h.rect.Contains(p));
            if(Mode=="Timeline")
            {
                // The inspector can open and reflow the plot between clicks.
                if(e.ClickCount==2 && _lastPress!=null && Selected==_lastPress)
                { ZoomCue(_lastPress);e.Handled=true;return; }
                _lastPress=hit.item;
                if(hit.item!=null && Selected!=null && e.KeyModifiers.HasFlag(KeyModifiers.Control))
                { CompareWith(hit.item);e.Handled=true;return; }
                Peer=null;
            }
            if(hit.item!=null){Selected=hit.item;EventSelected?.Invoke(hit.item);}else{Selected=null;SetSelection(null,null);SelectionCleared?.Invoke();}
            InvalidateVisual();
        };
        PointerMoved += (_,e) => {
            var p=e.GetPosition(this);
            if(Mode=="Timeline")
            {
                _probeX=p.Y>=28 && p.Y<=Bounds.Height-28?p.X:null;
                if(_resizeSelection)
                {
                    SetSelection(_fixedEdge,At(p.X));
                    e.Handled=true;return;
                }
                InvalidateVisual();
            }
            if(_spatialPanStart is {} previous)
            { PanSpatial(p-previous);_spatialPanStart=p;e.Handled=true;return; }
            if(_drag==null&&!_spatialScrollDragging&&!_scrollDragging&&TimeAxisToggleVisible&&TimeAxisToggleBounds.Contains(p))
            {SetHoveredTrack(null);SetHoveredToggle(null);SetHoveredLink(null);SetAxisToggleHovered(true);Cursor=LinkCursor;ToolTip.SetTip(this,TimeAxisToggleTip());return;}
            if(_axisToggleHovered){SetAxisToggleHovered(false);Cursor=null;}
            if(_spatialScrollDragging){SetHoveredToggle(null);SetHoveredLink(null);SetSpatialScrollFromPointer(p.Y);e.Handled=true;return;}
            if(_scrollDragging){SetHoveredToggle(null);SetHoveredLink(null);SetMixingScrollFromPointer(p.Y);e.Handled=true;return;}
            if(Mode=="Location"&&SpatialOverlayBounds.Contains(p)){SetHoveredToggle(null);SetHoveredLink(null);ToolTip.SetTip(this,null);ToolTip.SetIsOpen(this,false);return;}
            if(_drag==null)UpdateTrackHover(p);else SetHoveredTrack(null);
            var toggle=_drag==null?_toggleHits.LastOrDefault(h=>h.rect.Contains(p)):default;
            SetHoveredToggle(toggle.key==null?null:toggle.rect);
            if(toggle.key!=null){SetHoveredLink(null);Cursor=LinkCursor;ToolTip.SetTip(this,ToggleTip(toggle.key));return;}
            var linkEvent=_drag==null?UpdateLinkHover(p):null;
            if(linkEvent!=null){ToolTip.SetTip(this,"定位声音时间线 · "+linkEvent.name);return;}
            if(_drag!=null)SetHoveredLink(null);
            if(_drag is not {} start){
                var playbackTip=Mode=="Timeline"?_playbackTips.LastOrDefault(h=>h.rect.Contains(p)).tip:null;
                if(playbackTip!=null){ToolTip.SetTip(this,playbackTip);return;}
                if(Mode=="Location")
                {
                    var spatialTip=SpatialTipAt(p);Cursor=spatialTip!=null?LinkCursor:null;ToolTip.SetTip(this,spatialTip);return;
                }
                var hit=_hits.LastOrDefault(h=>h.rect.Contains(p));ToolTip.SetTip(this,hit.item==null?null:$"{hit.item.name}\n{(Mode=="AISAC"?ControlRowTipStamp(hit.item.time):DisplayStamp(hit.item.time))} · {hit.item.kind}\n{hit.item.detail}");return;
            }
            var delta=p.X-start.X;if(Math.Abs(delta)<8)return;
            if(_panning){End=_dragEnd-delta/PlotWidth*ViewSpan;Live=false;}
            else{SelectionStart=Start+Math.Clamp((start.X-LabelWidth)/PlotWidth,0,1)*ViewSpan;SelectionEnd=Start+Math.Clamp((p.X-LabelWidth)/PlotWidth,0,1)*ViewSpan;}
            ViewChanged?.Invoke();InvalidateVisual();
        };
        PointerExited += (_,_)=>{_probeX=null;InvalidateVisual();SetHoveredTrack(null);SetAxisToggleHovered(false);SetHoveredToggle(null);SetHoveredLink(null);Cursor=null;ToolTip.SetTip(this,null);};
        PointerCaptureLost += (_,_)=>_resizeSelection=false;
        PointerReleased += (_,e)=>{_drag=null;_spatialPanStart=null;_scrollDragging=false;_spatialScrollDragging=false;e.Pointer.Capture(null);};
        PointerCaptureLost += (_,_)=>{_spatialPanStart=null;_drag=null;_spatialScrollDragging=false;_scrollDragging=false;};
        KeyDown += (_,e)=>{if(Mode=="Location"&&e.Key is Key.F or Key.Home){FitSpatial();e.Handled=true;}else if(Mode=="Location"&&e.Key==Key.C){FocusListeners();e.Handled=true;}else if(e.Key==Key.Enter&&_axisKeyboardFocus&&TimeAxisToggleVisible){SelectTimeAxis(!PreferWallTime);e.Handled=true;}else if(e.Key==Key.Escape&&Mode=="Location"&&_spatialExpandedKey!=null){CloseSpatialList();e.Handled=true;}else if(e.Key==Key.Space){_space=true;e.Handled=true;}};
        KeyUp += (_,e)=>{if(e.Key==Key.Space){_space=false;e.Handled=true;}};
        LostFocus += (_,_)=>{_space=false;_axisKeyboardFocus=false;InvalidateVisual();};
    }
    private void SetMixingScrollFromPointer(double y)
    { var track=MixingScrollTrack;var thumb=MixingScrollThumb;_vertical=Math.Clamp((y-_scrollGrab-track.Y)/Math.Max(1,track.Height-thumb.Height),0,1)*MixingMaxScroll;InvalidateVisual(); }
    private void Text(DrawingContext c,string text,double x,double y,IBrush? brush=null,double size=11)
        =>c.DrawText(new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,Font,size,brush??Palette.Muted),new Point(x,y));
    private static double TextWidth(string value,double size)
        =>new FormattedText(value,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,Font,size,Brushes.White).Width;
    private static string Elide(string value,double width,double size)
    {
        double Measure(string text)=>TextWidth(text,size);
        if(Measure(value)<=width)return value;
        const string ellipsis="…";
        if(Measure(ellipsis)>width)return "";
        int low=0,high=value.Length;
        while(low<high){var mid=(low+high+1)/2;if(Measure(value[..mid]+ellipsis)<=width)low=mid;else high=mid-1;}
        return value[..low]+ellipsis;
    }
    private void RowName(DrawingContext c,string name,double y,IBrush? brush=null)
    {using var clip=c.PushClip(new Rect(12,y,LabelWidth-24,23));Text(c,name,12,y,brush??Palette.Text,12);}
    private void Empty(DrawingContext c,string title,string description)
    {
        Text(c,Elide(title,Math.Max(0,Bounds.Width-52),18),26,105,Palette.Text,18);
        var lines=description.Split('\n');
        for(var index=0;index<lines.Length;index++)
            Text(c,Elide(lines[index],Math.Max(0,Bounds.Width-52),12),26,141+index*22,size:12);
    }
    public override void Render(DrawingContext c)
    {
        base.Render(c);c.FillRectangle(Palette.Canvas,new Rect(Bounds.Size));_links.Clear();_hits.Clear();_playbackTips.Clear();_relatedCueBounds.Clear();_expandHits.Clear();_toggleHits.Clear();_spatialHits.Clear();_spatialListHits.Clear();_spatialCueTips.Clear();SpatialMarkers.Clear();_trackRows.Clear();_majorGridXs.Clear();SpatialOverlayBounds=default;SpatialOverlayMaxScroll=0;_spatialExpandedKey=null;
        if(Events.Length==0&&SupplementMetrics.Length==0&&SpatialHistory==null){Empty(c,Mode=="Timeline"?PlaybackEmptyTitle:"等待声音到来",Mode=="Timeline"?PlaybackEmptyDescription:"在游戏音频调试中开启 CriScope 采集，或从右上角打开记录。");return;}
        if(Mode=="Location"){DrawLocations(c);return;}if(Mode=="Mixing"){DrawMixing(c);DrawScrollHint(c);return;}
        _lastTickRight=0;
        var axisStart=Math.Max(TimeOrigin,Start);
        var clockAtStart=ShowingWallTime?ClockTimeAt?.Invoke(axisStart):null;
        if(clockAtStart is { } clockStart)
        {
            var step=WallTickStep(ViewSpan,PlotWidth);
            var wallStart=clockStart.ToUnixTimeMilliseconds()/1000d;
            var wallEnd=wallStart+(End-axisStart);
            for(double seconds=Math.Ceiling(wallStart/step)*step;seconds<=wallEnd+step*.000001;seconds+=step)
            {
                var t=axisStart+seconds-wallStart;var x=X(t);
                var wall=DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(seconds*1000));
                DrawRulerMark(c,x,WallTickLabel(wall,step));
            }
            if(Mode=="Timeline")DrawMinorRulerMarks(c,wallStart,wallEnd,step,seconds=>X(axisStart+seconds-wallStart));
        }
        else
        {
            double step=WallTickStep(ViewSpan,PlotWidth);
            for(double t=Math.Max(TimeOrigin,TimeOrigin+Math.Ceiling((Start-TimeOrigin)/step)*step);t<=End;t+=step)
                DrawRulerMark(c,X(t),Stamp(t));
            if(Mode=="Timeline")DrawMinorRulerMarks(c,axisStart-TimeOrigin,End-TimeOrigin,step,seconds=>X(TimeOrigin+seconds));
        }
        c.DrawLine(new Pen(Palette.Border),new Point(0,UiMetrics.TimelineRulerHeight),new Point(Bounds.Width,UiMetrics.TimelineRulerHeight));
        DrawTimeAxisToggle(c);
        // Guides are background geometry: cards, labels and event markers must paint above them.
        if(Mode!="Timeline"&&SelectionStart is {} a&&SelectionEnd is {} b&&Math.Abs(a-b)>.000001){var l=Math.Clamp(X(Math.Min(a,b)),LabelWidth,LabelWidth+PlotWidth);var r=Math.Clamp(X(Math.Max(a,b)),LabelWidth,LabelWidth+PlotWidth);c.DrawRectangle(null,new Pen(Palette.Selection,1.5),new Rect(l,35,Math.Max(0,r-l),Math.Max(0,Bounds.Height-64)));}
        if(Selected is {} selected&&selected.time>=Start&&selected.time<=End) {
            var x=X(selected.time);
            if(Mode=="AISAC")
            {
                c.DrawLine(new Pen(Palette.Selection,1.5),new Point(x,28),new Point(x,34));
                c.DrawEllipse(Palette.Selection,null,new Point(x,28),2,2);
            }
            else c.DrawLine(new Pen(Mode=="Timeline"?Palette.Muted:Palette.Selection,Mode=="Timeline"?.6:1),new Point(x,35),new Point(x,Bounds.Height-28));
        }
        if(Mode=="AISAC")DrawControls(c);else if(Mode=="Performance")DrawResources(c);else DrawTracks(c);
        if(Mode=="Timeline")DrawMeasurement(c);
        c.FillRectangle(Palette.Canvas,new Rect(0,Bounds.Height-28,Bounds.Width,28));
        Text(c,Mode=="Timeline"?"双击聚焦    Ctrl + 点击对比    Shift 拖选    Ctrl + 滚轮缩放    空格拖动":"Ctrl 缩放 · 空格拖动 · Shift 选区",16,Bounds.Height-22,size:11);
        if(Live)Text(c,SourceConnected?"实时":"已断开",Bounds.Width-64,Bounds.Height-21,SourceConnected?Palette.Good:Palette.Request,10);
    }
    private void DrawRulerMark(DrawingContext c,double x,string label)
    {
        _majorGridXs.Add(x);
        c.DrawLine(new Pen(Palette.TimelineGrid,Mode=="Timeline"?.5:.6),new Point(x,34),new Point(x,Bounds.Height-28));
        c.DrawLine(new Pen(Palette.Muted,.8),new Point(x,28),new Point(x,34));
        var width=TextWidth(label,12);
        var left=Math.Clamp(x-width/2,LabelWidth,Math.Max(LabelWidth,Bounds.Width-width-4));
        if(left<_lastTickRight+6)return;
        Text(c,label,left,8,size:12);
        _lastTickRight=left+width;
    }
    private double _lastTickRight;
    private void DrawMinorRulerMarks(DrawingContext c,double first,double last,double step,Func<double,double> map)
    {
        if(PlotWidth*step/ViewSpan<45)return;
        var minor=step/5;
        for(var index=Math.Ceiling(first/minor);index*minor<=last+minor*.000001;index++)
        {
            if(Math.Abs(index%5)<.001)continue;
            var x=map(index*minor);
            c.DrawLine(new Pen(Palette.Border,.7),new Point(x,31),new Point(x,34));
        }
    }

    private void DrawTracks(DrawingContext c)
    {
        Text(c,"播放实例",16,43,Palette.Text,13);
        if(Peer==null && SelectionStart==null)Text(c,"声音活动",LabelWidth+10,44,Palette.Muted,12);
        c.DrawLine(new Pen(Palette.TimelineGrid,.7),new Point(LabelWidth,34),new Point(LabelWidth,Bounds.Height-28));
        var groups=PlaybackGroups();
        if(PlaybackEmptyVisible){Empty(c,PlaybackEmptyTitle,PlaybackEmptyDescription);return;}
        double y=75-_vertical;int row=0;
        using var clip=c.PushClip(new Rect(0,68,Bounds.Width,Math.Max(0,Bounds.Height-96)));
        foreach(var group in groups)
        {
            var observedEnd=group.End?.time??group.Discontinuity?.time;
            if(observedEnd is {} ended&&ended<Start)continue;
            var anchor=group.Request??group.Voices.SelectMany(v=>v).FirstOrDefault()??group.End;
            if(anchor==null)continue;
            var key="playback:"+group.Id;bool expanded=_expanded.Contains(key);
            var voiceRows=expanded?group.Voices.Where(v=>v.LastOrDefault(e=>e.kind=="stop") is not {} stop||stop.time>=Start).ToArray():[];
            double h=PlaybackRowHeight+(expanded?Math.Max(1,voiceRows.Length)*VoiceRowHeight:0);
            if(!VisibleRow(y,h)){y+=h;row+=1+(expanded?Math.Max(1,voiceRows.Length):0);continue;}
            var selectedId=Selected?.entity=="voice"?Selected.parentId:Selected?.objectId;
            bool selected=selectedId==group.Id || CueId(Peer)==group.Id;
            DrawTrackRow(c,y,PlaybackRowHeight,row++,selected);
            var categories=CategoriesFor(group,anchor);
            var primaryCategory=PrimaryCategoryFor(group,categories);
            var categoryBrush=primaryCategory is null?Palette.Muted:Palette.Category(primaryCategory.Ordinal);
            if(primaryCategory!=null)c.FillRectangle(categoryBrush,new Rect(5,y+8,3,28));
            using(c.PushTransform(Matrix.CreateTranslation(15,y+18)))
                c.DrawGeometry(null,new Pen(Palette.Muted,1.2),expanded?ExpandedChevron:CollapsedChevron);
            using(c.PushClip(new Rect(29,y+2,LabelWidth-39,20)))
                Text(c,Elide(group.Name,LabelWidth-42,14),30,y+4,selected?Palette.Selection:Palette.Text,14);
            var status=!SourceConnected&&group.ActiveVoiceCount>0?"已断开 · 保留最后状态":group.StatusLabel;
            var duration=group.DurationAt(End);
            var durationText=duration is {} seconds?DurationLabel(seconds):"";
            var categoryText=string.Join(" / ",categories.Select(e=>e.name));
            var summary=string.Join(" · ",new[]{status,durationText}.Where(text=>text.Length>0));
            using(c.PushClip(new Rect(29,y+20,LabelWidth-39,20)))
                Text(c,Elide(summary,LabelWidth-40,12),30,y+25,Palette.Muted,12);
            string FullStamp(double time)=>ClockTimeAt?.Invoke(time) is { } wall
                ? wall.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture):Stamp(time);
            var endedLabel=group.EndedAt??group.InstanceEndedAt;
            var fullTime=group.StartedAt is {} started?"开始播放："+FullStamp(started):"开始播放：未记录";
            if(group.RequestAt is {} requestedAt)fullTime="请求播放："+FullStamp(requestedAt)+"\n"+fullTime;
            if(endedLabel is {} endedTime)fullTime+="\n结束播放："+FullStamp(endedTime);
            var tip=group.Name+"\n"+summary+(categoryText.Length>0?"\nCategory："+categoryText:"\nCategory：实例归属未记录")+"\n"+fullTime;
            AddTrackTip(y,PlaybackRowHeight,tip);
            _expandHits.Add((new Rect(9,y,17,PlaybackRowHeight),key));
            _hits.Add((new Rect(27,y,LabelWidth-27,PlaybackRowHeight),anchor));
            var ranges=group.VoiceIntervals.Select(interval=>PlaybackActivityPresentation.Voice(
                interval.Begin,interval.End,group.End,End,Discontinuities)).ToArray();
            foreach(var range in PlaybackActivityPresentation.Union(ranges))
                DrawActivity(c,range,y,PlaybackRowHeight,categoryBrush,selected,false);
            // The request stays distinct from Voice allocation, with a leader to its activity lane.
            if(group.Request is {} request&&!PlaybackPresentation.IsUnknownStart(request)&&request.time>=Start&&request.time<=End)
            {
                var px=X(request.time);var py=y+11;var center=y+PlaybackRowHeight/2;
                var pen=new Pen(IsSelected(request)?Palette.Text:Palette.Request,IsSelected(request)?1.8:1.2);
                using(c.PushClip(new Rect(LabelWidth,y,PlotWidth,PlaybackRowHeight)))
                {
                    using(c.PushOpacity(.65))
                    {
                        c.DrawLine(new Pen(Palette.Muted,.8),new Point(px,py+3.5),new Point(px,center));
                        var first=ranges.Where(range=>range.Start>=request.time&&range.Start<=End).MinBy(range=>range.Start);
                        if(first!=null)c.DrawLine(new Pen(Palette.Muted,.8),new Point(px,center),new Point(X(first.Start),center));
                    }
                    using(c.PushTransform(Matrix.CreateTranslation(px,py)))
                        c.DrawGeometry(IsSelected(request)?Palette.Request:Palette.Canvas,pen,RequestDiamond);
                }
                _hits.Add((new Rect(Math.Max(LabelWidth,px-6),y+3,Math.Min(12,LabelWidth+PlotWidth-Math.Max(LabelWidth,px-6)),11),request));
            }
            if(selected&&Selected is {} point&&point.kind!="request"&&point.time>=Start&&point.time<=End)
            {
                var x=X(point.time);
                using(c.PushClip(new Rect(LabelWidth,y,PlotWidth,PlaybackRowHeight)))
                    c.DrawRectangle(Palette.Text,null,new Rect(x-1,y+14,2,16),1,1);
            }
            y+=PlaybackRowHeight;
            if(!expanded)continue;
            foreach(var voice in voiceRows)
            {
                var begin=voice.FirstOrDefault(e=>e.kind=="play")??voice[0];var stop=voice.LastOrDefault(e=>e.kind=="stop");
                if(!VisibleRow(y,VoiceRowHeight)){y+=VoiceRowHeight;row++;continue;}
                bool voiceSelected=Selected is {} current&&voice.Any(item=>item.session==current.session&&item.seq==current.seq);
                DrawTrackRow(c,y,VoiceRowHeight,row++,voiceSelected);
                var range=PlaybackActivityPresentation.Voice(begin,stop,group.End,End,Discontinuities);
                var voiceNumber=Array.IndexOf(group.Voices,voice)+1;
                c.DrawLine(new Pen(Palette.Border,.8),new Point(28,y),new Point(28,y+VoiceRowHeight/2));
                c.DrawLine(new Pen(Palette.Border,.8),new Point(28,y+VoiceRowHeight/2),new Point(35,y+VoiceRowHeight/2));
                Text(c,"Voice "+voiceNumber,40,y+7,Palette.Muted,11);
                var state=range.Gap!=null?"采集中断":stop!=null?"已结束":group.End!=null?"实例已结束":SourceConnected?"播放中":"已断开";
                var detail=range.Gap!=null?"采集中断":range.UnknownStart?"起点未记录":stop!=null?DurationLabel(stop.time-begin.time):state;
                using(c.PushClip(new Rect(94,y+3,LabelWidth-104,VoiceRowHeight-4)))
                    Text(c,Elide(detail,LabelWidth-106,10),94,y+8,range.Continues&&SourceConnected?Palette.Request:Palette.Muted,10);
                DrawActivity(c,range,y,VoiceRowHeight,categoryBrush,voiceSelected,true);
                _hits.Add((new Rect(36,y,LabelWidth-36,VoiceRowHeight),begin));
                AddTrackTip(y,VoiceRowHeight,group.Name+" · Voice "+voiceNumber+"\n"+state+
                    "\n开始播放："+(range.UnknownStart?"未记录":FullStamp(begin.time))+
                    (range.Gap!=null?"\n采集中断："+FullStamp(range.End):range.EndEvent!=null?"\n"+(range.HasObservedEnd?"声音结束：":"实例结束：")+FullStamp(range.End):"\n声音活动延续到观测末端"));
                y+=VoiceRowHeight;
            }
            if(voiceRows.Length==0)
            {
                DrawTrackRow(c,y,VoiceRowHeight,row++,false);
                Text(c,group.Voices.Length==0?"没有关联的 Voice 记录":"当前范围没有 Voice 区间",40,y+8,size:10);y+=VoiceRowHeight;
            }
        }
        _contentHeight=y+_vertical-75;
        if(row==0)Empty(c,"当前范围没有播放实例","可调整时间范围查看历史。");
    }

    private void AddTrackTip(double y,double height,string tip)
    {
        var top=Math.Max(y,68);var bottom=Math.Min(y+height,Bounds.Height-28);
        if(bottom>top)_playbackTips.Add((new Rect(4,top,Math.Max(0,Bounds.Width-26),bottom-top),tip));
    }

    private void DrawTrackRow(DrawingContext c,double y,double height,int row,bool selected)
    {
        var rect=new Rect(1,y+1,Math.Max(0,Bounds.Width-23),height-2);
        _trackRows.Add(rect);
        if(selected){c.FillRectangle(Palette.AccentSurface,rect);c.FillRectangle(Palette.Selection,new Rect(0,y+1,3,height-2));}
        else if(_hoverTrackRect==rect)c.FillRectangle(Palette.WorkspaceHover,rect);
        else if(row%2==0)c.FillRectangle(Palette.Alternate,new Rect(0,y,Math.Max(0,Bounds.Width-22),height));
        foreach(var x in _majorGridXs)
            c.DrawLine(new Pen(Palette.TimelineGrid,.5),new Point(x,y),new Point(x,y+height));
        c.DrawLine(new Pen(Palette.TimelineGrid,.7),new Point(LabelWidth,y),new Point(LabelWidth,y+height));
        c.DrawLine(new Pen(Palette.Border,.6),new Point(8,y+height),new Point(Bounds.Width-22,y+height));
        if(Selected is {} cursor&&cursor.time>=Start&&cursor.time<=End)
            c.DrawLine(new Pen(Palette.Muted,.6),new Point(X(cursor.time),y),new Point(X(cursor.time),y+height));
    }

    private void DrawActivity(DrawingContext c,PlaybackActivityRange range,double y,double rowHeight,
        IBrush brush,bool selected,bool voice)
    {
        if(range.End<Start||range.Start>End)return;
        var left=Math.Max(LabelWidth,X(range.Start));var right=Math.Min(LabelWidth+PlotWidth,X(range.End));
        if(right<left)return;
        var center=y+rowHeight/2;var barHeight=voice?5:12;var cap=voice?5:8;
        var rect=new Rect(left,center-barHeight/2,Math.Max(2,right-left),barHeight);
        using(c.PushClip(new Rect(LabelWidth,y,PlotWidth,rowHeight)))
        {
            using(c.PushOpacity(voice?.55:selected?.9:Palette.Light?.74:.72))
                c.DrawRectangle(brush,null,rect,voice?1:2,voice?1:2);
            if(selected)c.DrawRectangle(null,new Pen(brush,1),rect,voice?1:2,voice?1:2);

            if(range.UnknownStart)
            {
                c.DrawLine(new Pen(brush,1.4),new Point(left+4,center-cap+1),new Point(left,center));
                c.DrawLine(new Pen(brush,1.4),new Point(left,center),new Point(left+4,center+cap-1));
            }
            else if(range.Start>=Start)
                c.DrawLine(new Pen(brush,1.4),new Point(left,center-cap),new Point(left,center+cap));
            else DrawContinuation(left+3,false);
            if(range.Gap!=null||range.EndEvent!=null&&!range.HasObservedEnd)DrawBreak(right-5);
            else if(range.EndEvent!=null)c.DrawLine(new Pen(Palette.Muted,1.4),new Point(right,center-cap),new Point(right,center+cap));
            else DrawContinuation(right-3,true);
            if(voice&&Selected is {} point&&(IsSelected(range.Begin)||range.EndEvent!=null&&IsSelected(range.EndEvent))&&point.time>=Start&&point.time<=End)
                c.FillRectangle(Palette.Text,new Rect(X(point.time)-1,center-cap,2,cap*2));
        }
        _hits.Add((new Rect(left,center-(voice?9:6),Math.Max(1,right-left),voice?18:12),range.Begin));
        if(range.EndEvent!=null&&range.End>=Start&&range.End<=End)
            _hits.Add((new Rect(Math.Max(LabelWidth,right-5),center-(voice?9:6),Math.Min(10,LabelWidth+PlotWidth-Math.Max(LabelWidth,right-5)),voice?18:12),range.EndEvent));

        void DrawContinuation(double x,bool forward)
        {
            var direction=forward?1:-1;var extent=voice?2.5:3.5;
            c.DrawLine(new Pen(brush,1.2),new Point(x-direction*2,center-extent),new Point(x+direction,center));
            c.DrawLine(new Pen(brush,1.2),new Point(x+direction,center),new Point(x-direction*2,center+extent));
        }
        void DrawBreak(double x)
        {
            c.DrawLine(new Pen(Palette.Canvas,2.5),new Point(x-2,center+barHeight/2),new Point(x+1,center-barHeight/2));
            c.DrawLine(new Pen(brush,1.2),new Point(x-2,center+cap-1),new Point(x+1,center-cap+1));
            c.DrawLine(new Pen(brush,1.2),new Point(x+2,center+cap-1),new Point(x+5,center-cap+1));
        }
    }

    private void DrawControls(DrawingContext c)
    {
        double chipX=12,chipY=40;
        foreach(var kind in ControlPresentation.Kinds)
        {
            var width=kind=="sequence"?112:kind=="selector"?104:kind=="aisac"?90:kind=="beat"?104:82;
            if(chipX+width>Bounds.Width-12){chipX=12;chipY+=31;}
            DrawToggle(c,new Rect(chipX,chipY,width,25),ControlPresentation.KindLabel(kind),ControlKinds.Contains(kind),"control:"+kind,Palette.Control(kind));
            chipX+=width+7;
        }
        var groups=ControlRows();
        if(groups.Length==0){_contentHeight=0;Empty(c,ControlKinds.Count==0?"尚未选择控制类型":"当前筛选没有记录",ControlKinds.Count==0?"选择上方类型以查看记录。":"可调整筛选或时间范围。");return;}
        var contentTop=chipY+33;
        double y=contentTop-_vertical;int i=0;
        using var clip=c.PushClip(new Rect(0,contentTop-5,Bounds.Width,Math.Max(0,Bounds.Height-contentTop-23)));
        foreach(var group in groups)
        {
            bool expanded=_expanded.Contains(group.Key);
            double height=40+(expanded?group.Rows.Sum(r=>ControlRowHeight(r)):0);
            if(!VisibleRow(y,height,contentTop-5)){y+=height;continue;}
            c.FillRectangle(Palette.Alternate,new Rect(0,y,Bounds.Width,40));
            using(c.PushClip(new Rect(12,y+1,Math.Max(0,Bounds.Width-36),38)))
            {
                using(c.PushTransform(Matrix.CreateTranslation(12,y+8)))c.DrawGeometry(null,new Pen(Palette.Muted,1.5),Geometry.Parse(expanded?"M0,0 L5,5 L10,0":"M2,0 L7,5 L2,10"));
                Text(c,group.Name,28,y+3,group.Rows.Select(r=>r.Kind).Distinct().Count()==1?Palette.Control(group.Rows[0].Kind):Palette.Text,12);
                Text(c,group.Summary,27,y+22,Palette.Muted,10);
            }
            _expandHits.Add((new Rect(0,y,Math.Max(0,Bounds.Width-20),40),group.Key));
            y+=40;
            if(!expanded)continue;
            foreach(var row in group.Rows)
            {
                double rowHeight=ControlRowHeight(row);
                if(!VisibleRow(y,rowHeight,contentTop-5)){y+=rowHeight;continue;}
                var last=row.Latest;var samples=row.Records.Where(e=>e.time>=Start).ToArray();
                var brush=Palette.Control(last.kind);
                if(i++%2==0)c.FillRectangle(Palette.Panel,new Rect(0,y,Bounds.Width,rowHeight));
                if(Selected is {} selected && row.Records.Any(e=>e.seq==selected.seq&&e.session==selected.session)) HighlightRow(c,new Rect(24,y+1,Bounds.Width-46,rowHeight-2));
                var pointY=y+rowHeight-10;
                c.DrawLine(new Pen(Palette.Border,.7),new Point(LabelWidth+8,pointY),new Point(Bounds.Width-22,pointY));
                if(Selected is {} cursor && cursor.time>=Start&&cursor.time<=End)
                    c.DrawLine(new Pen(Palette.Selection,1),new Point(X(cursor.time),pointY-9),new Point(X(cursor.time),pointY+9));
                using(c.PushClip(new Rect(26,y+1,LabelWidth-32,rowHeight)))
                {
                    Text(c,row.Name,28,y+4,brush,12);
                    Text(c,$"{row.Records.Length} 条"+(samples.Length==0?" · 本窗无新记录":""),28,y+25,size:10);
                }
                var owners=RelatedOwners(row);
                double left=LabelWidth+10,width=Math.Max(0,Math.Min(370,Bounds.Width-left-22));
                if(owners.Length==1)DrawRelatedCue(c,owners[0],left,y+22,width);
                else if(owners.Length>1) {
                    var key="related:"+row.Key;
                    using(c.PushClip(new Rect(left,y+22,width,28)))
                        Text(c,(_expanded.Contains(key)?"▾ ":"▸ ")+$"写入时最近 · {owners[0].Name}（共 {owners.Length} 个）",left,y+26,Palette.Voice,11);
                    _expandHits.Add((new Rect(left,y+22,width,28),key));
                    if(_expanded.Contains(key))for(int ownerIndex=0;ownerIndex<owners.Length;ownerIndex++)
                        DrawRelatedCue(c,owners[ownerIndex],left+10,y+54+ownerIndex*32,Math.Max(0,width-10));
                }
                else if(row.Kind is "aisac" or "selector" && !last.objectId.StartsWith("category",StringComparison.OrdinalIgnoreCase))
                    Text(c,row.EmptyRelationshipLabel,left,y+30,size:10);
                var recent=(last.kind is "aisac" or "selector"?"最近设置：":"最近记录：")+ControlPresentation.Value(last);
                var time=ControlRowStamp(last.time);
                double recentX=LabelWidth+10,available=Math.Max(0,Bounds.Width-recentX-22),timeWidth=TextWidth(time,10);
                bool showTime=available>=timeWidth+12+TextWidth("最近设置：",12);
                var visibleRecent=Elide(recent,Math.Max(0,available-(showTime?timeWidth+12:0)),12);
                using(c.PushClip(new Rect(recentX,y+1,available,22)))
                {
                    Text(c,visibleRecent,recentX,y+5,Palette.Text,12);
                    if(showTime)Text(c,time,recentX+TextWidth(visibleRecent,12)+12,y+6,size:10);
                }
                _hits.Add((new Rect(24,y,Math.Max(0,Bounds.Width-44),rowHeight),last));
                // Discrete settings and callbacks; no interpolated curve or mixed parent value.
                foreach(var e in samples)
                {
                    var x=X(e.time);var pointBrush=e.kind=="sequence"?Palette.SequenceTag(e.name):brush;c.DrawEllipse(e.estimatedTime?null:pointBrush,e.estimatedTime?new Pen(pointBrush,1.3):null,new Point(x,pointY),3,3);
                    if(IsSelected(e))c.DrawEllipse(null,new Pen(Palette.Selection,2),new Point(x,pointY),6,6);
                    _hits.Add((new Rect(x-5,pointY-8,10,16),e));
                }

                y+=rowHeight;
            }
        }
        _contentHeight=y+_vertical-contentTop;
    }
    private PlaybackGroup[] RelatedOwners(ControlRow row)=>row.SettingOwners;
    private double ControlRowHeight(ControlRow row)=>74+(_expanded.Contains("related:"+row.Key)?RelatedOwners(row).Length*32:0);
    private void DrawRelatedCue(DrawingContext c,PlaybackGroup owner,double x,double y,double width)
    {
        _relatedCueBounds.Add(new Rect(x,y,width,28));
        var identity=ControlLabels.Get("播放实例",JsonSerializer.Serialize(new[]{owner.Request?.session??"",owner.Id})).Replace("播放实例 ","");
        var target=AssociationPresentation.Anchor(owner);
        bool hasLink=width>=28 && target is {} anchor && Events.Any(e=>e.session==anchor.session&&e.seq==anchor.seq);
        double idWidth=width>=130?TextWidth(identity,11):0;
        var label=Elide("设置时 · "+owner.Name,Math.Max(0,width-idWidth-(idWidth>0?14:0)-36),11);
        double buttonX=x+Math.Min(Math.Max(0,width-28),TextWidth(label,11)+(idWidth>0?idWidth+14:8));
        using(c.PushClip(new Rect(x,y,width,28)))
        {
            Text(c,label,x,y+4,Palette.Text,11);
            if(idWidth>0)Text(c,identity,x+TextWidth(label,11)+8,y+4,Palette.Muted,11);
            if(hasLink)
            {
                var buttonRect=new Rect(buttonX,y,28,28);
                var hovered=_hoverLinkRect==buttonRect;
                if(hovered)c.FillRectangle(Palette.Hover,buttonRect);
                c.DrawRectangle(null,new Pen(hovered?Palette.Text:Palette.Border,hovered?1.2:.8),buttonRect,4,4);
                using(c.PushTransform(Matrix.CreateScale(.65,.65)*Matrix.CreateTranslation(buttonX+6,y+5)))
                    c.DrawGeometry(null,new Pen(hovered?Palette.Text:Palette.Muted,1.6),Geometry.Parse(VisualLanguage.Path(IconKind.Locate)));
                _links.Add((buttonRect,target!));
            }
            else Text(c,"历史",buttonX,y+5,Palette.Muted,10);
        }
    }
    private void DrawToggle(DrawingContext c,Rect rect,string label,bool enabled,string key,IBrush brush)
    {
        var hovered=_hoverToggleRect==rect;
        c.DrawRectangle(hovered?Palette.Hover:enabled?Palette.Panel:Palette.Canvas,
            new Pen(hovered?Palette.Muted:Palette.Border,.8),rect,5,5);
        if(enabled)c.FillRectangle(brush,new Rect(rect.X+2,rect.Y+6,2,rect.Height-12));
        if(key is "source" or "distance-listener" or "listener") {
            using(c.PushTransform(Matrix.CreateScale(.55,.55)*Matrix.CreateTranslation(rect.X+8,rect.Y+5)))
                c.DrawGeometry(null,new Pen(enabled?Palette.Text:Palette.Muted,2),key=="source"?SpeakerIcon:EarIcon);
            Text(c,label,rect.X+29,rect.Y+5,enabled?Palette.Text:Palette.Muted,11);
        } else {
            var kind=key.StartsWith("control:")?key.Substring(8):"";
            using(c.PushTransform(Matrix.CreateScale(.5,.5)*Matrix.CreateTranslation(rect.X+8,rect.Y+6)))
                c.DrawGeometry(null,new Pen(enabled?Palette.Text:Palette.Muted,1.8),Geometry.Parse(VisualLanguage.Path(VisualLanguage.EventIcon(kind))));
            Text(c,label,rect.X+25,rect.Y+5,enabled?Palette.Text:Palette.Muted,11);
        }
        _toggleHits.Add((rect,key));
    }
    private void DrawSeries(DrawingContext c,WireEvent[] all,double y,double height,IBrush brush,bool stepped)
    {
        var samples=all.Where(e=>e.time>=Start&&e.time<=End&&double.IsFinite(e.value)).ToArray();if(samples.Length==0)return;var min=samples.Min(e=>e.value);var max=samples.Max(e=>e.value);
        if(min==max){min-=Math.Max(.1,Math.Abs(min)*.1);max+=Math.Max(.1,Math.Abs(max)*.1);}else Text(c,samples[0].kind=="metric"?$"自动范围 {MetricPresentation.Value(samples[0],min)} – {MetricPresentation.Value(samples[0],max)}":$"自动范围 {min:0.###} – {max:0.###}",LabelWidth+8,y+2,size:9);
        Point? previous=null;double pt=0;foreach(var e in samples){var p=new Point(X(e.time),y+height-8-(e.value-min)/(max-min)*(height-26));if(previous is {} prev&&!Discontinuities.Any(d=>d.time>=pt&&d.time<=e.time)&&(stepped||e.time-pt<3)){if(stepped){c.DrawLine(new Pen(brush,1.5),prev,new Point(p.X,prev.Y));c.DrawLine(new Pen(brush,1.5),new Point(p.X,prev.Y),p);}else c.DrawLine(new Pen(brush,1.5),prev,p);}c.DrawEllipse(brush,null,p,2.5,2.5);_hits.Add((new Rect(p.X-5,p.Y-6,10,12),e));previous=p;pt=e.time;}
    }
    internal static string MetricName(WireEvent e) => MetricPresentation.Name(e);
    private void DrawResources(DrawingContext c)
    {
        Text(c,"资源用量",16,45,Palette.Text,12);
        var groups=Events.Where(e=>e.kind=="metric"&&e.time<=End&&double.IsFinite(e.value)).GroupBy(e=>e.objectId+"/"+e.name).Select(g=>g.OrderBy(e=>e.time).ToArray()).Concat(SupplementMetrics.Where(e=>double.IsFinite(e.value)).Select(e=>new[]{e})).ToArray();
        if(groups.Length==0){_contentHeight=0;_vertical=0;Empty(c,"资源指标尚未提供","可通过 SDK 扩展提供 Atom / FS 内存指标。");return;}
        string Section(WireEvent e) {
            var n=(e.name+e.objectId).ToLowerInvariant();
            if(e.entity=="voice-pool")return "pool-config";
            if(n.Contains("memory"))return "memory";
            if(n.Contains("stream")||n.Contains("流式"))return "streaming";
            if(e.entity=="loudness")return "loudness";
            if(n.Contains("voice")||n.Contains("声部")||n.Contains("播放实例"))return "usage";
            return "technical-metrics";
        }
        var sections=new List<(string Id,string Title,bool Fold,WireEvent[][] Rows)>();
        foreach(var (id,title,fold) in new[]{("memory","内存",false),("streaming","Streaming",false),("usage","播放用量",false),("technical-metrics","技术性能指标",true),("loudness","响度",true),("pool-config","原生声池配置 · 待核验",true)})
        {
            var rows=groups.Where(g=>Section(g[^1])==id).ToArray();
            if(rows.Length==0)continue;
            var visibleRows=rows.Where(all=>!MetricPresentation.IsStreamingPoolCapacity(all[^1])
                ||!rows.Any(g=>g[^1].session==all[^1].session&&MetricPresentation.IsStreamingPoolUsed(g[^1]))).ToArray();
            sections.Add((id,title,fold,visibleRows));
        }
        bool CanExpandMetric(WireEvent[] all)
        {
            var last=all[^1];
            return !SupplementMetrics.Contains(last)&&!MetricPresentation.IsStreamingPoolUsed(last)
                &&last.entity!="voice-pool"&&all.Select(e=>e.time).Distinct().Take(2).Count()>1;
        }
        // Measure before painting. Clamping after painting caused a second invalidation at the scroll end.
        _contentHeight=76;
        foreach(var section in sections)
        {
            _contentHeight+=32;
            if(!section.Fold||_expanded.Contains(section.Id))
                foreach(var all in section.Rows)
                {
                    var last=all[^1];var key="metric:"+last.name+last.objectId;
                    _contentHeight+=CanExpandMetric(all)&&_expanded.Contains(key)?116:42;
                }
            _contentHeight+=12;
        }
        _vertical=Math.Clamp(_vertical,0,ResourcesMaxScroll);
        double y=76-_vertical;
        using var clip=c.PushClip(new Rect(0,68,Bounds.Width,Math.Max(0,Bounds.Height-96)));
        foreach(var (id,title,fold,rows) in sections)
        {
            bool open=!fold||_expanded.Contains(id);
            if(VisibleRow(y,32)) {
                c.FillRectangle(Palette.Panel,new Rect(8,y,Math.Max(0,Bounds.Width-16),32));
                Text(c,(fold?(open?"▾  ":"▸  "):"")+title,18,y+8,Palette.Text,12);
                if(fold)_expandHits.Add((new Rect(8,y,Math.Max(0,Bounds.Width-16),32),id));
            }
            y+=32;
            if(open)foreach(var all in rows)
            {
                var last=all[^1];
                bool pool=MetricPresentation.IsStreamingPoolUsed(last);
                var capacity=pool?groups.Select(g=>g[^1]).FirstOrDefault(e=>e.session==last.session&&MetricPresentation.IsStreamingPoolCapacity(e)):null;
                var key="metric:"+last.name+last.objectId;
                bool canExpand=CanExpandMetric(all);
                bool expanded=canExpand&&_expanded.Contains(key);
                double h=expanded?116:42;
                if(VisibleRow(y,h)) {
                    c.FillRectangle(Palette.Alternate,new Rect(18,y,Math.Max(0,Bounds.Width-36),h));
                    c.DrawLine(new Pen(Palette.Border,2),new Point(18,y),new Point(18,y+h));
                    Text(c,(canExpand?(expanded?"▾  ":"▸  "):"")+MetricName(last),30,y+10,Palette.Text,11);
                    var value=pool?MetricPresentation.StreamingPool(last,capacity):MetricPresentation.Value(last);
                    var valueWidth=Math.Max(0,Bounds.Width-LabelWidth-58);
                    using(c.PushClip(new Rect(LabelWidth+18,y+5,valueWidth,29)))
                        Text(c,Elide(value,valueWidth,15),LabelWidth+18,y+9,Palette.Text,15);
                    if(canExpand)_expandHits.Add((new Rect(20,y,LabelWidth,h),key));
                    _hits.Add((new Rect(20,y,Math.Max(0,Bounds.Width-40),h),last));
                    if(expanded)DrawSeries(c,all,y+31,75,Palette.Voice,false);
                }
                y+=h;
            }
            y+=12;
        }
    }
    private void DrawMixing(DrawingContext c)
    {
        var buses=MixingPresentation.Latest(Events,End);
        _busCount=buses.Length;_busChannels=buses.Sum(b=>b.Channels.Length);
        Text(c,"Bus 电平",16,19,Palette.Text,16);
        Text(c,BusHistoryIsSparse ? "事件采样 · 非连续电平" : "Peak / RMS · 返回槽位最大值",16,49,Palette.Muted,11);
        if(buses.Length==0){_contentHeight=0;_vertical=0;Empty(c,"Bus 电平尚未提供","确认来源已启用 Bus 监控。");return;}
        double contentHeight=buses.Sum(b=>42+(_expanded.Contains("bus:"+b.Event.objectId)?b.Channels.Length*40:0));
        _contentHeight=contentHeight;_vertical=Math.Clamp(_vertical,0,MixingMaxScroll);
        double y=86-_vertical;
        using var clip=c.PushClip(new Rect(0,75,Math.Max(0,Bounds.Width-18),MixingViewportHeight));
        foreach(var bus in buses)
        {
            var e=bus.Event;var key="bus:"+e.objectId;var expanded=_expanded.Contains(key);
            if(!VisibleRow(y,42+(expanded?bus.Channels.Length*40:0),75)){y+=42+(expanded?bus.Channels.Length*40:0);continue;}
            c.FillRectangle(Palette.Alternate,new Rect(0,y,Bounds.Width-18,40));
            RowName(c,(expanded?"− ":"+ ")+e.name,y+3,Palette.Voice);
            Text(c,$"{bus.Channels.Length} 通道 · {Stamp(e.time)}",12,y+21,size:10);
            if(bus.Channels.Length==0)Text(c,"分声道数据未提供",LabelWidth+8,y+10);
            else DrawMeter(bus.MaxPeak,bus.MaxRms,y+2);
            if(y+40>75&&y<Bounds.Height-30)
            { _expandHits.Add((new Rect(0,y,LabelWidth,40),key));_hits.Add((new Rect(LabelWidth,y,Math.Max(0,Bounds.Width-LabelWidth-18),40),e)); }
            y+=42;
            if(!expanded)continue;
            foreach(var ch in bus.Channels)
            {
                if(!VisibleRow(y,40,75)){y+=40;continue;}
                Text(c,"↳ "+ch.Label,30,y+5,Palette.Muted,11);
                DrawMeter(ch.Peak,ch.Rms,y);
                if(y+38>75&&y<Bounds.Height-30)_hits.Add((new Rect(0,y,Math.Max(0,Bounds.Width-18),38),e));
                y+=40;
            }
        }

        void DrawMeter(double peakValue,double rmsValue,double top)
        {
            static double Db(double value)=>value>0?Math.Clamp(20*Math.Log10(value),-96,6):-96;
            var peak=Db(peakValue);var rms=Db(rmsValue);var width=Math.Max(40,PlotWidth-210);
            c.FillRectangle(Palette.Panel,new Rect(LabelWidth+8,top+8,width,9));
            c.FillRectangle(Palette.Voice,new Rect(LabelWidth+8,top+8,Math.Clamp((rms+96)/102,0,1)*width,9));
            var px=LabelWidth+8+Math.Clamp((peak+96)/102,0,1)*width;
            c.DrawLine(new Pen(peak>=0?Palette.Error:Palette.Request,2),new Point(px,top+4),new Point(px,top+21));
            var readout=$"P {(peakValue<=0?"−∞":peak.ToString("0.0"))} · R {(rmsValue<=0?"−∞":rms.ToString("0.0"))} dBFS";
            var readoutX=LabelWidth+width+18;
            var readoutWidth=Math.Max(0,Bounds.Width-readoutX-22);
            using(c.PushClip(new Rect(readoutX,top+3,readoutWidth,20)))
                Text(c,Elide(readout,readoutWidth,10),readoutX,top+6,size:10);
        }
    }
    private void DrawScrollHint(DrawingContext c)
    {
        c.FillRectangle(Palette.Panel,new Rect(0,Bounds.Height-30,Bounds.Width,30));
        Text(c,$"{_busCount} Bus · {_busChannels} 通道",16,Bounds.Height-21,Palette.Muted,11);
        if(MixingMaxScroll<=0)return;
        c.FillRectangle(Palette.Border,MixingScrollTrack);
        c.FillRectangle(Palette.Muted,MixingScrollThumb);
    }
    private static readonly Geometry EarIcon=Geometry.Parse(VisualLanguage.Path(IconKind.Listener));
    private static readonly Geometry SpeakerIcon=Geometry.Parse(VisualLanguage.Path(IconKind.Source));
    private void DrawLocations(DrawingContext c)
    {
        Text(c,SpatialHistory==null?"地面俯视 · XZ":"历史地面俯视 · XZ",16,19,Palette.Text,16);
        DrawToggle(c,new Rect(16,48,108,28),"音源",ShowSources,"source",Palette.Voice);
        DrawToggle(c,new Rect(134,48,153,28),"衰减监听点",ShowDistanceListeners,"distance-listener",Palette.Listener);
        DrawToggle(c,new Rect(298,48,155,28),"基础监听器",ShowBaseListeners,"listener",Palette.Listener);
        var clusters=SpatialPresentation.Group(SpatialHistory?.Moment.Points??Events,SpatialHistory?.Moment.At??End,ShowBaseListeners,ShowSources,ShowDistanceListeners);
        var positions=clusters.SelectMany(g=>g.Items).ToArray();
        _spatialListeners=positions.Where(p=>p.entity!="source").ToArray();
        if(positions.Length==0)
        {
            _contentHeight=0;
            Empty(c,!ShowSources&&!ShowDistanceListeners&&!ShowBaseListeners?"所有空间图层已隐藏":"所选图层暂无位置", "可切换上方图层查看。");return;
        }
        bool hasListener=clusters.Any(g=>g.Entity=="distance-listener");
        Text(c,ShowDistanceListeners&&!hasListener?"衰减监听点尚未收到完整参数":$"{positions.Count(e=>e.entity=="source")} 个音源 · {positions.Count(e=>e.entity!="source")} 个监听点",16,85,ShowDistanceListeners&&!hasListener?Palette.Request:Palette.Muted);
        var expanded=clusters.FirstOrDefault(g=>_expanded.Contains(g.Key));
        double overlayWidth=Math.Min(310,Math.Max(180,Bounds.Width-40));
        double overlayHeight=Math.Min(480,Math.Max(80,Bounds.Height-144));
        if(expanded!=null)
        {
            SpatialOverlayBounds=new Rect(Math.Max(20,Bounds.Width-overlayWidth-16),112,overlayWidth,overlayHeight);
            _spatialExpandedKey=expanded.Key;
        }
        double plotRight=Bounds.Width-30;
        var plot=new Rect(40,122,Math.Max(40,Bounds.Width-80),Math.Max(40,Bounds.Height-184));
        SpatialView.Layout(positions,plot,SpatialFocusId);
        var extent=SpatialView.Extent;
        double step=Math.Pow(10,Math.Floor(Math.Log10(extent/2)));
        if(extent/2/step>=5)step*=5;else if(extent/2/step>=2)step*=2;
        var minimum=SpatialView.WorldAt(plot.BottomLeft);var maximum=SpatialView.WorldAt(plot.TopRight);
        using(var clip=c.PushClip(plot))
        {
            var firstX=Math.Ceiling(minimum.X/step)*step;
            for(int i=0;i<100&&firstX+i*step<=maximum.X;i++)
            {var world=firstX+i*step;var x=plot.Center.X+(world-SpatialView.CenterX)*SpatialView.Scale;c.DrawLine(new Pen(Palette.Border,.7),new Point(x,plot.Top),new Point(x,plot.Bottom));}
            var firstZ=Math.Ceiling(minimum.Y/step)*step;
            for(int i=0;i<100&&firstZ+i*step<=maximum.Y;i++)
            {var world=firstZ+i*step;var z=plot.Center.Y-(world-SpatialView.CenterZ)*SpatialView.Scale;c.DrawLine(new Pen(Palette.Border,.7),new Point(plot.Left,z),new Point(plot.Right,z));}
            if(SpatialHistory is {} history)
                foreach(var distance in history.Moment.Distances.Where(d=>positions.Contains(d.Source)&&positions.Contains(d.Listener)))
                {
                    DrawGroundDistance(distance.Source,distance.Listener,distance.Bound);
                }
            else if(Selected is {entity:"source"} selectedSource && positions.FirstOrDefault(p=>p.entity=="source"&&p.objectId==selectedSource.objectId) is {} source)
                foreach(var listener in _spatialListeners)
                {
                    DrawGroundDistance(source,listener,false);
                }
        }
        Text(c,"+Z ↑",44,122,size:10);Text(c,"+X →",Math.Max(44,plotRight-42),Bounds.Height-50,size:10);
        Text(c,$"每格 {step:0.###} 坐标单位",44,Bounds.Height-50,size:10);
        if(SpatialHistory is {} scene)Text(c,Elide($"{scene.Moment.Phase} · {DisplayStamp(scene.Moment.At)} · {scene.Name}（历史位置）",Math.Max(0,Bounds.Width-32),11),16,104,Palette.Request,11);
        var cueIndex=SpatialCues();
        var markers=new List<(Point Anchor,Point Icon,Rect Hit,SpatialCluster Cluster,string Caption,bool Active,Rect? Label)>();
        foreach(var placement in SpatialView.Arrange(clusters))
        {
            var cluster=placement.Cluster;
            var states=cluster.Items.Select(e=>cueIndex.For(e)).ToArray();
            var active=SpatialHistory==null&&SourceConnected&&cluster.Entity=="source"&&states.Any(s=>s.Active);
            var captions=states.OrderByDescending(s=>s.Active).Select(s=>s.Caption).Where(s=>s.Length>0).Distinct().ToArray();
            var caption=cluster.Entity!="source"?"":SpatialHistory?.Name??(captions.Length==0?"":captions[0]+(captions.Length>1?$" +{captions.Length-1}":""));
            markers.Add((placement.Anchor,placement.Icon,placement.Hit,cluster,caption,active,placement.Label));
        }
        // Compact Cue labels stay near their icon. When crowded, the icon remains available through Hover.
        foreach(var marker in markers.OrderByDescending(m=>m.Active))
        {
            var cluster=marker.Cluster;bool listener=cluster.Entity!="source";
            var brush=listener?Palette.Listener:marker.Active?Palette.Voice:Palette.Muted;
            var tip=string.Join("\n\n",cluster.Items.Take(8).Select(SpatialCueTip))+(cluster.Items.Length>1?$"\n\n同点 {cluster.Items.Length} 个对象 · 点击展开列表":"");
            var leader=SpatialPresentation.Leader(marker.Anchor,marker.Icon);
            for(int i=1;i<leader.Length;i++)c.DrawLine(new Pen(Palette.Muted,.7),leader[i-1],leader[i]);
            DrawSpatialIcon(c,marker.Icon,listener,brush);
            if(cluster.Items.Length>1)
            {
                var badge=new Rect(marker.Icon.X+5,marker.Icon.Y-15,Math.Max(14,TextWidth(cluster.Items.Length.ToString(),9)+6),14);
                c.DrawRectangle(Palette.Canvas,null,badge,3,3);Text(c,cluster.Items.Length.ToString(),badge.X+3,badge.Y,brush,9);
            }
            SpatialMarkers.Add(new(marker.Hit,cluster.Entity,marker.Caption,marker.Active,cluster.Items.Length,marker.Label,marker.Anchor));
            AddSpatialHit(marker.Hit,cluster,tip);
            if(marker.Caption.Length==0)continue;
            const double size=12;
            var label=marker.Label;
            if(label==null||expanded!=null&&label.Value.Intersects(SpatialOverlayBounds))continue;
            var caption=Elide(marker.Caption,label.Value.Width-10,size);
            var width=Math.Min(label.Value.Width,TextWidth(caption,size)+10);
            // Anchor the text edge nearest the icon; a short Cue must not float at the far end of its reserved slot.
            var captionBox=new Rect(label.Value.Right<=marker.Icon.X?label.Value.Right-width:label.Value.Left,label.Value.Y,width,label.Value.Height);
            var labelEdge=new Point(Math.Clamp(marker.Icon.X,captionBox.Left,captionBox.Right),captionBox.Center.Y);
            if(Math.Abs(labelEdge.X-marker.Icon.X)>22)c.DrawLine(new Pen(Palette.Muted,.65),marker.Icon,labelEdge);
            c.DrawRectangle(Palette.Canvas,null,captionBox,3,3);
            Text(c,caption,captionBox.X+5,captionBox.Y+3,brush,size);
            AddSpatialHit(captionBox,cluster,tip);
        }
        // Coordinate points are rendered last and NEVER displaced by the annotation layout.
        foreach(var group in markers.GroupBy(m=>m.Anchor))
        {
            var hasSource=group.Any(m=>m.Cluster.Entity=="source");
            var sharedListener=group.Any(m=>m.Cluster.Entity!="source");
            var brush=hasSource?(group.Any(m=>m.Active)?Palette.Voice:Palette.Muted):Palette.Listener;
            c.DrawEllipse(brush,new Pen(Palette.Canvas,1.2),group.Key,3.5,3.5);
            if(hasSource&&sharedListener)c.DrawEllipse(null,new Pen(Palette.Listener,1.2),group.Key,5.5,5.5);
            if(SpatialHistory!=null)c.DrawEllipse(null,new Pen(Palette.Muted,1,DashStyle.Dash),group.Key,8,8);
            if(Selected is {} chosen&&group.Any(m=>m.Cluster.Items.Any(p=>p.session==chosen.session&&p.entity==chosen.entity&&p.objectId==chosen.objectId)))
                c.DrawEllipse(null,new Pen(Palette.Selection,1.5),group.Key,8,8);
            var anchorHit=new Rect(group.Key.X-6,group.Key.Y-6,12,12);
            if(group.Count()==1)
            {
                var cluster=group.First().Cluster;
                AddSpatialHit(anchorHit,cluster,string.Join("\n\n",cluster.Items.Take(8).Select(SpatialCueTip)));
            }
            else _spatialCueTips.Add((anchorHit,"同一 XZ 坐标 · 使用引出图标选择对象\n"+string.Join("\n\n",group.SelectMany(m=>m.Cluster.Items).Take(8).Select(SpatialCueTip))));
        }
        var outside=positions.Count(p=>!plot.Contains(SpatialView.Project(p)));
        if(outside>0)Text(c,$"{outside} 个对象在画外 · F 全览",Math.Max(300,Bounds.Width-235),85,Palette.Request,11);
        Text(c,"实点为坐标 · 细线为标注 · Y 为高度 · 滚轮缩放 · 拖拽平移 · F 全览 · C 定位监听器"+(clusters.Any(cluster=>cluster.Items.Length>1)?" · 同点可展开":""),16,Bounds.Height-21,size:10);
        _contentHeight=0;
        if(expanded!=null)DrawExpanded(expanded);

        void DrawGroundDistance(WireEvent source,WireEvent listener,bool bound)
        {
            var a=SpatialView.Project(source);var b=SpatialView.Project(listener);
            var measure=SpatialPresentation.Measure(source,listener);
            c.DrawLine(new Pen(Palette.Listener,1,DashStyle.Dash),a,b);
            if(measure.Horizontal>0)Text(c,$"水平 {measure.Horizontal:0.###} · {(bound?"绑定":"参考")}",(a.X+b.X)/2+8,(a.Y+b.Y)/2-16,Palette.Listener,10);
        }
        void AddSpatialHit(Rect hit,SpatialCluster cluster,string tip)
        {
            _spatialCueTips.Add((hit,tip));
            if(cluster.Items.Length==1)_hits.Add((hit,cluster.Items[0]));
            _spatialHits.Add((hit,cluster.Items.Length==1?cluster.Items[0]:null,cluster.Items.Length>1?cluster.Key:null));
        }
        void DrawExpanded(SpatialCluster cluster)
        {
            var panel=SpatialOverlayBounds;
            double left=panel.X,top=panel.Y,width=panel.Width;
            c.FillRectangle(Palette.Canvas,new Rect(left-4,top-4,width+8,panel.Height+8));
            c.DrawRectangle(Palette.Panel,new Pen(Palette.Border),panel,5,5);
            Text(c,$"{(cluster.Entity!="source"?"监听器":"音源")}列表 · {cluster.Items.Length} 个",left+12,top+10,Palette.Text,13);
            _spatialClose=new Rect(panel.Right-36,top+4,30,30);
            c.DrawLine(new Pen(Palette.Text,1.4),new Point(panel.Right-26,top+14),new Point(panel.Right-16,top+24));
            c.DrawLine(new Pen(Palette.Text,1.4),new Point(panel.Right-16,top+14),new Point(panel.Right-26,top+24));
            _spatialListViewport=new Rect(left+1,top+38,width-14,Math.Max(1,panel.Height-44));
            SpatialOverlayMaxScroll=Math.Max(0,cluster.Items.Length*34-_spatialListViewport.Height);
            _vertical=Math.Clamp(_vertical,0,SpatialOverlayMaxScroll);
            using(var clip=c.PushClip(_spatialListViewport))
            for(int i=0;i<cluster.Items.Length;i++)
            {
                var item=cluster.Items[i];var y=_spatialListViewport.Top+i*34-_vertical;
                if(y+34<=_spatialListViewport.Top||y>=_spatialListViewport.Bottom)continue;
                if(i%2==0)c.FillRectangle(Palette.Alternate,new Rect(left+1,y,width-14,34));
                if(Selected?.objectId==item.objectId&&Selected.entity==item.entity)HighlightRow(c,new Rect(left+1,y+1,width-14,32));
                var cueState=cueIndex.For(item);
                var caption=cluster.Entity=="source"?(SpatialHistory?.Name??cueState.Caption):item.entity=="distance-listener"?"衰减监听点":"基础监听器";
                Text(c,Elide(caption.Length>0?caption:"未记录播放关联",width-24,11),left+12,y+3,cluster.Entity!="source"?Palette.Listener:cueState.Active&&SpatialHistory==null&&SourceConnected?Palette.Voice:Palette.Muted,11);
                Text(c,$"对象 {i+1} · X {item.x:0.##} · Y {item.y:0.##} · Z {item.z:0.##}",left+12,y+19,size:9);
                var hitTop=Math.Max(y,_spatialListViewport.Top);var hitBottom=Math.Min(y+34,_spatialListViewport.Bottom);
                if(hitBottom>hitTop)_spatialListHits.Add((new Rect(left+1,hitTop,width-14,hitBottom-hitTop),item));
            }
            if(SpatialOverlayMaxScroll>0)
            {
                _spatialScrollTrack=new Rect(panel.Right-12,_spatialListViewport.Top,10,_spatialListViewport.Height);
                var thumbHeight=Math.Max(24,_spatialListViewport.Height*_spatialListViewport.Height/(cluster.Items.Length*34));
                _spatialScrollThumb=new Rect(_spatialScrollTrack.X,_spatialScrollTrack.Y+_vertical/SpatialOverlayMaxScroll*(_spatialScrollTrack.Height-thumbHeight),10,thumbHeight);
                c.FillRectangle(Palette.Border,_spatialScrollTrack);c.FillRectangle(Palette.Muted,_spatialScrollThumb);
            }
        }
    }
    private void DrawSpatialIcon(DrawingContext c,Point point,bool listener,IBrush? brush=null)
    {
        using var transform=c.PushTransform(Matrix.CreateScale(.78,.78)*Matrix.CreateTranslation(point.X-11,point.Y-11));
        c.DrawGeometry(null,new Pen(brush??(listener?Palette.Listener:Palette.Voice),1.8),listener?EarIcon:SpeakerIcon);
    }

}
