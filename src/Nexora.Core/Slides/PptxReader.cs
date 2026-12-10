using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Nexora.Core.Model;

namespace Nexora.Core.Slides;

/// <summary>A picture or video taken out of a .pptx, to be put in the media bin.</summary>
public sealed record PptxMedia(string Name, byte[] Bytes);

/// <summary>What an import made: the deck, the files it needs, and what could not come across.</summary>
public sealed record PptxImport(Deck Deck, IReadOnlyList<PptxMedia> Media, IReadOnlyList<string> Notes);

/// <summary>
/// Reads a PowerPoint file into an editable deck: text boxes, shapes, lines, pictures, video, tables, backgrounds,
/// speaker notes, hidden slides, sections, transitions (Morph too) and the common animations. Charts, SmartArt and
/// other things NEXORA cannot edit are left out and listed, so the operator knows to check those slides.
/// </summary>
public static class PptxReader
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace P14 = "http://schemas.microsoft.com/office/powerpoint/2010/main";
    private const double Emu = 12700; // per point

    public const int MaxMediaBytes = 400 * 1024 * 1024;

    /// <summary>A motion path as PowerPoint writes it ("M 0 0 L 0.25 0.1 E"), from where the object starts.</summary>
    public static IReadOnlyList<PathPoint> ParsePath(string? path) => Reader.ParsePath(path);

    public static PptxImport Read(string path, string? title = null)
    {
        using var zip = ZipFile.OpenRead(path);
        return new Reader(zip).Read(title ?? Path.GetFileNameWithoutExtension(path));
    }

    public static PptxImport Read(Stream stream, string title)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        return new Reader(zip).Read(title);
    }

    private sealed class Reader(ZipArchive zip)
    {
        private readonly List<PptxMedia> _media = [];
        private readonly Dictionary<string, string> _mediaByPart = new();
        private readonly List<string> _notes = [];
        private readonly Dictionary<string, int> _skipped = new();
        private Dictionary<string, string> _scheme = new();
        private Dictionary<string, string> _clrMap = new();
        private string _major = "Calibri Light", _minor = "Calibri";
        private double _slideWEmu, _slideHEmu, _unitsPerPt, _deckW, _deckH;
        private int _objectCount;

        // ---------- The package ----------

        private XDocument? Xml(string part)
        {
            var e = zip.GetEntry(part.TrimStart('/'));
            if (e is null) return null;
            using var s = e.Open();
            return XDocument.Load(s);
        }

        private static string Folder(string part) => part.Contains('/') ? part[..part.LastIndexOf('/')] : "";

        private static string Resolve(string fromPart, string target)
        {
            if (target.StartsWith('/')) return target.TrimStart('/');
            var parts = Folder(fromPart).Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
            foreach (var seg in target.Split('/'))
            {
                if (seg == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
                else if (seg != ".") parts.Add(seg);
            }
            return string.Join('/', parts);
        }

        /// <summary>A part's relationships: id → (type, target part or link, external).</summary>
        private Dictionary<string, (string Type, string Target, bool External)> Rels(string part)
        {
            var relPart = $"{Folder(part)}/_rels/{part[(part.LastIndexOf('/') + 1)..]}.rels".TrimStart('/');
            var map = new Dictionary<string, (string, string, bool)>();
            if (Xml(relPart) is not { } doc) return map;
            foreach (var r in doc.Root!.Elements(Rel + "Relationship"))
            {
                var ext = (string?)r.Attribute("TargetMode") == "External";
                var target = (string?)r.Attribute("Target") ?? "";
                map[(string?)r.Attribute("Id") ?? ""] = ((string?)r.Attribute("Type") ?? "", ext ? target : Resolve(part, target), ext);
            }
            return map;
        }

        private static string? RelOfType(Dictionary<string, (string Type, string Target, bool External)> rels, string type) =>
            rels.Values.FirstOrDefault(r => r.Type.EndsWith("/" + type, StringComparison.Ordinal)).Target;

        private string? MediaFile(string part)
        {
            if (_mediaByPart.TryGetValue(part, out var have)) return have;
            var e = zip.GetEntry(part);
            if (e is null || e.Length > MaxMediaBytes) return null;
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            var ext = Path.GetExtension(part).ToLowerInvariant();
            if (ext is ".emf" or ".wmf" or ".tif" or ".tiff" or ".svg") { Skip("pictures in a format NEXORA cannot show (EMF/WMF/TIFF/SVG)"); return null; }
            var name = $"pptx-{_media.Count + 1}{ext}";
            _media.Add(new PptxMedia(name, ms.ToArray()));
            _mediaByPart[part] = name;
            return name;
        }

        private void Skip(string what) => _skipped[what] = _skipped.GetValueOrDefault(what) + 1;

        // ---------- The deck ----------

        public PptxImport Read(string title)
        {
            const string presPart = "ppt/presentation.xml";
            var pres = Xml(presPart) ?? throw new InvalidDataException("This is not a PowerPoint file (no presentation part).");
            var root = pres.Root!;
            var size = root.Element(P + "sldSz");
            _slideWEmu = Num(size?.Attribute("cx"), 12192000);
            _slideHEmu = Num(size?.Attribute("cy"), 6858000);
            var (dw, dh) = Deck.Size(_slideWEmu, _slideHEmu);
            (_deckW, _deckH) = (dw, dh);
            _unitsPerPt = Math.Min(dw, dh) / (Math.Min(_slideWEmu, _slideHEmu) / Emu);

            var presRels = Rels(presPart);
            var slideParts = root.Element(P + "sldIdLst")?.Elements(P + "sldId")
                .Select(s => (Id: (string?)s.Attribute("id") ?? "", Rel: (string?)s.Attribute(R + "id") ?? ""))
                .Where(s => presRels.ContainsKey(s.Rel)).Select(s => (s.Id, Part: presRels[s.Rel].Target)).ToList() ?? [];

            // Sections (PowerPoint 2010+): slide id → section name at the first slide of each.
            var sectionAt = new Dictionary<string, string>();
            foreach (var sec in root.Descendants().Where(e => e.Name.LocalName == "section"))
                if (sec.Descendants().FirstOrDefault(e => e.Name.LocalName == "sldId") is { } first && (string?)first.Attribute("id") is { } sid)
                    sectionAt[sid] = (string?)sec.Attribute("name") ?? "";

            DeckTheme? theme = null;
            var slides = new List<DeckSlide>();
            foreach (var (id, part) in slideParts.Take(Deck.MaxSlides))
            {
                var slide = ReadSlide(part, ref theme);
                if (slide is null) continue;
                if (sectionAt.TryGetValue(id, out var sec) && sec.Length > 0 && !sec.StartsWith("Default", StringComparison.OrdinalIgnoreCase)) slide = slide with { Section = sec };
                slides.Add(slide);
            }
            if (slideParts.Count > Deck.MaxSlides) _notes.Add($"Only the first {Deck.MaxSlides} slides came in.");
            if (slides.Count == 0) throw new InvalidDataException("No slides were found in this file.");

            foreach (var (what, n) in _skipped) _notes.Add($"{n} × {what} left out.");
            var deck = new Deck(Deck.NewId(), title.Trim().Length == 0 ? "Imported" : title.Trim(), slides, theme, dw, dh).Clamped();
            return new PptxImport(deck, _media, _notes);
        }

        // ---------- Masters, layouts, themes ----------

        private sealed record Template(XElement? LayoutTree, XElement? MasterTree, XElement? MasterTxStyles, XElement? LayoutBg, XElement? MasterBg, string MasterPart, string LayoutPart);

        private readonly Dictionary<string, Template> _templates = new();

        private Template TemplateFor(string slidePart)
        {
            var layoutPart = RelOfType(Rels(slidePart), "slideLayout");
            if (layoutPart is null) return new Template(null, null, null, null, null, "", "");
            if (_templates.TryGetValue(layoutPart, out var t)) return t;
            var layout = Xml(layoutPart)?.Root;
            var masterPart = RelOfType(Rels(layoutPart), "slideMaster");
            var master = masterPart is null ? null : Xml(masterPart)?.Root;
            if (master is not null && masterPart is not null && _scheme.Count == 0)
            {
                if (master.Element(P + "clrMap") is { } map)
                    foreach (var a in map.Attributes()) _clrMap[a.Name.LocalName] = a.Value;
                if (RelOfType(Rels(masterPart), "theme") is { } themePart && Xml(themePart)?.Root is { } th)
                {
                    if (th.Descendants(A + "clrScheme").FirstOrDefault() is { } cs)
                        foreach (var c in cs.Elements())
                            if (ColourOf(c.Elements().FirstOrDefault(), null) is { } hex) _scheme[c.Name.LocalName] = hex;
                    _major = (string?)th.Descendants(A + "majorFont").FirstOrDefault()?.Element(A + "latin")?.Attribute("typeface") ?? _major;
                    _minor = (string?)th.Descendants(A + "minorFont").FirstOrDefault()?.Element(A + "latin")?.Attribute("typeface") ?? _minor;
                }
            }
            t = new Template(layout?.Element(P + "cSld")?.Element(P + "spTree"), master?.Element(P + "cSld")?.Element(P + "spTree"),
                master?.Element(P + "txStyles"), layout?.Element(P + "cSld")?.Element(P + "bg"), master?.Element(P + "cSld")?.Element(P + "bg"),
                masterPart ?? "", layoutPart);
            _templates[layoutPart] = t;
            return t;
        }

        /// <summary>The layout's or master's placeholder that a slide placeholder takes its place and style from.</summary>
        private static XElement? Inherited(XElement? tree, string? type, string? idx)
        {
            if (tree is null) return null;
            var phs = tree.Descendants(P + "ph").ToList();
            XElement? hit = null;
            if (idx is not null) hit = phs.FirstOrDefault(p => (string?)p.Attribute("idx") == idx);
            var t = type ?? "body";
            hit ??= phs.FirstOrDefault(p => ((string?)p.Attribute("type") ?? "body") == t);
            if (hit is null && t == "ctrTitle") hit = phs.FirstOrDefault(p => (string?)p.Attribute("type") == "title");
            if (hit is null && t is "subTitle" or "obj") hit = phs.FirstOrDefault(p => ((string?)p.Attribute("type") ?? "body") == "body");
            return hit?.Ancestors().FirstOrDefault(e => e.Name.LocalName is "sp" or "pic");
        }

        // ---------- A slide ----------

        private DeckSlide? ReadSlide(string part, ref DeckTheme? theme)
        {
            var doc = Xml(part)?.Root;
            if (doc is null) return null;
            var rels = Rels(part);
            var tpl = TemplateFor(part);
            if (theme is null && _scheme.Count > 0)
            {
                var bg = BackgroundColour(tpl.MasterBg, tpl.MasterPart) ?? Scheme("bg1") ?? "#FFFFFF";
                theme = new DeckTheme(bg, Scheme("tx1") ?? "#000000", Scheme("accent1") ?? "#4472C4", _major, _minor);
            }
            var ctx = new SlideCtx(part, rels, tpl);
            var tree = doc.Element(P + "cSld")?.Element(P + "spTree");
            var objects = new List<SlideObject>();
            if (tree is not null) Walk(tree, ctx, objects, Identity);

            // Background: the slide's, else the layout's, else the master's.
            string? bgColour = null, bgFile = null;
            foreach (var (bg, owner) in new[] { (doc.Element(P + "cSld")?.Element(P + "bg"), part), (tpl.LayoutBg, tpl.LayoutPart), (tpl.MasterBg, tpl.MasterPart) })
            {
                if (bg is null) continue;
                if (bg.Descendants(A + "blip").FirstOrDefault() is { } blip && (string?)blip.Attribute(R + "embed") is { } rid && Rels(owner).TryGetValue(rid, out var rel))
                    bgFile = MediaFile(rel.Target);
                bgColour = BackgroundColour(bg, owner);
                break;
            }

            var notes = "";
            if (RelOfType(rels, "notesSlide") is { } notesPart && Xml(notesPart)?.Root is { } nroot)
            {
                var body = nroot.Descendants(P + "sp").FirstOrDefault(sp => (string?)sp.Descendants(P + "ph").FirstOrDefault()?.Attribute("type") == "body");
                if (body is not null) notes = Paragraphs(body.Element(P + "txBody")).Trim();
            }

            var hidden = (string?)doc.Attribute("show") == "0";
            var slide = new DeckSlide(DeckTemplates.NewSlideId(), objects, bgColour is null || bgColour == theme?.Background ? null : bgColour, bgFile,
                notes.Length > 6000 ? notes[..6000] : notes, hidden, "", ReadTransition(doc), null);
            slide = slide with { Builds = ReadBuilds(doc, ctx) };
            return slide;
        }

        private string? BackgroundColour(XElement? bg, string owner)
        {
            if (bg is null) return null;
            if (bg.Element(P + "bgPr") is { } pr)
            {
                if (pr.Element(A + "solidFill") is { } sf) return ColourOf(sf.Elements().FirstOrDefault(), null);
                if (pr.Element(A + "gradFill") is { } gf) return ColourOf(gf.Descendants(A + "gs").FirstOrDefault()?.Elements().FirstOrDefault(), null);
            }
            if (bg.Element(P + "bgRef") is { } bgRef) return ColourOf(bgRef.Elements().FirstOrDefault(), null);
            return null;
        }

        private sealed record SlideCtx(string Part, Dictionary<string, (string Type, string Target, bool External)> Rels, Template Tpl)
        {
            /// <summary>PowerPoint shape id → our object id (animations point at shapes by id).</summary>
            public Dictionary<string, string> Ids { get; } = new();
        }

        /// <summary>Turns a child's EMU box into the slide's (groups scale and move their children).</summary>
        private delegate (double X, double Y, double W, double H) Map(double x, double y, double w, double h);

        private static readonly Map Identity = (x, y, w, h) => (x, y, w, h);

        private void Walk(XElement tree, SlideCtx ctx, List<SlideObject> into, Map map)
        {
            foreach (var el in tree.Elements())
            {
                if (into.Count >= DeckSlide.MaxObjects) { Skip("objects past the limit of " + DeckSlide.MaxObjects + " a slide"); return; }
                var node = el;
                if (el.Name.LocalName == "AlternateContent")
                    node = el.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback")?.Elements().FirstOrDefault()
                        ?? el.Elements().FirstOrDefault()?.Elements().FirstOrDefault() ?? el;
                switch (node.Name.LocalName)
                {
                    case "sp": Shape(node, ctx, into, map); break;
                    case "pic": Picture(node, ctx, into, map); break;
                    case "cxnSp": Connector(node, ctx, into, map); break;
                    case "graphicFrame": Frame(node, ctx, into, map); break;
                    case "grpSp":
                    {
                        var x = node.Element(P + "grpSpPr")?.Element(A + "xfrm");
                        var (ox, oy, ow, oh) = Xfrm(x);
                        var ch = x?.Element(A + "chOff");
                        var che = x?.Element(A + "chExt");
                        double cx = Num(ch?.Attribute("x"), ox), cy = Num(ch?.Attribute("y"), oy);
                        double cw = Num(che?.Attribute("cx"), ow), chh = Num(che?.Attribute("cy"), oh);
                        var sx = cw > 0 ? ow / cw : 1;
                        var sy = chh > 0 ? oh / chh : 1;
                        Map inner = (a, b, w, h) => map(ox + (a - cx) * sx, oy + (b - cy) * sy, w * sx, h * sy);
                        var before = into.Count;
                        Walk(node, ctx, into, inner);
                        if (into.Count - before > 1)
                        {
                            var g = "g" + Guid.NewGuid().ToString("N")[..8];
                            for (var i = before; i < into.Count; i++) into[i] = into[i] with { Group = into[i].Group ?? g };
                        }
                        break;
                    }
                    case "nvGrpSpPr" or "grpSpPr" or "extLst": break;
                    case "contentPart": Skip("ink drawings"); break;
                    default: break;
                }
            }
        }

        private static (double X, double Y, double W, double H) Xfrm(XElement? x)
        {
            var off = x?.Element(A + "off");
            var ext = x?.Element(A + "ext");
            return (Num(off?.Attribute("x"), 0), Num(off?.Attribute("y"), 0), Num(ext?.Attribute("cx"), 0), Num(ext?.Attribute("cy"), 0));
        }

        private (double X, double Y, double W, double H, double Rot, bool FlipH, bool FlipV)? Place(XElement spPr, XElement? inherited, Map map)
        {
            var x = spPr.Element(A + "xfrm") ?? inherited?.Descendants(A + "xfrm").FirstOrDefault();
            if (x is null) return null;
            var (ex, ey, ew, eh) = map(Xfrm(x).X, Xfrm(x).Y, Xfrm(x).W, Xfrm(x).H);
            return (ex / _slideWEmu, ey / _slideHEmu, ew / _slideWEmu, eh / _slideHEmu, Num(x.Attribute("rot"), 0) / 60000.0,
                (string?)x.Attribute("flipH") == "1", (string?)x.Attribute("flipV") == "1");
        }

        private string NewId(XElement node, SlideCtx ctx)
        {
            var id = DeckTemplates.NewObjectId();
            if ((string?)node.Descendants(P + "cNvPr").FirstOrDefault()?.Attribute("id") is { } sid) ctx.Ids[sid] = id;
            _objectCount++;
            return id;
        }

        private static string NameOf(XElement node, string fallback)
        {
            var name = ((string?)node.Descendants(P + "cNvPr").FirstOrDefault()?.Attribute("name") ?? "").Trim();
            if (name.StartsWith("!!")) name = name[2..]; // PowerPoint's "always Morph this" marker
            return name.Length == 0 ? fallback : name;
        }

        private static bool IsHidden(XElement node) => (string?)node.Descendants(P + "cNvPr").FirstOrDefault()?.Attribute("hidden") is "1" or "true";

        // ---------- Shapes and text ----------

        private void Shape(XElement sp, SlideCtx ctx, List<SlideObject> into, Map map)
        {
            var ph = sp.Element(P + "nvSpPr")?.Element(P + "nvPr")?.Element(P + "ph");
            // A placeholder with no type is a body ("content") placeholder.
            var phType = ph is null ? null : (string?)ph.Attribute("type") ?? "body";
            var phIdx = (string?)ph?.Attribute("idx");
            // Slide numbers, dates and footers on the master are not content.
            if (phType is "sldNum" or "dt" or "ftr") return;
            var layoutSp = ph is null ? null : Inherited(ctx.Tpl.LayoutTree, phType, phIdx);
            var masterSp = ph is null ? null : Inherited(ctx.Tpl.MasterTree, phType ?? (string?)layoutSp?.Descendants(P + "ph").FirstOrDefault()?.Attribute("type"), null);
            var spPr = sp.Element(P + "spPr") ?? new XElement(P + "spPr");
            var place = Place(spPr, layoutSp?.Element(P + "spPr")?.Element(A + "xfrm") is not null ? layoutSp.Element(P + "spPr") : masterSp?.Element(P + "spPr"), map);
            if (place is not { } pl) return;

            var txBody = sp.Element(P + "txBody");
            var text = Paragraphs(txBody, phType is null or "body" or "obj" && ph is not null && phType is not ("title" or "ctrTitle" or "subTitle"));
            var geom = (string?)spPr.Element(A + "prstGeom")?.Attribute("prst");
            if (spPr.Element(A + "custGeom") is not null) geom = "custom";
            var fill = FillOf(spPr, sp.Element(P + "style")?.Element(A + "fillRef"));
            var (stroke, strokeW) = LineOf(spPr.Element(A + "ln"), sp.Element(P + "style")?.Element(A + "lnRef"));
            if (ph is not null && spPr.Element(A + "solidFill") is null) fill = null; // placeholders have no box unless the slide gives one
            if (ph is not null && spPr.Element(A + "ln") is null) stroke = null;

            var shapeKind = geom switch
            {
                "ellipse" or "circle" => ShapeKind.Ellipse,
                "roundRect" or "snipRoundRect" or "round2SameRect" => ShapeKind.Rounded,
                "triangle" or "rtTriangle" => ShapeKind.Triangle,
                "diamond" => ShapeKind.Diamond,
                "rightArrow" or "leftArrow" or "notchedRightArrow" => ShapeKind.Arrow,
                "star5" or "star4" or "star6" or "star7" or "star8" => ShapeKind.Star,
                _ => ShapeKind.Rectangle,
            };
            if (geom is "line" or "straightConnector1") { Connector(sp, ctx, into, map); return; }
            if (geom == "custom" && fill is null && stroke is null && text.Length == 0) { Skip("freeform drawings"); return; }
            if (geom is not (null or "rect" or "ellipse" or "roundRect" or "triangle" or "rtTriangle" or "diamond" or "rightArrow" or "leftArrow" or "star5" or "custom"
                or "snipRoundRect" or "round2SameRect" or "notchedRightArrow" or "star4" or "star6" or "star7" or "star8" or "flowChartProcess" or "flowChartAlternateProcess"))
                Skip("shapes drawn as the nearest NEXORA shape");

            var style = RunStyle(sp, txBody, layoutSp, masterSp, phType, ctx);
            var isBox = fill is not null || stroke is not null || geom is not (null or "rect");
            var kind = isBox ? SlideObjectKind.Shape : SlideObjectKind.Text;
            if (!isBox && text.Length == 0) return; // an empty placeholder ("Click to add title")
            var rot = pl.Rot;
            var obj = new SlideObject(NewId(sp, ctx), kind, NameOf(sp, kind == SlideObjectKind.Text ? "text" : "shape"),
                pl.X, pl.Y, Math.Max(pl.W, 0.01), Math.Max(pl.H, 0.01), Rotation: rot, Hidden: IsHidden(sp),
                Text: text, Font: style.Font, FontSize: style.Size, Colour: style.Colour, Bold: style.Bold, Italic: style.Italic, Underline: style.Underline,
                Align: style.Align, VAlign: style.Anchor, LineHeight: style.LineHeight, AutoFit: style.AutoFit || kind == SlideObjectKind.Shape, Caps: style.Caps,
                Shape: shapeKind, Fill: fill, Stroke: stroke, StrokeWidth: strokeW,
                Corner: shapeKind == ShapeKind.Rounded ? Math.Min(pl.W * _deckW, pl.H * _deckH) * 0.16 : 0,
                Opacity: 1);
            if (shapeKind == ShapeKind.Arrow && geom == "leftArrow") obj = obj with { Rotation = (rot + 180) % 360 };
            into.Add(obj);
        }

        private sealed record Style(string Font, double Size, string Colour, bool Bold, bool Italic, bool Underline, string Align, string Anchor, double LineHeight, bool AutoFit, bool Caps);

        /// <summary>The look of a box's words: the first run, else the box's list style, the layout's, the master's.</summary>
        private Style RunStyle(XElement sp, XElement? txBody, XElement? layoutSp, XElement? masterSp, string? phType, SlideCtx ctx)
        {
            var masterStyle = phType switch
            {
                "title" or "ctrTitle" => ctx.Tpl.MasterTxStyles?.Element(P + "titleStyle"),
                null => ctx.Tpl.MasterTxStyles?.Element(P + "otherStyle"),
                _ => ctx.Tpl.MasterTxStyles?.Element(P + "bodyStyle"),
            };
            var firstP = txBody?.Elements(A + "p").FirstOrDefault(p => p.Elements(A + "r").Any()) ?? txBody?.Elements(A + "p").FirstOrDefault();
            var lvl = (int)Num(firstP?.Element(A + "pPr")?.Attribute("lvl"), 0) + 1;
            var chain = new List<XElement?>
            {
                firstP?.Elements(A + "r").FirstOrDefault()?.Element(A + "rPr"),
                firstP?.Element(A + "pPr")?.Element(A + "defRPr"),
                firstP?.Element(A + "endParaRPr"),
                txBody?.Element(A + "lstStyle")?.Element(A + $"lvl{lvl}pPr")?.Element(A + "defRPr"),
                layoutSp?.Element(P + "txBody")?.Element(A + "lstStyle")?.Element(A + $"lvl{lvl}pPr")?.Element(A + "defRPr"),
                masterSp?.Element(P + "txBody")?.Element(A + "lstStyle")?.Element(A + $"lvl{lvl}pPr")?.Element(A + "defRPr"),
                masterStyle?.Element(A + $"lvl{lvl}pPr")?.Element(A + "defRPr"),
            };
            var pChain = new List<XElement?>
            {
                firstP?.Element(A + "pPr"),
                txBody?.Element(A + "lstStyle")?.Element(A + $"lvl{lvl}pPr"),
                layoutSp?.Element(P + "txBody")?.Element(A + "lstStyle")?.Element(A + $"lvl{lvl}pPr"),
                masterSp?.Element(P + "txBody")?.Element(A + "lstStyle")?.Element(A + $"lvl{lvl}pPr"),
                masterStyle?.Element(A + $"lvl{lvl}pPr"),
            };
            string? Attr(string name) => chain.Select(e => (string?)e?.Attribute(name)).FirstOrDefault(v => v is not null);
            var bodyPr = new[] { txBody?.Element(A + "bodyPr"), layoutSp?.Element(P + "txBody")?.Element(A + "bodyPr"), masterSp?.Element(P + "txBody")?.Element(A + "bodyPr") };

            var size = Num(Attr("sz"), phType is "title" or "ctrTitle" ? 4400 : phType is null ? 1800 : 2800) / 100.0;
            var auto = bodyPr.Select(b => b?.Element(A + "normAutofit")).FirstOrDefault(n => n is not null);
            if (auto is not null) size *= Num(auto.Attribute("fontScale"), 100000) / 100000.0;
            var face = chain.Select(e => (string?)e?.Element(A + "latin")?.Attribute("typeface")).FirstOrDefault(v => v is not null)
                ?? (phType is "title" or "ctrTitle" ? "+mj-lt" : "+mn-lt");
            face = face switch { "+mj-lt" => _major, "+mn-lt" => _minor, _ => face };
            var colourEl = chain.Select(e => e?.Element(A + "solidFill")).FirstOrDefault(v => v is not null)?.Elements().FirstOrDefault();
            var colour = ColourOf(colourEl, null) ?? (sp.Element(P + "style")?.Element(A + "fontRef") is { } fr ? ColourOf(fr.Elements().FirstOrDefault(), null) : null) ?? Scheme("tx1") ?? "#000000";
            var algn = pChain.Select(e => (string?)e?.Attribute("algn")).FirstOrDefault(v => v is not null);
            var anchor = bodyPr.Select(b => (string?)b?.Attribute("anchor")).FirstOrDefault(v => v is not null);
            var spc = pChain.Select(e => e?.Element(A + "lnSpc")?.Element(A + "spcPct")?.Attribute("val")).FirstOrDefault(v => v is not null);
            return new Style(face, size * _unitsPerPt, colour, Attr("b") is "1" or "true", Attr("i") is "1" or "true", Attr("u") is { } u && u != "none",
                algn switch { "ctr" => "center", "r" => "right", "just" or "dist" => "justify", _ => "left" },
                anchor switch { "ctr" => "middle", "b" => "bottom", _ => phType is "ctrTitle" or "title" && anchor is null ? "middle" : "top" },
                spc is null ? 1.0 : Num(spc, 100000) / 100000.0 * 1.0, auto is not null || bodyPr.Any(b => b?.Element(A + "spAutoFit") is not null) , Attr("cap") == "all");
        }

        /// <summary>The words of a text body, a line per paragraph; body placeholders keep their bullets as "•".</summary>
        private static string Paragraphs(XElement? txBody, bool bullets = false)
        {
            if (txBody is null) return "";
            var lines = new List<string>();
            foreach (var p in txBody.Elements(A + "p"))
            {
                var sb = new System.Text.StringBuilder();
                foreach (var r in p.Elements())
                {
                    if (r.Name == A + "r" || r.Name == A + "fld") sb.Append((string?)r.Element(A + "t") ?? "");
                    else if (r.Name == A + "br") sb.Append('\n');
                }
                var line = sb.ToString();
                var pPr = p.Element(A + "pPr");
                var bu = pPr?.Element(A + "buChar") is { } ch ? (string?)ch.Attribute("char") ?? "•" : pPr?.Element(A + "buAutoNum") is not null ? "•" : null;
                if (pPr?.Element(A + "buNone") is not null) bu = null;
                else if (bu is null && bullets) bu = "•";
                var lvl = (int)Num(pPr?.Attribute("lvl"), 0);
                if (bu is not null && line.Trim().Length > 0) line = new string(' ', lvl * 4) + (bu is "§" or "Ø" or "ü" or "q" or "v" ? "•" : bu) + "  " + line;
                lines.Add(line);
            }
            while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
            return string.Join("\n", lines);
        }

        private string? FillOf(XElement spPr, XElement? styleRef)
        {
            if (spPr.Element(A + "noFill") is not null) return null;
            if (spPr.Element(A + "solidFill") is { } sf) return ColourOf(sf.Elements().FirstOrDefault(), null);
            if (spPr.Element(A + "gradFill") is { } gf) return ColourOf(gf.Descendants(A + "gs").FirstOrDefault()?.Elements().FirstOrDefault(), null);
            if (spPr.Element(A + "blipFill") is not null) { Skip("picture fills in shapes"); return null; }
            if (styleRef is not null && Num(styleRef.Attribute("idx"), 0) > 0) return ColourOf(styleRef.Elements().FirstOrDefault(), null);
            return null;
        }

        private (string? Colour, double Width) LineOf(XElement? ln, XElement? styleRef)
        {
            var width = Num(ln?.Attribute("w"), 9525) / Emu * _unitsPerPt;
            if (ln?.Element(A + "noFill") is not null) return (null, 0);
            if (ln?.Element(A + "solidFill") is { } sf) return (ColourOf(sf.Elements().FirstOrDefault(), null), width);
            if (ln is null && styleRef is not null && Num(styleRef.Attribute("idx"), 0) > 0) return (ColourOf(styleRef.Elements().FirstOrDefault(), null), width);
            return (null, 0);
        }

        // ---------- Lines ----------

        private void Connector(XElement node, SlideCtx ctx, List<SlideObject> into, Map map)
        {
            var spPr = node.Element(P + "spPr");
            if (spPr is null || Place(spPr, null, map) is not { } pl) return;
            var ln = spPr.Element(A + "ln");
            var (colour, w) = LineOf(ln, node.Element(P + "style")?.Element(A + "lnRef"));
            var arrowEnd = ln?.Element(A + "tailEnd") is { } te && (string?)te.Attribute("type") is { } tt && tt != "none";
            var arrowStart = ln?.Element(A + "headEnd") is { } he && (string?)he.Attribute("type") is { } ht && ht != "none";
            // NEXORA lines run from the top-left of their box; a flipped line runs the other way, so turn it.
            double x = pl.X, y = pl.Y, wdt = pl.W, hgt = pl.H, rot = pl.Rot;
            if (pl.FlipH != pl.FlipV)
            {
                // Corner-to-corner the other diagonal: draw it as a level line turned to the same angle.
                var lenX = wdt * _deckW;
                var lenY = hgt * _deckH;
                var len = Math.Sqrt(lenX * lenX + lenY * lenY);
                var angle = Math.Atan2(-lenY, lenX) * 180 / Math.PI;
                var cx = x + wdt / 2;
                var cy = y + hgt / 2;
                wdt = len / _deckW;
                hgt = 0;
                x = cx - wdt / 2;
                y = cy;
                rot += angle;
            }
            if (pl.FlipH && pl.FlipV) rot += 180;
            into.Add(new SlideObject(NewId(node, ctx), SlideObjectKind.Line, NameOf(node, "line"), x, y, Math.Max(wdt, 0.01), Math.Max(hgt, 0), Rotation: (rot % 360 + 360) % 360,
                Hidden: IsHidden(node), Stroke: colour ?? Scheme("tx1") ?? "#000000", StrokeWidth: Math.Max(1, w), ArrowEnd: arrowEnd || arrowStart));
            if (arrowStart && !arrowEnd) into[^1] = into[^1] with { Rotation = (into[^1].Rotation + 180) % 360 };
        }

        // ---------- Pictures and video ----------

        private void Picture(XElement pic, SlideCtx ctx, List<SlideObject> into, Map map)
        {
            var spPr = pic.Element(P + "spPr");
            var ph = pic.Descendants(P + "ph").FirstOrDefault();
            var inherited = ph is null ? null : Inherited(ctx.Tpl.LayoutTree, (string?)ph.Attribute("type"), (string?)ph.Attribute("idx"))?.Element(P + "spPr");
            if (spPr is null || Place(spPr, inherited, map) is not { } pl) return;
            var nvPr = pic.Element(P + "nvPicPr")?.Element(P + "nvPr");
            var videoRel = (string?)nvPr?.Element(A + "videoFile")?.Attribute(R + "link")
                ?? (string?)nvPr?.Descendants().FirstOrDefault(e => e.Name.LocalName == "media")?.Attribute(R + "embed");
            var blipId = (string?)pic.Element(P + "blipFill")?.Element(A + "blip")?.Attribute(R + "embed");
            string? poster = blipId is not null && ctx.Rels.TryGetValue(blipId, out var b) && !b.External ? MediaFile(b.Target) : null;
            var name = NameOf(pic, "picture");
            if (videoRel is not null && ctx.Rels.TryGetValue(videoRel, out var v))
            {
                if (v.External) { Skip("videos linked from the internet or another folder"); }
                else if (MediaFile(v.Target) is { } video)
                {
                    // The video's still: its own name with .jpg, as the media bin keeps them.
                    if (poster is not null && _media.FirstOrDefault(m => m.Name == poster) is { } pm)
                        _media.Add(new PptxMedia(Path.ChangeExtension(video, ".jpg"), pm.Bytes));
                    into.Add(new SlideObject(NewId(pic, ctx), SlideObjectKind.Video, name, pl.X, pl.Y, pl.W, pl.H, Rotation: pl.Rot, Hidden: IsHidden(pic), File: video, Fit: PictureFit.Whole));
                    return;
                }
            }
            if (poster is null) { Skip("pictures that could not be read"); return; }
            var crop = pic.Element(P + "blipFill")?.Element(A + "srcRect");
            into.Add(new SlideObject(NewId(pic, ctx), SlideObjectKind.Picture, name, pl.X, pl.Y, pl.W, pl.H, Rotation: pl.Rot, Hidden: IsHidden(pic),
                File: poster, Fit: crop is null ? PictureFit.Stretch : PictureFit.Fill, Corner: (string?)spPr.Element(A + "prstGeom")?.Attribute("prst") == "roundRect" ? 24 : 0));
        }

        // ---------- Tables and the rest ----------

        private void Frame(XElement frame, SlideCtx ctx, List<SlideObject> into, Map map)
        {
            var data = frame.Descendants(A + "graphicData").FirstOrDefault();
            var uri = (string?)data?.Attribute("uri") ?? "";
            var xfrm = frame.Element(P + "xfrm");
            var (ex, ey, ew, eh) = map(Xfrm(xfrm).X, Xfrm(xfrm).Y, Xfrm(xfrm).W, Xfrm(xfrm).H);
            if (data?.Element(A + "tbl") is { } tbl)
            {
                var rows = tbl.Elements(A + "tr").Select(tr => (IReadOnlyList<string>)tr.Elements(A + "tc").Select(tc => Paragraphs(tc.Element(A + "txBody")).Replace('\n', ' ')).ToList()).ToList();
                var firstRun = tbl.Descendants(A + "rPr").FirstOrDefault(r => r.Attribute("sz") is not null);
                var size = Num(firstRun?.Attribute("sz"), 1800) / 100.0 * _unitsPerPt;
                var headFill = tbl.Elements(A + "tr").FirstOrDefault()?.Elements(A + "tc").FirstOrDefault()?.Element(A + "tcPr")?.Element(A + "solidFill");
                var colour = ColourOf(tbl.Elements(A + "tr").Skip(1).FirstOrDefault()?.Descendants(A + "solidFill").FirstOrDefault(f => f.Parent?.Name == A + "rPr")?.Elements().FirstOrDefault(), null);
                into.Add(new SlideObject(NewId(frame, ctx), SlideObjectKind.Table, NameOf(frame, "table"), ex / _slideWEmu, ey / _slideHEmu, ew / _slideWEmu, eh / _slideHEmu,
                    Rows: rows, FontSize: size, Colour: colour ?? Scheme("tx1") ?? "#000000", Fill: ColourOf(headFill?.Elements().FirstOrDefault(), null) ?? Scheme("accent1"), Font: _minor));
                return;
            }
            if (data?.Element(P + "oleObj") is not null || data?.Descendants().Any(e => e.Name.LocalName == "oleObj") == true)
            {
                // An embedded object keeps a picture of itself: use it.
                var blip = frame.Descendants(A + "blip").FirstOrDefault() ?? frame.Descendants().FirstOrDefault(e => e.Name.LocalName == "blip");
                if ((string?)blip?.Attribute(R + "embed") is { } rid && ctx.Rels.TryGetValue(rid, out var rel) && MediaFile(rel.Target) is { } file)
                {
                    into.Add(new SlideObject(NewId(frame, ctx), SlideObjectKind.Picture, NameOf(frame, "object"), ex / _slideWEmu, ey / _slideHEmu, ew / _slideWEmu, eh / _slideHEmu, File: file, Fit: PictureFit.Stretch));
                    return;
                }
            }
            Skip(uri.Contains("chart") ? "charts" : uri.Contains("diagram") ? "SmartArt diagrams" : "embedded objects");
        }

        // ---------- Colours ----------

        private string? Scheme(string name)
        {
            var mapped = _clrMap.TryGetValue(name, out var m) ? m : name switch { "tx1" => "dk1", "bg1" => "lt1", "tx2" => "dk2", "bg2" => "lt2", _ => name };
            return _scheme.TryGetValue(mapped, out var hex) ? hex : _scheme.TryGetValue(name, out var h2) ? h2 : null;
        }

        /// <summary>A DrawingML colour ("srgbClr", "schemeClr", "sysClr", "prstClr") with its tints and shades, as "#RRGGBB" or "#AARRGGBB".</summary>
        private string? ColourOf(XElement? c, string? fallback)
        {
            if (c is null) return fallback;
            string? hex = c.Name.LocalName switch
            {
                "srgbClr" => "#" + ((string?)c.Attribute("val") ?? "000000"),
                "sysClr" => "#" + ((string?)c.Attribute("lastClr") ?? ((string?)c.Attribute("val") == "window" ? "FFFFFF" : "000000")),
                "schemeClr" => (string?)c.Attribute("val") is { } v ? Scheme(v == "phClr" ? "accent1" : v) : null,
                "prstClr" => (string?)c.Attribute("val") switch { "white" => "#FFFFFF", "black" => "#000000", "red" => "#FF0000", "blue" => "#0000FF", "green" => "#008000", "yellow" => "#FFFF00", "gray" => "#808080", _ => "#000000" },
                "scrgbClr" => $"#{(int)(Num(c.Attribute("r"), 0) / 100000 * 255):X2}{(int)(Num(c.Attribute("g"), 0) / 100000 * 255):X2}{(int)(Num(c.Attribute("b"), 0) / 100000 * 255):X2}",
                _ => null,
            };
            if (hex is null || hex.Length != 7) return fallback;
            int r = Convert.ToInt32(hex[1..3], 16), g = Convert.ToInt32(hex[3..5], 16), b = Convert.ToInt32(hex[5..7], 16);
            var alpha = 255;
            foreach (var mod in c.Elements())
            {
                var val = Num(mod.Attribute("val"), 100000) / 100000.0;
                switch (mod.Name.LocalName)
                {
                    case "lumMod" or "lumOff":
                    {
                        var (h, s, l) = Hsl(r, g, b);
                        l = mod.Name.LocalName == "lumMod" ? l * val : l + val;
                        (r, g, b) = Rgb(h, s, Math.Clamp(l, 0, 1));
                        break;
                    }
                    case "tint":
                        (r, g, b) = ((int)(r + (255 - r) * (1 - val)), (int)(g + (255 - g) * (1 - val)), (int)(b + (255 - b) * (1 - val)));
                        break;
                    case "shade":
                        (r, g, b) = ((int)(r * val), (int)(g * val), (int)(b * val));
                        break;
                    case "alpha":
                        alpha = (int)Math.Round(255 * Math.Clamp(val, 0, 1));
                        break;
                }
            }
            return alpha < 255 ? $"#{alpha:X2}{r:X2}{g:X2}{b:X2}" : $"#{r:X2}{g:X2}{b:X2}";
        }

        private static (double H, double S, double L) Hsl(int r, int g, int b)
        {
            double rf = r / 255.0, gf = g / 255.0, bf = b / 255.0;
            var max = Math.Max(rf, Math.Max(gf, bf));
            var min = Math.Min(rf, Math.Min(gf, bf));
            var l = (max + min) / 2;
            if (max - min < 1e-9) return (0, 0, l);
            var d = max - min;
            var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            var h = max == rf ? (gf - bf) / d + (gf < bf ? 6 : 0) : max == gf ? (bf - rf) / d + 2 : (rf - gf) / d + 4;
            return (h / 6, s, l);
        }

        private static (int, int, int) Rgb(double h, double s, double l)
        {
            if (s < 1e-9) { var v = (int)Math.Round(l * 255); return (v, v, v); }
            double Hue(double p, double q, double t)
            {
                if (t < 0) t += 1;
                if (t > 1) t -= 1;
                if (t < 1.0 / 6) return p + (q - p) * 6 * t;
                if (t < 0.5) return q;
                if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
                return p;
            }
            var q2 = l < 0.5 ? l * (1 + s) : l + s - l * s;
            var p2 = 2 * l - q2;
            return ((int)Math.Round(Hue(p2, q2, h + 1.0 / 3) * 255), (int)Math.Round(Hue(p2, q2, h) * 255), (int)Math.Round(Hue(p2, q2, h - 1.0 / 3) * 255));
        }

        // ---------- Transitions ----------

        private static SlideTransition? ReadTransition(XElement sld)
        {
            var all = sld.Descendants(P + "transition").ToList();
            if (all.Count == 0) return null;
            // Morph sits in the "Choice" of an AlternateContent, with a fade as the fallback.
            var t = all.FirstOrDefault(x => x.Elements().Any(e => e.Name.LocalName == "morph")) ?? all[0];
            var dur = (int?)Num(t.Attribute(P14 + "dur"), -1) is var d and >= 0 ? d!.Value
                : (string?)t.Attribute("spd") switch { "slow" => 1000, "fast" => 500, _ => 750 };
            var effect = t.Elements().FirstOrDefault(e => e.Name.LocalName is not ("sndAc" or "extLst"));
            if (effect is null) return new SlideTransition(SlideTransitionKind.Cut, 0);
            var dir = (string?)effect.Attribute("dir");
            var from = dir switch { "l" => MotionDirection.Right, "r" => MotionDirection.Left, "u" => MotionDirection.Down, "d" => MotionDirection.Up, _ => MotionDirection.Right };
            return (effect.Name.LocalName switch
            {
                "morph" => new SlideTransition(SlideTransitionKind.Morph, dur),
                "fade" when (string?)effect.Attribute("thruBlk") == "1" => new SlideTransition(SlideTransitionKind.Fade, dur),
                "fade" or "dissolve" => new SlideTransition(SlideTransitionKind.Fade, dur),
                "push" or "cover" or "pull" or "reveal" or "pan" => new SlideTransition(SlideTransitionKind.Push, dur, from),
                "wipe" or "split" or "wedge" or "wheel" or "randomBar" or "blinds" or "strips" or "circle" or "diamond" or "plus" => new SlideTransition(SlideTransitionKind.Wipe, dur, dir is null ? MotionDirection.Left : from),
                "zoom" or "newsflash" or "vortex" or "flythrough" or "warp" or "conveyor" or "prism" => new SlideTransition(SlideTransitionKind.Zoom, dur),
                "cut" => new SlideTransition(SlideTransitionKind.Cut, 0),
                _ => new SlideTransition(SlideTransitionKind.Fade, dur),
            }).Clamped();
        }

        // ---------- Animations ----------

        private List<SlideBuild>? ReadBuilds(XElement sld, SlideCtx ctx)
        {
            var main = sld.Element(P + "timing")?.Descendants(P + "cTn").FirstOrDefault(c => (string?)c.Attribute("nodeType") == "mainSeq");
            if (main is null) return null;
            var list = new List<SlideBuild>();
            var dropped = 0;
            foreach (var eff in main.Descendants(P + "cTn").Where(c => c.Attribute("presetClass") is not null))
            {
                var cls = (string?)eff.Attribute("presetClass");
                var preset = (int)Num(eff.Attribute("presetID"), 0);
                var sub = (int)Num(eff.Attribute("presetSubtype"), 0);
                var spid = (string?)eff.Descendants(P + "spTgt").FirstOrDefault()?.Attribute("spid");
                if (spid is null || !ctx.Ids.TryGetValue(spid, out var objectId)) { dropped++; continue; }
                var start = (string?)eff.Attribute("nodeType") switch { "withEffect" => BuildStart.WithPrevious, "afterEffect" => BuildStart.AfterPrevious, _ => BuildStart.OnClick };
                var durs = eff.Descendants(P + "cTn").Select(c => (string?)c.Attribute("dur")).Where(v => v is not null && v != "indefinite").Select(v => Num(v, 0)).ToList();
                var ms = (int)Math.Clamp(durs.Count == 0 ? 500 : durs.Max(), 50, 20000);
                var delay = (int)Num(eff.Element(P + "stCondLst")?.Element(P + "cond")?.Attribute("delay"), 0);
                var from = sub switch { 1 => MotionDirection.Up, 2 => MotionDirection.Right, 4 => MotionDirection.Down, 8 => MotionDirection.Left, _ => MotionDirection.Down };
                SlideBuild b;
                switch (cls)
                {
                    case "entr":
                        b = new SlideBuild(objectId, BuildType.Entrance, preset switch
                        {
                            2 or 3 or 12 => BuildEffect.FlyIn,
                            22 or 16 or 18 => BuildEffect.WipeIn,
                            23 or 53 or 21 or 31 => BuildEffect.ZoomIn,
                            42 or 47 or 37 or 41 => BuildEffect.Rise,
                            1 when eff.Descendants(P + "iterate").Any() => BuildEffect.TypeOn,
                            _ => BuildEffect.Fade,
                        }, start, delay, preset == 1 ? 50 : ms, from);
                        if (preset == 22 && sub != 0) b = b with { Direction = sub switch { 1 => MotionDirection.Up, 2 => MotionDirection.Right, 4 => MotionDirection.Down, _ => MotionDirection.Left } };
                        if (eff.Descendants(P + "iterate").Any() && b.Effect == BuildEffect.Fade) b = b with { Effect = BuildEffect.TypeOn, Ms = Math.Max(ms, 800) };
                        break;
                    case "exit":
                        b = new SlideBuild(objectId, BuildType.Exit, preset switch
                        {
                            2 or 3 or 12 => BuildEffect.FlyOut,
                            22 or 16 or 18 => BuildEffect.WipeOut,
                            23 or 53 or 21 or 31 => BuildEffect.ZoomOut,
                            42 or 47 or 37 or 41 => BuildEffect.Sink,
                            _ => BuildEffect.FadeOut,
                        }, start, delay, preset == 1 ? 50 : ms, from);
                        break;
                    case "emph":
                        b = new SlideBuild(objectId, BuildType.Emphasis, preset switch
                        {
                            6 => BuildEffect.Grow,
                            8 => BuildEffect.Spin,
                            32 or 34 or 14 => BuildEffect.Shake,
                            _ => BuildEffect.Pulse,
                        }, start, delay, ms);
                        break;
                    case "path":
                        var path = (string?)eff.Descendants(P + "animMotion").FirstOrDefault()?.Attribute("path");
                        b = new SlideBuild(objectId, BuildType.Path, BuildEffect.Travel, start, delay, ms, Path: ParsePath(path));
                        break;
                    default:
                        dropped++;
                        continue;
                }
                list.Add(b.Clamped());
            }
            if (dropped > 0) Skip("animations NEXORA could not follow");
            return list.Count == 0 ? null : list;
        }

        /// <summary>"M 0 0 L 0.25 0.1 C ... E": fractions of the slide; curves are followed through their points.</summary>
        public static IReadOnlyList<PathPoint> ParsePath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return SlideMotion.LinePath(0.2, 0);
            var tokens = path.Replace(",", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var pts = new List<PathPoint>();
            var nums = new List<double>();
            void Flush()
            {
                for (var i = 0; i + 1 < nums.Count; i += 2) pts.Add(new PathPoint(nums[i], nums[i + 1]));
                nums.Clear();
            }
            foreach (var t in tokens)
            {
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) nums.Add(v);
                else Flush();
            }
            Flush();
            if (pts.Count < 2) return SlideMotion.LinePath(0.2, 0);
            var o = pts[0];
            return pts.Take(64).Select(p => new PathPoint(p.X - o.X, p.Y - o.Y)).ToList();
        }

        private static double Num(XAttribute? a, double fallback) => Num((string?)a, fallback);

        private static double Num(string? s, double fallback) =>
            s is not null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : fallback;
    }
}
