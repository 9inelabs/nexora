using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NexAudio.App.ViewModels;
using Nexora.Audio.Dsp;
using Nexora.Audio.Mix;

namespace NexAudio.App.Controls;

/// <summary>Two projections of the same staged routes. All editing goes through RackGraph.</summary>
public sealed class RackMap : Control
{
    private const int W=158, H=68, Left=170, Top=66, Row=50;
    private double Col => Math.Clamp((Bounds.Width-Left)/Math.Max(1,_columns.Length),110,185);
    private static readonly IBrush Mint=Brush.Parse("#59EAD2"), Violet=Brush.Parse("#E892FF"),
        Blue=Brush.Parse("#60CAFF"), Gold=Brush.Parse("#FFCA60"), Purple=Brush.Parse("#BDA2FF"),
        Panel=Brush.Parse("#171E26"), Dim=Brush.Parse("#98A9BD"), Line=Brush.Parse("#2A3541");
    private static readonly DrawingBrush GridBrush = new()
    {
        Drawing = new GeometryDrawing
        {
            Brush=Line, Geometry=new EllipseGeometry(new Rect(9,9,2,2))
        },
        SourceRect=new RelativeRect(0,0,20,20,RelativeUnit.Absolute),
        DestinationRect=new RelativeRect(0,0,20,20,RelativeUnit.Absolute),
        TileMode=TileMode.Tile
    };
    private static IBrush Ink(RackPort n) => n.Role switch
    {
        "Input" => Mint, "Output" => Gold, "Group" => Violet, "Sum" => Purple, _ => Blue
    };
    private NexAudioViewModel? _vm;
    private readonly Dictionary<RackPort,Rect> _nodes = [];
    private readonly Dictionary<RackPort,Geometry> _curves = [];
    private RackPort[] _columns = [];
    private RackPort? _drag;
    private Point _start, _end;
    private bool _cable, _attached;
    private double Zoom => _vm?.CablesOpen == true ? _vm.WireZoom : 1;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached=true;
        Bind();
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached=false;
        Bind();
        base.OnDetachedFromVisualTree(e);
    }
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Bind();
    }
    private void Bind()
    {
        if (_vm != null) _vm.PropertyChanged -= Changed;
        _vm = _attached ? DataContext as NexAudioViewModel : null;
        if (_vm != null) _vm.PropertyChanged += Changed;
        LayoutNodes();
    }
    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case "WireTargets": case "WirePage": case "WireBank": LayoutNodes(); break;
            case "WireZoom": InvalidateMeasure(); InvalidateVisual(); break;
            case "LiveMeters": case "WireGrid": case "WireSource": case "WireTarget": InvalidateVisual(); break;
        }
    }
    private void LayoutNodes()
    {
        _nodes.Clear();
        _curves.Clear();
        _drag=null;
        InvalidateMeasure();
        InvalidateVisual();
        if (_vm is not { WireOpen:true } vm) return;
        if (vm.MatrixOpen)
        {
            _columns=vm.WireTargets.Where(t=>vm.WireBank<=0 ? t.Usb==0 : t.Usb>0 && (t.Usb-1)/8+1==vm.WireBank).ToArray();
            return;
        }
        void Place(RackPort n, double x, double y)
        {
            var manual=n.Strip?.Layout;
            var r=new Rect(manual?.X ?? x, manual?.Y ?? y,W,H);
            if (manual?.X == null)
                while (_nodes.Values.Any(b=>b.Inflate(8).Intersects(r))) r=r.Translate(new Vector(0,92));
            _nodes[n]=r;
            if (n.Strip is not {} strip) return;
            var filter=FilterSettings.From(strip);
            var curve=new StreamGeometry();
            using var path=curve.Open();
            for(int i=0;i<=48;i++)
            {
                var db=StripFilters.ResponseDb(filter,20*Math.Pow(1000,i/48d),48000);
                var p=new Point(i*1.32,-Math.Clamp(db,-12,12));
                if(i==0) path.BeginFigure(p,false); else path.LineTo(p);
            }
            path.EndFigure(false);
            _curves[n]=curve;
        }
        foreach(var strip in Routing.Order(vm.WireMix) ?? [])
        {
            var n=vm.WireSources.FirstOrDefault(p=>p.Strip==strip);
            if(n==null) continue;
            var feeds=_nodes.Where(b=>b.Key.Strip?.SendTo(n.Id)!=null).Select(b=>b.Value).ToList();
            var x=feeds.Count>0 ? feeds.Max(r=>r.X)+228 : strip.LiveInput>0 ? 36 : 264;
            var y=feeds.Count>0 ? feeds.Average(r=>r.Y) : 36;
            if (feeds.Count == 0 && strip.LiveInput > 0 && strip.Sends.Count > 1)
                y = _nodes.Values.Select(r=>r.Bottom).DefaultIfEmpty(-44).Max()+80;
            Place(n,x,y);
        }
        var right=_nodes.Values.Select(b=>b.X).DefaultIfEmpty().Max()+228;
        foreach(var output in vm.WireTargets.Where(t=>t.Usb>0))
        {
            var src=vm.WireSources.FirstOrDefault(s=>vm.Linked(s,output));
            if(src!=null && _nodes.TryGetValue(src,out var box)) Place(output,right,box.Y);
        }
    }
    protected override Size MeasureOverride(Size availableSize)
    {
        if (_vm is { MatrixOpen:true } vm) return new(Left+110*_columns.Length,Top+Row*vm.WireSources.Count);
        return new((_nodes.Values.Select(r=>r.Right).DefaultIfEmpty().Max()+36)*Zoom,
            (_nodes.Values.Select(r=>r.Bottom).DefaultIfEmpty().Max()+40)*Zoom);
    }
    private static void Label(DrawingContext c,string text,double x,double y,IBrush ink,double size=12,int max=24)
        => c.DrawText(GraphKit.Text(text.Length>max ? text[..(max-1)]+"…" : text,size,ink),new Point(x,y));

    public override void Render(DrawingContext c)
    {
        if (_vm is not { WireOpen:true } vm) return;
        c.FillRectangle(Brushes.Transparent,new Rect(Bounds.Size));
        if (vm.WireSources.Count==0) { Label(c,"Add an input node to begin routing.",30,30,Dim,14,50); return; }
        if (vm.MatrixOpen) { MatrixGrid(c,vm); return; }
        using var scale=c.PushTransform(Matrix.CreateScale(Zoom,Zoom));
        if(vm.WireGrid)
        {
            // A tiled brush keeps grid work independent of the scroll extent.
            c.FillRectangle(GridBrush,new Rect(0,0,Bounds.Width/Zoom,Bounds.Height/Zoom));
        }
        foreach(var (src,box) in _nodes)
        {
            if(src.Strip==null) continue;
            foreach(var (dst,target) in _nodes)
            {
                if(!vm.Linked(src,dst)) continue;
                var disabled=vm.WireAudio && src.Strip.SendTo(dst.Id)?.On==false;
                Cable(c,Position(src,box).Center + new Vector(W/2,0),Position(dst,target).Center - new Vector(W/2,0),
                    !vm.WireAudio ? Gold : disabled ? Dim : Ink(dst),disabled || !vm.WireAudio);
            }
        }
        if (_cable && _drag!=null) Cable(c,_nodes[_drag].Center + new Vector(W/2,0),_end,Blue,false);
        foreach(var (n,box) in _nodes)
        {
            var r=Position(n,box);
            var ink=Ink(n);
            var selected=n==vm.WireSource || n==vm.WireTarget;
            c.DrawRectangle(Panel,new Pen(ink,selected?2.3:1.1),r,9,9);
            if(n.Role!="Input" || !vm.WireAudio) c.DrawEllipse(ink,null,r.Center - new Vector(W/2,0),5,5);
            if(n.Strip!=null) c.DrawEllipse(ink,null,r.Center + new Vector(W/2,0),5,5);
            Label(c,n.Name,r.X+24,r.Y+10,Brushes.White,14,15);
            var source=n.Strip==null ? vm.WireSources.FirstOrDefault(s=>vm.Linked(s,n)) : n;
            var row=vm.LiveStrips.FirstOrDefault(b=>b.Strip.Id==source?.Id);
            var level=Math.Clamp(((row?.OutputDb ?? -60)+60)/60,0,1);
            for(int i=0;i<11;i++)
                c.FillRectangle(level*11>i ? row?.Clipped==true ? Brushes.OrangeRed : Mint : Line,
                    new Rect(r.X+10,r.Y+53-4*i,6,3));
            var caption=n.Strip?.LiveInput>0 ? $"IN {n.Strip.LiveInput:00}" : n.Role.ToUpperInvariant();
            Label(c,caption,r.X+24,r.Y+40,ink,9);
            if (_curves.TryGetValue(n,out var curve))
            {
                using var translate=c.PushTransform(Matrix.CreateTranslation(r.X+87,r.Y+47));
                c.DrawLine(new Pen(Line),new(0,0),new(64,0));
                c.DrawGeometry(null,new Pen(ink,1.5),curve);
            }
        }
    }
    private static void Cable(DrawingContext c,Point a,Point b,IBrush ink,bool dashed)
    {
        var curve=new StreamGeometry();
        var dx=Math.Max(36,Math.Abs(a.X-b.X)*.5);
        using(var g=curve.Open())
        {
            g.BeginFigure(a,false);
            g.CubicBezierTo(new(a.X+dx,a.Y),new(b.X-dx,b.Y),b);
            g.EndFigure(false);
        }
        c.DrawGeometry(null,new Pen(ink,2,dashed?DashStyle.Dash:null),curve);
    }
    private void MatrixGrid(DrawingContext c,NexAudioViewModel vm)
    {
        Label(c,"SOURCE   /   TO",15,25,Dim,11);
        if (_columns.Length==0) Label(c,"Add a group or choose a USB bank.",Left,25,Dim,12,45);
        for(int i=0;i<_columns.Length;i++)
        {
            var d=_columns[i];
            var x=Left+i*Col;
            Label(c,d.Role.ToUpperInvariant(),x+9,13,Ink(d),10);
            Label(c,d.Name,x+9,32,Brushes.White,12,(int)((Col-15)/8));
        }
        var pen=new Pen(Line);
        for(int j=0;j<vm.WireSources.Count;j++)
        {
            var s=vm.WireSources[j];
            var y=Top+Row*j;
            c.DrawRectangle(Panel,pen,new Rect(0,y,Left,Row));
            Label(c,s.Name,14,y+7,Ink(s),13,19);
            Label(c,s.Strip?.LiveInput>0 ? $"USB {s.Strip.LiveInput:00}" : s.Role.ToUpperInvariant(),14,y+25,Dim,10);
            for(int i=0;i<_columns.Length;i++)
            {
                var d=_columns[i];
                var r=new Rect(Left+i*Col,y,Col,Row);
                bool selected=s==vm.WireSource && d==vm.WireTarget;
                c.DrawRectangle(selected?Panel:null,selected?new Pen(Blue):pen,r);
                if(vm.Linked(s,d))
                {
                    var colour=vm.WireAudio && s.Strip?.SendTo(d.Id)?.On==false ? Dim : Ink(d);
                    c.DrawEllipse(null,new Pen(colour),r.Center,11,11);
                    c.DrawEllipse(colour,null,r.Center,6,6);
                }
                else if(s==d || (!vm.WireAudio && s.Role!="Input")) Label(c,"—",r.Center.X-6,r.Center.Y-8,Dim);
                else if(d.Usb>0 && vm.WireMix.Outputs[d.Usb-1].Source is var path && path!="off" && path!=$"in:{d.Usb}")
                    Label(c,"×",r.Center.X-4,r.Center.Y-9,Gold,14);
                else c.DrawEllipse(Line,null,r.Center,3,3);
            }
        }
    }
    private Rect Position(RackPort n,Rect r)
    {
        if(n!=_drag || _cable || ((Vector)(_end-_start)).Length<5) return r;
        double step=_vm?.WireSnap==true ? 20 : 1;
        double Snap(double v)=>Math.Max(0,Math.Round(v/step)*step);
        var next=r.Translate(_end-_start);
        return new Rect(Snap(next.X),Snap(next.Y),W,H);
    }
    private Point At(PointerEventArgs e)
    {
        var p=e.GetPosition(this);
        return new(p.X/Zoom,p.Y/Zoom);
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if(_vm is not {} vm) return;
        var p=At(e);
        var left=e.GetCurrentPoint(this).Properties.IsLeftButtonPressed;
        if(vm.MatrixOpen)
        {
            int i=(int)((p.X-Left)/Col), j=(int)((p.Y-Top)/Row);
            if(p.Y<Top || j>=vm.WireSources.Count) return;
            if(p.X<Left) vm.WireSource=vm.WireSources[j];
            else if(i<_columns.Length) vm.PickWire(vm.WireSources[j].Id,_columns[i].Id,left);
            return;
        }
        var n=_nodes.LastOrDefault(b=>b.Value.Inflate(7).Contains(p)).Key;
        if(n==null || !left) return;
        var r=_nodes[n];
        if(n.Usb>0 || (p.X<r.Left+8 && vm.WireTargets.Contains(n))) { vm.WireTarget=n; return; }
        vm.WireSource=n;
        if(e.ClickCount==2) { vm.EditWireNodeCommand.Execute(null); return; }
        _drag=n;
        _cable=p.X>=r.Right-13;
        _start=_end=p;
        e.Pointer.Capture(this);
        e.Handled=true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if(_drag==null) return;
        _end=At(e);
        InvalidateVisual();
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if(_drag is not {} src || _vm is not {} vm) return;
        _end=At(e);
        var r=Position(src,_nodes[src]);
        var dst=_nodes.LastOrDefault(b=>b.Value.Inflate(9).Contains(_end)).Key;
        _drag=null;
        e.Pointer.Capture(null);
        if(_cable && dst!=null && dst!=src) vm.PickWire(src.Id,dst.Id,!vm.Linked(src,dst));
        else if(!_cable && ((Vector)(_end-_start)).Length>=5) vm.MoveWireNode(src.Id,(int)r.X,(int)r.Y);
        InvalidateVisual();
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _drag=null;
        InvalidateVisual();
    }
}
