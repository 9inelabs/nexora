using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Nexora.Core.Model;

namespace Nexora.Core.Slides;

/// <summary>A picture for the .pptx: its bytes, file type ("png", "jpeg") and size in pixels.</summary>
public sealed record PptxPicture(byte[] Bytes, string Ext, int Width, int Height);

/// <summary>
/// Writes a deck as a PowerPoint file that opens and edits in PowerPoint, Keynote, Google Slides and LibreOffice:
/// real text boxes, shapes, lines, pictures, tables and notes, with the transitions and animations PowerPoint has.
/// Things PowerPoint has no match for become the nearest thing and are listed (a live clock becomes its time, a QR
/// code a picture, a video its still).
/// </summary>
public static class PptxWriter
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly XNamespace P14 = "http://schemas.microsoft.com/office/powerpoint/2010/main";
    private static readonly XNamespace P159 = "http://schemas.microsoft.com/office/powerpoint/2015/09/main";
    private const string RelBase = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";

    /// <param name="media">The bytes of a media-bin file (pictures, backgrounds, video stills), or null when this PC does not have it.</param>
    /// <param name="render">A picture of an object PowerPoint cannot draw itself (QR codes), or null.</param>
    /// <returns>What was changed on the way out, for the operator.</returns>
    public static IReadOnlyList<string> Write(Deck deck, Stream output, Func<string, PptxPicture?> media, Func<SlideObject, PptxPicture?> render, DateTime? now = null)
        => new Writer(deck, media, render, now ?? DateTime.Now).Write(output);

    private sealed class Writer(Deck deck, Func<string, PptxPicture?> media, Func<SlideObject, PptxPicture?> render, DateTime now)
    {
        private readonly Dictionary<string, int> _notes = new();
        private readonly Dictionary<string, (string Part, PptxPicture Pic)> _pictures = new();
        private int _picCount;
        private double _emu; // EMU per slide unit
        private long _cx, _cy;

        private void Note(string what) => _notes[what] = _notes.GetValueOrDefault(what) + 1;

        private long E(double units) => (long)Math.Round(units * _emu);

        public IReadOnlyList<string> Write(Stream output)
        {
            var d = deck.Clamped();
            _emu = 6858000.0 / Math.Min(d.Width, d.Height);
            _cx = E(d.Width);
            _cy = E(d.Height);
            using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
            var types = new XElement(Ct + "Types",
                Default("rels", "application/vnd.openxmlformats-package.relationships+xml"),
                Default("xml", "application/xml"),
                Default("png", "image/png"), Default("jpeg", "image/jpeg"), Default("jpg", "image/jpeg"), Default("gif", "image/gif"), Default("webp", "image/webp"), Default("bmp", "image/bmp"),
                Over("/ppt/presentation.xml", "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml"),
                Over("/ppt/slideMasters/slideMaster1.xml", "application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml"),
                Over("/ppt/slideLayouts/slideLayout1.xml", "application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml"),
                Over("/ppt/notesMasters/notesMaster1.xml", "application/vnd.openxmlformats-officedocument.presentationml.notesMaster+xml"),
                Over("/ppt/theme/theme1.xml", "application/vnd.openxmlformats-officedocument.theme+xml"),
                Over("/ppt/theme/theme2.xml", "application/vnd.openxmlformats-officedocument.theme+xml"),
                Over("/ppt/presProps.xml", "application/vnd.openxmlformats-officedocument.presentationml.presProps+xml"),
                Over("/ppt/viewProps.xml", "application/vnd.openxmlformats-officedocument.presentationml.viewProps+xml"),
                Over("/ppt/tableStyles.xml", "application/vnd.openxmlformats-officedocument.presentationml.tableStyles+xml"),
                Over("/docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml"),
                Over("/docProps/app.xml", "application/vnd.openxmlformats-officedocument.extended-properties+xml"));

            Put(zip, "_rels/.rels", Rels(
                ("rId1", "officeDocument", "ppt/presentation.xml"),
                ("rId2", "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties", "docProps/core.xml"),
                ("rId3", "extended-properties", "docProps/app.xml")));
            XNamespace cp = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
            XNamespace dc = "http://purl.org/dc/elements/1.1/";
            XNamespace dcterms = "http://purl.org/dc/terms/";
            XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
            Put(zip, "docProps/core.xml", new XElement(cp + "coreProperties",
                new XAttribute(XNamespace.Xmlns + "cp", cp), new XAttribute(XNamespace.Xmlns + "dc", dc), new XAttribute(XNamespace.Xmlns + "dcterms", dcterms), new XAttribute(XNamespace.Xmlns + "xsi", xsi),
                new XElement(dc + "title", d.Title), new XElement(dc + "creator", "NEXORA"),
                new XElement(dcterms + "created", new XAttribute(xsi + "type", "dcterms:W3CDTF"), DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"))));
            XNamespace ep = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
            Put(zip, "docProps/app.xml", new XElement(ep + "Properties", new XElement(ep + "Application", "NEXORA"), new XElement(ep + "Slides", d.Slides.Count)));

            var theme = d.Look;
            Put(zip, "ppt/theme/theme1.xml", Theme(theme));
            Put(zip, "ppt/theme/theme2.xml", Theme(theme));
            Put(zip, "ppt/presProps.xml", new XElement(P + "presentationPr", Ns()));
            Put(zip, "ppt/viewProps.xml", new XElement(P + "viewPr", Ns()));
            Put(zip, "ppt/tableStyles.xml", new XElement(A + "tblStyleLst", new XAttribute(XNamespace.Xmlns + "a", A), new XAttribute("def", "{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}")));

            // Master, one blank layout, the notes master.
            var clrMap = new XElement(P + "clrMap", new XAttribute("bg1", "lt1"), new XAttribute("tx1", "dk1"), new XAttribute("bg2", "lt2"), new XAttribute("tx2", "dk2"),
                new XAttribute("accent1", "accent1"), new XAttribute("accent2", "accent2"), new XAttribute("accent3", "accent3"), new XAttribute("accent4", "accent4"),
                new XAttribute("accent5", "accent5"), new XAttribute("accent6", "accent6"), new XAttribute("hlink", "hlink"), new XAttribute("folHlink", "folHlink"));
            Put(zip, "ppt/slideMasters/slideMaster1.xml", new XElement(P + "sldMaster", Ns(),
                new XElement(P + "cSld", new XElement(P + "bg", new XElement(P + "bgPr", Solid(theme.Background), new XElement(A + "effectLst"))), EmptyTree()),
                clrMap,
                new XElement(P + "sldLayoutIdLst", new XElement(P + "sldLayoutId", new XAttribute("id", "2147483649"), new XAttribute(R + "id", "rId1"))),
                new XElement(P + "txStyles",
                    TextStyle("titleStyle", theme.TitleFont, 44), TextStyle("bodyStyle", theme.BodyFont, 28), TextStyle("otherStyle", theme.BodyFont, 18))));
            Put(zip, "ppt/slideMasters/_rels/slideMaster1.xml.rels", Rels(("rId1", "slideLayout", "../slideLayouts/slideLayout1.xml"), ("rId2", "theme", "../theme/theme1.xml")));
            Put(zip, "ppt/slideLayouts/slideLayout1.xml", new XElement(P + "sldLayout", Ns(), new XAttribute("type", "blank"), new XAttribute("preserve", "1"),
                new XElement(P + "cSld", new XAttribute("name", "Blank"), EmptyTree()),
                new XElement(P + "clrMapOvr", new XElement(A + "masterClrMapping"))));
            Put(zip, "ppt/slideLayouts/_rels/slideLayout1.xml.rels", Rels(("rId1", "slideMaster", "../slideMasters/slideMaster1.xml")));
            Put(zip, "ppt/notesMasters/notesMaster1.xml", new XElement(P + "notesMaster", Ns(),
                new XElement(P + "cSld", EmptyTree()), new XElement(clrMap)));
            Put(zip, "ppt/notesMasters/_rels/notesMaster1.xml.rels", Rels(("rId1", "theme", "../theme/theme2.xml")));

            // Slides.
            var presRels = new List<(string, string, string)> { ("rId1", "slideMaster", "slideMasters/slideMaster1.xml"), ("rId2", "notesMaster", "notesMasters/notesMaster1.xml"),
                ("rId3", "presProps", "presProps.xml"), ("rId4", "viewProps", "viewProps.xml"), ("rId5", "theme", "theme/theme1.xml"), ("rId6", "tableStyles", "tableStyles.xml") };
            var sldIds = new XElement(P + "sldIdLst");
            var sections = new List<(string Name, List<uint> Ids)>();
            for (var i = 0; i < d.Slides.Count; i++)
            {
                var n = i + 1;
                var slide = d.Slides[i];
                var prev = i > 0 ? d.Slides[i - 1] : null;
                var next = i + 1 < d.Slides.Count ? d.Slides[i + 1] : null;
                var (xml, rels) = Slide(slide, prev, next, theme);
                Put(zip, $"ppt/slides/slide{n}.xml", xml);
                rels.Insert(0, ("rId1", "slideLayout", "../slideLayouts/slideLayout1.xml"));
                rels.Add(($"rId{rels.Count + 1}", "notesSlide", $"../notesSlides/notesSlide{n}.xml"));
                Put(zip, $"ppt/slides/_rels/slide{n}.xml.rels", Rels(rels.ToArray()));
                Put(zip, $"ppt/notesSlides/notesSlide{n}.xml", Notes(slide.Notes));
                Put(zip, $"ppt/notesSlides/_rels/notesSlide{n}.xml.rels", Rels(("rId1", "notesMaster", "../notesMasters/notesMaster1.xml"), ("rId2", "slide", $"../slides/slide{n}.xml")));
                types.Add(Over($"/ppt/slides/slide{n}.xml", "application/vnd.openxmlformats-officedocument.presentationml.slide+xml"));
                types.Add(Over($"/ppt/notesSlides/notesSlide{n}.xml", "application/vnd.openxmlformats-officedocument.presentationml.notesSlide+xml"));
                var rid = $"rId{presRels.Count + 1}";
                presRels.Add((rid, "slide", $"slides/slide{n}.xml"));
                var id = (uint)(255 + n);
                sldIds.Add(new XElement(P + "sldId", new XAttribute("id", id), new XAttribute(R + "id", rid)));
                if (slide.Section.Trim().Length > 0 || sections.Count == 0) sections.Add((slide.Section.Trim().Length > 0 ? slide.Section.Trim() : "Default Section", []));
                sections[^1].Ids.Add(id);
            }
            foreach (var (part, pic) in _pictures.Values)
                if (!types.Elements(Ct + "Default").Any(e => (string?)e.Attribute("Extension") == pic.Ext)) types.Add(Default(pic.Ext, "image/" + pic.Ext));

            var presentation = new XElement(P + "presentation", Ns(), new XAttribute("saveSubsetFonts", "1"),
                new XElement(P + "sldMasterIdLst", new XElement(P + "sldMasterId", new XAttribute("id", "2147483648"), new XAttribute(R + "id", "rId1"))),
                new XElement(P + "notesMasterIdLst", new XElement(P + "notesMasterId", new XAttribute(R + "id", "rId2"))),
                sldIds,
                new XElement(P + "sldSz", new XAttribute("cx", _cx), new XAttribute("cy", _cy)),
                new XElement(P + "notesSz", new XAttribute("cx", 6858000), new XAttribute("cy", 9144000)));
            if (sections.Count > 1 || sections[0].Name != "Default Section")
            {
                XNamespace p14 = P14;
                presentation.Add(new XElement(P + "extLst", new XElement(P + "ext", new XAttribute("uri", "{521415D9-36F7-43E2-AB2F-B90AF26B5E84}"),
                    new XElement(p14 + "sectionLst", new XAttribute(XNamespace.Xmlns + "p14", p14),
                        sections.Select(s => new XElement(p14 + "section", new XAttribute("name", s.Name), new XAttribute("id", "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}"),
                            new XElement(p14 + "sldIdLst", s.Ids.Select(x => new XElement(p14 + "sldId", new XAttribute("id", x))))))))));
            }
            Put(zip, "ppt/presentation.xml", presentation);
            Put(zip, "ppt/_rels/presentation.xml.rels", Rels(presRels.ToArray()));
            foreach (var (part, pic) in _pictures.Values) PutBytes(zip, part, pic.Bytes);
            Put(zip, "[Content_Types].xml", types);
            return _notes.Select(kv => $"{kv.Value} × {kv.Key}").ToList();
        }

        // ---------- Package helpers ----------

        private static XElement Default(string ext, string type) => new(Ct + "Default", new XAttribute("Extension", ext), new XAttribute("ContentType", type));
        private static XElement Over(string part, string type) => new(Ct + "Override", new XAttribute("PartName", part), new XAttribute("ContentType", type));

        private static XElement Rels(params (string Id, string Type, string Target)[] rels) => new(Rel + "Relationships",
            rels.Select(r => new XElement(Rel + "Relationship", new XAttribute("Id", r.Id), new XAttribute("Type", r.Type.StartsWith("http") ? r.Type : RelBase + r.Type), new XAttribute("Target", r.Target))));

        private static object[] Ns() =>
        [
            new XAttribute(XNamespace.Xmlns + "a", A), new XAttribute(XNamespace.Xmlns + "r", R), new XAttribute(XNamespace.Xmlns + "p", P),
        ];

        private static void Put(ZipArchive zip, string part, XElement root)
        {
            var e = zip.CreateEntry(part, CompressionLevel.Optimal);
            using var s = e.Open();
            using var w = XmlWriter.Create(s, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false });
            new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root).Save(w);
        }

        private static void PutBytes(ZipArchive zip, string part, byte[] bytes)
        {
            var e = zip.CreateEntry(part, CompressionLevel.NoCompression);
            using var s = e.Open();
            s.Write(bytes);
        }

        private static XElement EmptyTree() => new(P + "spTree",
            new XElement(P + "nvGrpSpPr", new XElement(P + "cNvPr", new XAttribute("id", 1), new XAttribute("name", "")), new XElement(P + "cNvGrpSpPr"), new XElement(P + "nvPr")),
            new XElement(P + "grpSpPr", new XElement(A + "xfrm", new XElement(A + "off", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(A + "ext", new XAttribute("cx", 0), new XAttribute("cy", 0)),
                new XElement(A + "chOff", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(A + "chExt", new XAttribute("cx", 0), new XAttribute("cy", 0)))));

        private static XElement TextStyle(string name, string font, int pt) => new(P + name,
            new XElement(A + "lvl1pPr", new XElement(A + "defRPr", new XAttribute("sz", pt * 100), new XElement(A + "latin", new XAttribute("typeface", font)))));

        // ---------- Colours ----------

        private static (string Hex, int? Alpha) Colour(string colour)
        {
            var h = colour.Trim().TrimStart('#').ToUpperInvariant();
            if (h.Length == 3) h = string.Concat(h.Select(c => $"{c}{c}"));
            if (h.Length == 8) return (h[2..], (int)Math.Round(Convert.ToInt32(h[..2], 16) / 255.0 * 100000));
            return h.Length == 6 && h.All(Uri.IsHexDigit) ? (h, null) : ("000000", null);
        }

        private static XElement Solid(string colour)
        {
            var (hex, alpha) = Colour(colour);
            var c = new XElement(A + "srgbClr", new XAttribute("val", hex));
            if (alpha is { } a && a < 100000) c.Add(new XElement(A + "alpha", new XAttribute("val", a)));
            return new XElement(A + "solidFill", c);
        }

        private static XElement Theme(DeckTheme t)
        {
            XElement Clr(string name, string hex) => new(A + name, new XElement(A + "srgbClr", new XAttribute("val", Colour(hex).Hex)));
            XElement Fill(string hex) => new(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", Colour(hex).Hex)));
            XElement Ln(int w) => new(A + "ln", new XAttribute("w", w), Fill(t.Accent));
            return new XElement(A + "theme", new XAttribute(XNamespace.Xmlns + "a", A), new XAttribute("name", "NEXORA"),
                new XElement(A + "themeElements",
                    new XElement(A + "clrScheme", new XAttribute("name", "NEXORA"),
                        Clr("dk1", t.Text), Clr("lt1", t.Background), Clr("dk2", t.Text), Clr("lt2", t.Background),
                        Clr("accent1", t.Accent), Clr("accent2", "#5AA9F0"), Clr("accent3", "#3DD68C"), Clr("accent4", "#FF5A5F"), Clr("accent5", "#B48CF0"), Clr("accent6", "#F0A05A"),
                        Clr("hlink", t.Accent), Clr("folHlink", t.Accent)),
                    new XElement(A + "fontScheme", new XAttribute("name", "NEXORA"),
                        new XElement(A + "majorFont", new XElement(A + "latin", new XAttribute("typeface", t.TitleFont)), new XElement(A + "ea", new XAttribute("typeface", "")), new XElement(A + "cs", new XAttribute("typeface", ""))),
                        new XElement(A + "minorFont", new XElement(A + "latin", new XAttribute("typeface", t.BodyFont)), new XElement(A + "ea", new XAttribute("typeface", "")), new XElement(A + "cs", new XAttribute("typeface", "")))),
                    new XElement(A + "fmtScheme", new XAttribute("name", "NEXORA"),
                        new XElement(A + "fillStyleLst", Fill(t.Accent), Fill(t.Accent), Fill(t.Accent)),
                        new XElement(A + "lnStyleLst", Ln(6350), Ln(12700), Ln(19050)),
                        new XElement(A + "effectStyleLst", Enumerable.Range(0, 3).Select(_ => new XElement(A + "effectStyle", new XElement(A + "effectLst")))),
                        new XElement(A + "bgFillStyleLst", Fill(t.Background), Fill(t.Background), Fill(t.Background)))));
        }

        // ---------- A slide ----------

        private sealed class SlideState
        {
            public List<(string Id, string Type, string Target)> Rels { get; } = [];
            public Dictionary<string, int> ShapeIds { get; } = new();
            public int NextId = 2;
        }

        private (XElement Xml, List<(string Id, string Type, string Target)> Rels) Slide(DeckSlide slide, DeckSlide? prev, DeckSlide? next, DeckTheme theme)
        {
            var st = new SlideState();
            st.Rels.Add(("rId1", "slideLayout", "")); // replaced by the caller; keeps numbering from 2
            var tree = EmptyTree();
            // Morph pairs objects by name; "!!" tells PowerPoint to pair these even if they look different.
            var morphNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (slide.Transition?.Kind == SlideTransitionKind.Morph && prev is not null)
                foreach (var (f, _) in SlideMotion.Matches(prev, slide)) morphNames.Add(f.Name.Trim());
            if (next?.Transition?.Kind == SlideTransitionKind.Morph)
                foreach (var (f, _) in SlideMotion.Matches(slide, next)) morphNames.Add(f.Name.Trim());

            foreach (var o in slide.Objects)
            {
                var name = morphNames.Contains(o.Name.Trim()) ? "!!" + o.Name.Trim() : o.Name;
                var el = Object(o with { Name = name }, theme, st);
                if (el is not null) tree.Add(el);
            }

            var cSld = new XElement(P + "cSld");
            if (slide.BackgroundFile is { } bgFile && Picture(bgFile, st) is { } bgRid)
                cSld.Add(new XElement(P + "bg", new XElement(P + "bgPr",
                    new XElement(A + "blipFill", new XAttribute("dpi", 0), new XAttribute("rotWithShape", 1), new XElement(A + "blip", new XAttribute(R + "embed", bgRid)), new XElement(A + "srcRect"), new XElement(A + "stretch", new XElement(A + "fillRect"))),
                    new XElement(A + "effectLst"))));
            else if (slide.Background is { } bg)
                cSld.Add(new XElement(P + "bg", new XElement(P + "bgPr", Solid(bg), new XElement(A + "effectLst"))));
            cSld.Add(tree);

            var sld = new XElement(P + "sld", Ns(), new XAttribute(XNamespace.Xmlns + "mc", Mc), new XAttribute(XNamespace.Xmlns + "p14", P14), new XAttribute(Mc + "Ignorable", "p14"));
            if (slide.Hidden) sld.Add(new XAttribute("show", "0"));
            sld.Add(cSld, new XElement(P + "clrMapOvr", new XElement(A + "masterClrMapping")));
            if (Transition(slide) is { } tr) sld.Add(tr);
            if (Timing(slide, st) is { } timing) sld.Add(timing);
            st.Rels.RemoveAt(0);
            return (sld, st.Rels);
        }

        private string? Picture(string file, SlideState st) => PictureOf(media(file), file, st);

        private string? PictureOf(PptxPicture? pic, string key, SlideState st)
        {
            if (pic is null) return null;
            if (!_pictures.TryGetValue(key, out var have))
            {
                var ext = pic.Ext.ToLowerInvariant() == "jpg" ? "jpeg" : pic.Ext.ToLowerInvariant();
                have = ($"ppt/media/image{++_picCount}.{ext}", pic with { Ext = ext });
                _pictures[key] = have;
            }
            var target = "../media/" + have.Part[(have.Part.LastIndexOf('/') + 1)..];
            var existing = st.Rels.FirstOrDefault(r => r.Target == target);
            if (existing.Id is not null) return existing.Id;
            var rid = $"rId{st.Rels.Count + 1}";
            st.Rels.Add((rid, "image", target));
            return rid;
        }

        private XElement NvPr(string tag, SlideObject o, SlideState st, XElement inner)
        {
            var id = st.NextId++;
            st.ShapeIds[o.Id] = id;
            var c = new XElement(P + "cNvPr", new XAttribute("id", id), new XAttribute("name", o.Name.Length == 0 ? $"{o.Kind} {id}" : o.Name));
            if (o.Hidden) c.Add(new XAttribute("hidden", "1"));
            return new XElement(P + tag, c, inner, new XElement(P + "nvPr"));
        }

        private XElement Xfrm(SlideObject o, string ns = "a")
        {
            var x = new XElement(ns == "p" ? P + "xfrm" : A + "xfrm");
            if (Math.Abs(o.Rotation) > 0.01) x.Add(new XAttribute("rot", (long)Math.Round(((o.Rotation % 360) + 360) % 360 * 60000)));
            x.Add(new XElement(A + "off", new XAttribute("x", E(o.X * deck.Width)), new XAttribute("y", E(o.Y * deck.Height))),
                new XElement(A + "ext", new XAttribute("cx", Math.Max(0, E(o.W * deck.Width))), new XAttribute("cy", Math.Max(0, E(o.H * deck.Height)))));
            return x;
        }

        private XElement? Object(SlideObject o, DeckTheme theme, SlideState st)
        {
            switch (o.Kind)
            {
                case SlideObjectKind.Text:
                case SlideObjectKind.Verse:
                case SlideObjectKind.Clock:
                case SlideObjectKind.Countdown:
                {
                    var text = o.Kind switch
                    {
                        SlideObjectKind.Verse => o.Text.Trim().Length > 0 ? o.Text : o.Data,
                        SlideObjectKind.Clock => now.ToString("h:mm", CultureInfo.InvariantCulture),
                        SlideObjectKind.Countdown => o.Data,
                        _ => o.Text,
                    };
                    if (o.Kind is SlideObjectKind.Clock or SlideObjectKind.Countdown) Note(o.Kind == SlideObjectKind.Clock ? "live clocks written as the time now" : "countdowns written as the time they count to");
                    return Sp(o, text, null, null, 0, "rect", st);
                }
                case SlideObjectKind.Shape:
                {
                    var prst = o.Shape switch
                    {
                        ShapeKind.Rounded => "roundRect", ShapeKind.Ellipse => "ellipse", ShapeKind.Triangle => "triangle", ShapeKind.Diamond => "diamond",
                        ShapeKind.Arrow => "rightArrow", ShapeKind.Star => "star5", _ => o.Corner > 0.5 ? "roundRect" : "rect",
                    };
                    return Sp(o, o.Text, o.Fill, o.StrokeWidth > 0 ? o.Stroke : null, o.StrokeWidth, prst, st);
                }
                case SlideObjectKind.Line:
                {
                    var ln = new XElement(A + "ln", new XAttribute("w", E(Math.Max(1, o.StrokeWidth > 0 ? o.StrokeWidth : 6))), Solid(o.Stroke ?? o.Colour), new XElement(A + "round"));
                    if (o.ArrowEnd) ln.Add(new XElement(A + "tailEnd", new XAttribute("type", "triangle")));
                    return new XElement(P + "cxnSp", NvPr("nvCxnSpPr", o, st, new XElement(P + "cNvCxnSpPr")),
                        new XElement(P + "spPr", Xfrm(o), new XElement(A + "prstGeom", new XAttribute("prst", "line"), new XElement(A + "avLst")), ln));
                }
                case SlideObjectKind.Picture:
                case SlideObjectKind.Video:
                {
                    var file = o.Kind == SlideObjectKind.Video && o.File is { } f ? Path.ChangeExtension(f, ".jpg") : o.File;
                    if (o.Kind == SlideObjectKind.Video) Note("videos written as their still (add the video in PowerPoint if you need it to play)");
                    if (file is null || media(file) is not { } pic) { Note("pictures not on this PC left out"); return null; }
                    return Pic(o, pic, file, st);
                }
                case SlideObjectKind.QrCode:
                {
                    if (render(o) is not { } pic) { Note("QR codes that could not be drawn left out"); return null; }
                    return Pic(o with { Fit = PictureFit.Whole }, pic, "qr:" + o.Data + ":" + o.Colour + ":" + o.Fill, st);
                }
                case SlideObjectKind.Table:
                    return Table(o, theme, st);
            }
            return null;
        }

        private XElement Sp(SlideObject o, string text, string? fill, string? stroke, double strokeW, string prst, SlideState st)
        {
            var geom = new XElement(A + "prstGeom", new XAttribute("prst", prst), new XElement(A + "avLst"));
            if (prst == "roundRect")
            {
                var shortSide = Math.Min(o.W * deck.Width, o.H * deck.Height);
                var r = o.Shape == ShapeKind.Rounded ? Math.Max(o.Corner, shortSide * 0.12) : o.Corner;
                geom.Element(A + "avLst")!.Add(new XElement(A + "gd", new XAttribute("name", "adj"), new XAttribute("fmla", $"val {(int)Math.Clamp(r / Math.Max(1, shortSide) * 100000, 0, 50000)}")));
            }
            var spPr = new XElement(P + "spPr", Xfrm(o), geom, fill is null ? new XElement(A + "noFill") : Solid(fill),
                stroke is null ? new XElement(A + "ln", new XElement(A + "noFill")) : new XElement(A + "ln", new XAttribute("w", E(strokeW)), Solid(stroke)));
            var inset = o.Kind == SlideObjectKind.Shape ? E(Math.Min(o.W * deck.Width, o.H * deck.Height) * 0.08) : 0;
            var bodyPr = new XElement(A + "bodyPr", new XAttribute("wrap", "square"), new XAttribute("lIns", inset), new XAttribute("tIns", inset), new XAttribute("rIns", inset), new XAttribute("bIns", inset),
                new XAttribute("rtlCol", 0), new XAttribute("anchor", o.VAlign switch { "middle" => "ctr", "bottom" => "b", _ => "t" }));
            bodyPr.Add(o.AutoFit ? new XElement(A + "normAutofit") : new XElement(A + "noAutofit"));
            var body = new XElement(P + "txBody", bodyPr, new XElement(A + "lstStyle"));
            foreach (var para in (o.Caps ? text.ToUpperInvariant() : text).Split('\n'))
            {
                var pPr = new XElement(A + "pPr", new XAttribute("algn", o.Align switch { "center" => "ctr", "right" => "r", "justify" => "just", _ => "l" }),
                    new XElement(A + "lnSpc", new XElement(A + "spcPct", new XAttribute("val", (int)Math.Round(o.LineHeight / 1.2 * 100000)))));
                var p = new XElement(A + "p", pPr);
                var rPr = RunProps(o, "rPr");
                if (para.Length > 0) p.Add(new XElement(A + "r", rPr, new XElement(A + "t", para)));
                p.Add(RunProps(o, "endParaRPr"));
                body.Add(p);
            }
            return new XElement(P + "sp", NvPr("nvSpPr", o, st, new XElement(P + "cNvSpPr", o.Kind == SlideObjectKind.Text ? new XAttribute("txBox", 1) : null)), spPr, body);
        }

        private XElement RunProps(SlideObject o, string tag)
        {
            var pt = o.FontSize * _emu / 12700;
            var r = new XElement(A + tag, new XAttribute("lang", "en-GB"), new XAttribute("sz", (int)Math.Clamp(Math.Round(pt * 100), 100, 400000)),
                new XAttribute("b", o.Bold ? 1 : 0), new XAttribute("i", o.Italic ? 1 : 0), new XAttribute("dirty", 0));
            if (o.Underline) r.Add(new XAttribute("u", "sng"));
            if (Math.Abs(o.LetterSpacing) > 0.01) r.Add(new XAttribute("spc", (int)Math.Round(o.LetterSpacing * _emu / 12700 * 100)));
            r.Add(Solid(o.Colour), new XElement(A + "latin", new XAttribute("typeface", o.Font)));
            return r;
        }

        private XElement? Pic(SlideObject o, PptxPicture pic, string key, SlideState st)
        {
            var rid = PictureOf(pic, key, st);
            if (rid is null) return null;
            var blipFill = new XElement(P + "blipFill", new XElement(A + "blip", new XAttribute(R + "embed", rid)));
            // "Fill the box" crops the picture's sides or top and bottom, as on the screens.
            var boxW = o.W * deck.Width;
            var boxH = o.H * deck.Height;
            var box = o;
            if (o.Fit == PictureFit.Fill && pic.Width > 0 && pic.Height > 0 && boxW > 0 && boxH > 0)
            {
                var picAspect = pic.Width / (double)pic.Height;
                var boxAspect = boxW / boxH;
                var src = new XElement(A + "srcRect");
                if (picAspect > boxAspect)
                {
                    var cut = (int)Math.Round((1 - boxAspect / picAspect) / 2 * 100000);
                    src.Add(new XAttribute("l", cut), new XAttribute("r", cut));
                }
                else
                {
                    var cut = (int)Math.Round((1 - picAspect / boxAspect) / 2 * 100000);
                    src.Add(new XAttribute("t", cut), new XAttribute("b", cut));
                }
                blipFill.Add(src);
            }
            else if (o.Fit == PictureFit.Whole && pic.Width > 0 && pic.Height > 0 && boxW > 0 && boxH > 0)
            {
                // Shrink the box to the picture's shape, centred.
                var scale = Math.Min(boxW / pic.Width, boxH / pic.Height);
                var w = pic.Width * scale / deck.Width;
                var h = pic.Height * scale / deck.Height;
                box = o with { X = o.X + (o.W - w) / 2, Y = o.Y + (o.H - h) / 2, W = w, H = h };
            }
            blipFill.Add(new XElement(A + "stretch", new XElement(A + "fillRect")));
            var spPr = new XElement(P + "spPr", Xfrm(box), new XElement(A + "prstGeom", new XAttribute("prst", o.Corner > 0.5 ? "roundRect" : "rect"), new XElement(A + "avLst")));
            if (o.Stroke is { } s && o.StrokeWidth > 0) spPr.Add(new XElement(A + "ln", new XAttribute("w", E(o.StrokeWidth)), Solid(s)));
            return new XElement(P + "pic", NvPr("nvPicPr", o, st, new XElement(P + "cNvPicPr", new XElement(A + "picLocks", new XAttribute("noChangeAspect", 1)))), blipFill, spPr);
        }

        private XElement Table(SlideObject o, DeckTheme theme, SlideState st)
        {
            var rows = o.Rows is { Count: > 0 } r ? r : [["", ""]];
            var cols = Math.Max(1, rows.Max(x => x.Count));
            var w = E(o.W * deck.Width);
            var rowH = E(o.H * deck.Height) / Math.Max(1, rows.Count);
            var head = o.Fill ?? theme.Accent;
            var tbl = new XElement(A + "tbl", new XElement(A + "tblPr", new XAttribute("firstRow", 1), new XAttribute("bandRow", 1)),
                new XElement(A + "tblGrid", Enumerable.Range(0, cols).Select(_ => new XElement(A + "gridCol", new XAttribute("w", w / cols)))));
            for (var ri = 0; ri < rows.Count; ri++)
            {
                var tr = new XElement(A + "tr", new XAttribute("h", rowH));
                for (var c = 0; c < cols; c++)
                {
                    var header = ri == 0;
                    var cellObj = o with { Bold = header || o.Bold, Colour = header ? Contrast(head) : o.Colour, Align = o.Align is "justify" ? "left" : o.Align, Underline = false, LetterSpacing = 0 };
                    var text = c < rows[ri].Count ? rows[ri][c] : "";
                    var p = new XElement(A + "p", new XElement(A + "pPr", new XAttribute("algn", cellObj.Align switch { "center" => "ctr", "right" => "r", _ => "l" })));
                    if (text.Length > 0) p.Add(new XElement(A + "r", RunProps(cellObj, "rPr"), new XElement(A + "t", text)));
                    p.Add(RunProps(cellObj, "endParaRPr"));
                    var tcPr = new XElement(A + "tcPr");
                    var lineW = E(o.StrokeWidth > 0 ? o.StrokeWidth : 2);
                    var line = o.Stroke ?? "#3A3D44";
                    foreach (var side in new[] { "lnL", "lnR", "lnT", "lnB" })
                        tcPr.Add(new XElement(A + side, new XAttribute("w", lineW), Solid(line)));
                    tcPr.Add(header ? Solid(head) : ri % 2 == 0 ? Solid("#14FFFFFF") : new XElement(A + "noFill"));
                    tr.Add(new XElement(A + "tc", new XElement(A + "txBody", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"), p), tcPr));
                }
                tbl.Add(tr);
            }
            var id = st.NextId++;
            st.ShapeIds[o.Id] = id;
            return new XElement(P + "graphicFrame",
                new XElement(P + "nvGraphicFramePr", new XElement(P + "cNvPr", new XAttribute("id", id), new XAttribute("name", o.Name)),
                    new XElement(P + "cNvGraphicFramePr", new XElement(A + "graphicFrameLocks", new XAttribute("noGrp", 1))), new XElement(P + "nvPr")),
                new XElement(P + "xfrm", new XElement(A + "off", new XAttribute("x", E(o.X * deck.Width)), new XAttribute("y", E(o.Y * deck.Height))),
                    new XElement(A + "ext", new XAttribute("cx", w), new XAttribute("cy", rowH * rows.Count))),
                new XElement(A + "graphic", new XElement(A + "graphicData", new XAttribute("uri", "http://schemas.openxmlformats.org/drawingml/2006/table"), tbl)));
        }

        private static string Contrast(string hex)
        {
            var (h, _) = Colour(hex);
            int r = Convert.ToInt32(h[..2], 16), g = Convert.ToInt32(h[2..4], 16), b = Convert.ToInt32(h[4..], 16);
            return 0.299 * r + 0.587 * g + 0.114 * b > 150 ? "#14161C" : "#FFFFFF";
        }

        private XElement Notes(string notes)
        {
            var body = new XElement(P + "txBody", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"));
            foreach (var line in (notes.Length == 0 ? "" : notes).Split('\n'))
                body.Add(new XElement(A + "p", line.Length > 0 ? new XElement(A + "r", new XElement(A + "rPr", new XAttribute("lang", "en-GB")), new XElement(A + "t", line)) : null));
            var tree = EmptyTree();
            tree.Add(new XElement(P + "sp",
                new XElement(P + "nvSpPr", new XElement(P + "cNvPr", new XAttribute("id", 2), new XAttribute("name", "Notes")), new XElement(P + "cNvSpPr", new XElement(A + "spLocks", new XAttribute("noGrp", 1))),
                    new XElement(P + "nvPr", new XElement(P + "ph", new XAttribute("type", "body"), new XAttribute("idx", 1)))),
                new XElement(P + "spPr", new XElement(A + "xfrm", new XElement(A + "off", new XAttribute("x", 685800), new XAttribute("y", 4400550)), new XElement(A + "ext", new XAttribute("cx", 5486400), new XAttribute("cy", 3600450)))),
                body));
            return new XElement(P + "notes", Ns(), new XElement(P + "cSld", tree), new XElement(P + "clrMapOvr", new XElement(A + "masterClrMapping")));
        }

        // ---------- Transitions ----------

        private XElement? Transition(DeckSlide slide)
        {
            if (slide.Transition is not { } t) return null;
            var dir = t.Direction switch { MotionDirection.Left => "r", MotionDirection.Right => "l", MotionDirection.Up => "d", _ => "u" };
            var spd = t.Ms >= 900 ? "slow" : t.Ms >= 600 ? "med" : "fast";
            XElement Tr(XElement? effect) => new(P + "transition", new XAttribute("spd", spd), new XAttribute(P14 + "dur", t.Kind == SlideTransitionKind.Cut ? 0 : t.Ms), effect);
            switch (t.Kind)
            {
                case SlideTransitionKind.Cut: return new XElement(P + "transition", new XAttribute("spd", "fast"), new XElement(P + "cut"));
                case SlideTransitionKind.Fade: return Tr(new XElement(P + "fade"));
                case SlideTransitionKind.Push: return Tr(new XElement(P + "push", new XAttribute("dir", dir)));
                case SlideTransitionKind.Wipe: return Tr(new XElement(P + "wipe", new XAttribute("dir", dir)));
                case SlideTransitionKind.Zoom: return Tr(new XElement(P + "zoom"));
                case SlideTransitionKind.Morph:
                    return new XElement(Mc + "AlternateContent",
                        new XElement(Mc + "Choice", new XAttribute(XNamespace.Xmlns + "p159", P159), new XAttribute("Requires", "p159"),
                            Tr(new XElement(P159 + "morph", new XAttribute("option", "byObject")))),
                        new XElement(Mc + "Fallback", Tr(new XElement(P + "fade"))));
            }
            return null;
        }

        // ---------- Animations ----------

        private int _ctn;

        private XElement CTn(params object?[] content) => new(P + "cTn", new XAttribute("id", ++_ctn), content);

        private static XElement Cond(string delay) => new(P + "cond", new XAttribute("delay", delay));

        private static XElement Target(int spid) => new(P + "tgtEl", new XElement(P + "spTgt", new XAttribute("spid", spid)));

        private XElement Bhvr(int spid, int dur, params string[] attrs)
        {
            var b = new XElement(P + "cBhvr", CTn(new XAttribute("dur", dur), new XAttribute("fill", "hold")), Target(spid));
            if (attrs.Length > 0) b.Add(new XElement(P + "attrNameLst", attrs.Select(a => new XElement(P + "attrName", a))));
            return b;
        }

        private XElement Visible(int spid, bool show, int at = 0) => new(P + "set",
            new XElement(P + "cBhvr", CTn(new XAttribute("dur", 1), new XAttribute("fill", "hold"), new XElement(P + "stCondLst", Cond(at.ToString(CultureInfo.InvariantCulture)))), Target(spid),
                new XElement(P + "attrNameLst", new XElement(P + "attrName", "style.visibility"))),
            new XElement(P + "to", new XElement(P + "strVal", new XAttribute("val", show ? "visible" : "hidden"))));

        private XElement Anim(int spid, int dur, string attr, string from, string to) => new(P + "anim", new XAttribute("calcmode", "lin"), new XAttribute("valueType", "num"),
            Bhvr(spid, dur, attr),
            new XElement(P + "tavLst",
                new XElement(P + "tav", new XAttribute("tm", 0), new XElement(P + "val", new XElement(P + "strVal", new XAttribute("val", from)))),
                new XElement(P + "tav", new XAttribute("tm", 100000), new XElement(P + "val", new XElement(P + "strVal", new XAttribute("val", to))))));

        private XElement Filter(int spid, int dur, bool into, string filter) => new(P + "animEffect", new XAttribute("transition", into ? "in" : "out"), new XAttribute("filter", filter), Bhvr(spid, dur));

        /// <summary>One animation as PowerPoint's preset, its class and the behaviours that play it.</summary>
        private (int Preset, string Class, int Subtype, List<XElement> Parts) Effect(SlideBuild b, int spid)
        {
            var ms = b.Ms;
            var sub = b.Direction switch { MotionDirection.Up => 1, MotionDirection.Right => 2, MotionDirection.Down => 4, _ => 8 };
            var wipe = b.Direction switch { MotionDirection.Up => "wipe(down)", MotionDirection.Down => "wipe(up)", MotionDirection.Right => "wipe(right)", _ => "wipe(left)" };
            (string Attr, string Off) Fly() => b.Direction switch
            {
                MotionDirection.Left => ("ppt_x", "0-#ppt_w/2"), MotionDirection.Right => ("ppt_x", "1+#ppt_w/2"),
                MotionDirection.Up => ("ppt_y", "0-#ppt_h/2"), _ => ("ppt_y", "1+#ppt_h/2"),
            };
            switch (b.Effect)
            {
                case BuildEffect.Fade or BuildEffect.BlurIn:
                    if (b.Effect == BuildEffect.BlurIn) Note("blur-in animations written as fades");
                    return (10, "entr", 0, [Visible(spid, true), Filter(spid, ms, true, "fade")]);
                case BuildEffect.TypeOn:
                    Note("type-on animations written as fades");
                    return (10, "entr", 0, [Visible(spid, true), Filter(spid, ms, true, "fade")]);
                case BuildEffect.Rise or BuildEffect.RiseByLine:
                    if (b.Effect == BuildEffect.RiseByLine) Note("rise-by-line animations written as rise in");
                    return (42, "entr", 0, [Visible(spid, true), Filter(spid, ms, true, "fade"), Anim(spid, ms, "ppt_y", "#ppt_y+.1", "#ppt_y")]);
                case BuildEffect.ZoomIn:
                    return (53, "entr", 16, [Visible(spid, true), Anim(spid, ms, "ppt_w", "0", "#ppt_w"), Anim(spid, ms, "ppt_h", "0", "#ppt_h"), Filter(spid, ms, true, "fade")]);
                case BuildEffect.WipeIn:
                    return (22, "entr", sub, [Visible(spid, true), Filter(spid, ms, true, wipe)]);
                case BuildEffect.FlyIn:
                {
                    var (attr, off) = Fly();
                    return (2, "entr", sub, [Visible(spid, true), Anim(spid, ms, attr, off, "#" + attr)]);
                }
                case BuildEffect.Pulse:
                    return (26, "emph", 0, [new XElement(P + "animScale", new XElement(P + "cBhvr", CTn(new XAttribute("dur", ms / 2), new XAttribute("autoRev", 1), new XAttribute("fill", "hold")), Target(spid)),
                        new XElement(P + "by", new XAttribute("x", 108000), new XAttribute("y", 108000)))]);
                case BuildEffect.Grow:
                    return (6, "emph", 0, [new XElement(P + "animScale", Bhvr(spid, ms), new XElement(P + "by", new XAttribute("x", 115000), new XAttribute("y", 115000)))]);
                case BuildEffect.Shake:
                    return (32, "emph", 0, [new XElement(P + "animRot", new XAttribute("by", 300000), new XElement(P + "cBhvr",
                        CTn(new XAttribute("dur", Math.Max(50, ms / 8)), new XAttribute("autoRev", 1), new XAttribute("repeatCount", 4000), new XAttribute("fill", "hold")), Target(spid),
                        new XElement(P + "attrNameLst", new XElement(P + "attrName", "r"))))]);
                case BuildEffect.Spin:
                    return (8, "emph", 0, [new XElement(P + "animRot", new XAttribute("by", 21600000), Bhvr(spid, ms, "r"))]);
                case BuildEffect.FadeOut:
                    return (10, "exit", 0, [Filter(spid, ms, false, "fade"), Visible(spid, false, ms - 1)]);
                case BuildEffect.Sink:
                    return (42, "exit", 0, [Filter(spid, ms, false, "fade"), Anim(spid, ms, "ppt_y", "#ppt_y", "#ppt_y+.1"), Visible(spid, false, ms - 1)]);
                case BuildEffect.ZoomOut:
                    return (53, "exit", 32, [Anim(spid, ms, "ppt_w", "#ppt_w", "0"), Anim(spid, ms, "ppt_h", "#ppt_h", "0"), Filter(spid, ms, false, "fade"), Visible(spid, false, ms - 1)]);
                case BuildEffect.WipeOut:
                    return (22, "exit", sub, [Filter(spid, ms, false, wipe), Visible(spid, false, ms - 1)]);
                case BuildEffect.FlyOut:
                {
                    var (attr, off) = Fly();
                    return (2, "exit", sub, [Anim(spid, ms, attr, "#" + attr, off), Visible(spid, false, ms - 1)]);
                }
                default:
                {
                    var pts = b.Path is { Count: >= 2 } p ? p : SlideMotion.LinePath(0.2, 0);
                    var path = "M 0 0 " + string.Concat(pts.Skip(1).Select(q => FormattableString.Invariant($"L {q.X:0.#####} {q.Y:0.#####} "))) + "E";
                    return (0, "path", 0, [new XElement(P + "animMotion", new XAttribute("origin", "layout"), new XAttribute("path", path), new XAttribute("pathEditMode", "relative"), new XAttribute("ptsTypes", ""),
                        Bhvr(spid, ms, "ppt_x", "ppt_y"))]);
                }
            }
        }

        private XElement? Timing(DeckSlide slide, SlideState st)
        {
            if (slide.Builds is not { Count: > 0 }) return null;
            var plan = SlideMotion.Plan(slide).Where(t => st.ShapeIds.ContainsKey(t.Build.ObjectId)).ToList();
            if (plan.Count == 0) return null;
            _ctn = 2;
            var clicks = new List<XElement>();
            foreach (var step in plan.GroupBy(t => t.Step).OrderBy(g => g.Key))
            {
                // Builds that start together share a group; each group starts at its time after the click.
                var groups = new List<XElement>();
                foreach (var at in step.GroupBy(t => t.StartMs - t.Build.DelayMs).OrderBy(g => g.Key))
                {
                    var effects = new List<XElement>();
                    var first = true;
                    foreach (var t in at)
                    {
                        var spid = st.ShapeIds[t.Build.ObjectId];
                        var (preset, cls, sub, parts) = Effect(t.Build, spid);
                        var node = first && t.Build.Start == BuildStart.OnClick && step.Key > 0 ? "clickEffect"
                            : t.Build.Start == BuildStart.AfterPrevious ? "afterEffect" : "withEffect";
                        first = false;
                        effects.Add(new XElement(P + "par", CTn(new XAttribute("presetID", preset), new XAttribute("presetClass", cls), new XAttribute("presetSubtype", sub),
                            new XAttribute("fill", "hold"), new XAttribute("nodeType", node),
                            new XElement(P + "stCondLst", Cond(t.Build.DelayMs.ToString(CultureInfo.InvariantCulture))),
                            new XElement(P + "childTnLst", parts))));
                    }
                    groups.Add(new XElement(P + "par", CTn(new XAttribute("fill", "hold"),
                        new XElement(P + "stCondLst", Cond(((int)Math.Round(at.Key)).ToString(CultureInfo.InvariantCulture))), new XElement(P + "childTnLst", effects))));
                }
                // Step 0 starts with the slide; the rest wait for a click.
                var start = step.Key == 0
                    ? new XElement(P + "stCondLst", Cond("indefinite"), new XElement(P + "cond", new XAttribute("evt", "onBegin"), new XAttribute("delay", 0), new XElement(P + "tn", new XAttribute("val", 2))))
                    : new XElement(P + "stCondLst", Cond("indefinite"));
                clicks.Add(new XElement(P + "par", CTn(new XAttribute("fill", "hold"), start, new XElement(P + "childTnLst", groups))));
            }
            var sldTgt = new XElement(P + "tgtEl", new XElement(P + "sldTgt"));
            return new XElement(P + "timing", new XElement(P + "tnLst", new XElement(P + "par",
                new XElement(P + "cTn", new XAttribute("id", 1), new XAttribute("dur", "indefinite"), new XAttribute("restart", "never"), new XAttribute("nodeType", "tmRoot"),
                    new XElement(P + "childTnLst",
                        new XElement(P + "seq", new XAttribute("concurrent", 1), new XAttribute("nextAc", "seek"),
                            new XElement(P + "cTn", new XAttribute("id", 2), new XAttribute("dur", "indefinite"), new XAttribute("nodeType", "mainSeq"), new XElement(P + "childTnLst", clicks)),
                            new XElement(P + "prevCondLst", new XElement(P + "cond", new XAttribute("evt", "onPrev"), new XAttribute("delay", 0), new XElement(sldTgt))),
                            new XElement(P + "nextCondLst", new XElement(P + "cond", new XAttribute("evt", "onNext"), new XAttribute("delay", 0), new XElement(sldTgt)))))))));
        }
    }
}
