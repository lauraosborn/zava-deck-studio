using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using ZavaDeckStudio.Core.Deck;
using P = DocumentFormat.OpenXml.Presentation;

namespace ZavaDeckStudio.Core.Pptx;

/// <summary>One paragraph to place in a placeholder.</summary>
internal sealed record Para(string Text, int Level = 0, bool Bold = false, bool NoBullet = false, string? Lead = null);

/// <summary>
/// Writes a <see cref="DeckPlan"/> into a copy of the chosen template, using the template's own slide master,
/// layouts and theme. Sample slides in the template are removed first. Every slide gets speaker notes.
/// Runs fully offline with the Open XML SDK; PowerPoint is not needed.
/// </summary>
public static class PptxDeckWriter
{
    private const string SectionListUri = "{521415D9-36F7-43E2-AB2F-B90AF26B5E84}";

    public static void Write(DeckPlan plan, TemplateInfo template, string outputPath, EngineDescriptor? engine = null)
    {
        PrepareCopy(template.Path, outputPath);
        using (var doc = PresentationDocument.Open(outputPath, true))
        {
            var pres = doc.PresentationPart ?? throw new InvalidDataException("No presentation part.");
            RemoveAllSlides(pres);
            var notesMaster = NotesMasterFactory.Ensure(pres);
            var catalog = LayoutCatalog.Read(pres);
            var slideSize = (template.SlideWidth, template.SlideHeight);
            var footer = plan.Request.Audience == Audience.External
                ? ResponseParser.LimitWords(plan.Title, 12)
                : $"Internal  |  {ResponseParser.LimitWords(plan.Title, 10)}";

            var idList = pres.Presentation!.SlideIdList ??= new P.SlideIdList();
            uint nextId = 256;
            for (var i = 0; i < plan.Slides.Count; i++)
            {
                var slide = plan.Slides[i];
                var layout = catalog.ForSlide(slide, plan.Request.Detail) ?? throw new InvalidDataException("No usable layout in the template.");
                var slidePart = pres.AddNewPart<SlidePart>();
                slidePart.AddPart(layout.Part);
                var xml = SlideXml(slide, layout, template, footer, slideSize, catalog.CardFillXml);
                slidePart.Slide = new P.Slide(xml);
                slidePart.Slide.Save();
                AddNotes(slidePart, notesMaster, slide.Notes);
                idList.Append(new P.SlideId { Id = nextId++, RelationshipId = pres.GetIdOfPart(slidePart) });
            }

            var props = doc.PackageProperties;
            props.Title = plan.Title;
            props.Subject = plan.Request.Topic;
            props.Creator = "Zava Deck Studio";
            props.LastModifiedBy = "Zava Deck Studio (Local AI)";
            props.Keywords = $"Zava; Local AI; {plan.Request.AudienceLabel}; {template.Name}";
            props.Description = engine is null
                ? "Generated offline by Zava Deck Studio."
                : $"Generated offline by Zava Deck Studio with {engine.ModelAlias} on the {engine.Device} ({engine.Runtime}). Review AI-generated content before presenting.";
            props.Category = template.Name;
            props.Created = DateTime.UtcNow;
            props.Modified = DateTime.UtcNow;
            pres.Presentation.Save();
        }
    }

    private static void PrepareCopy(string templatePath, string outputPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        if (templatePath.EndsWith(".potx", StringComparison.OrdinalIgnoreCase))
        {
            using var created = PresentationDocument.CreateFromTemplate(templatePath);
            using var saved = (PresentationDocument)created.Clone(outputPath, true);
        }
        else
        {
            File.Copy(templatePath, outputPath, true);
            File.SetAttributes(outputPath, FileAttributes.Normal);
        }
    }

    private static void RemoveAllSlides(PresentationPart pres)
    {
        var list = pres.Presentation?.SlideIdList;
        if (list is not null)
        {
            foreach (var id in list.Elements<P.SlideId>().ToList())
            {
                var rid = id.RelationshipId?.Value;
                id.Remove();
                if (rid is not null && pres.TryGetPartById(rid, out var part))
                    pres.DeletePart(part);
            }
        }
        pres.Presentation?.CustomShowList?.Remove();
        var extensions = pres.Presentation?.PresentationExtensionList;
        if (extensions is not null)
        {
            foreach (var ext in extensions.Elements<P.PresentationExtension>().Where(e => e.Uri?.Value == SectionListUri).ToList())
                ext.Remove();
            if (!extensions.HasChildren)
                extensions.Remove();
        }
    }

    // ------------------------------------------------------------------ slide XML

    private static string SlideXml(SlideContent slide, LayoutRef layout, TemplateInfo template, string footer, (long W, long H) size, string? cardFill)
    {
        var shapes = new StringBuilder();
        var id = 2;
        var useSemantic = template.IsZavaFamily;
        var content = useSemantic ? null : GenericBlocks(slide, layout);
        var genericIndex = 0;
        var contentPlaceholders = layout.ContentPlaceholders;

        foreach (var ph in layout.Placeholders)
        {
            List<Para>? paras = null;
            if (ph.IsTitle)
            {
                paras = string.IsNullOrWhiteSpace(slide.Title) ? null : new List<Para> { new(slide.Title, NoBullet: true) };
            }
            else if (ph.Type == "ftr")
            {
                if (slide.Kind != SlideKind.Title)
                    shapes.Append(FooterShape(id++, ph, footer));
                continue;
            }
            else if (ph.Type == "sldNum")
            {
                if (slide.Kind != SlideKind.Title)
                    shapes.Append(SlideNumberShape(id++, ph));
                continue;
            }
            else if (ph.IsFooterLike || !ph.IsText)
            {
                continue;
            }
            else if (useSemantic)
            {
                paras = SemanticContent(slide, ph);
            }
            else if (content is not null && contentPlaceholders.Contains(ph))
            {
                var position = contentPlaceholders.IndexOf(ph);
                var last = position == contentPlaceholders.Count - 1;
                if (genericIndex < content.Count)
                {
                    paras = last
                        ? content.Skip(genericIndex).SelectMany(b => b).ToList()
                        : content[genericIndex];
                    genericIndex = last ? content.Count : genericIndex + 1;
                }
            }

            if (paras is { Count: > 0 } && paras.Any(p => p.Text.Length > 0))
                shapes.Append(PlaceholderShape(id++, ph, paras, layout, template));
        }

        if (slide.Kind == SlideKind.LocalAiSummary && layout.ContentPlaceholders.Count == 0)
            shapes.Append(LocalAiShapes(ref id, slide, cardFill, size));

        return $"<p:sld {Ox.Ns}><p:cSld><p:spTree>{Ox.GroupHeader}{shapes}</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>";
    }

    /// <summary>Zava templates use known placeholder indexes for each slide type.</summary>
    private static List<Para>? SemanticContent(SlideContent s, PlaceholderRef ph)
    {
        var idx = ph.Index ?? 0;
        List<Para> One(string text, bool bold = false) => string.IsNullOrWhiteSpace(text) ? new() : new() { new Para(text, Bold: bold, NoBullet: true) };
        List<Para> List(IEnumerable<string> items) => items.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => new Para(i)).ToList();

        return s.Kind switch
        {
            SlideKind.Title => idx switch { 1 => One(s.Subtitle), 20 => One(s.Eyebrow), 21 => One(s.Message), _ => null },
            SlideKind.Agenda => idx == 1 ? List(s.Bullets) : null,
            SlideKind.Section => idx switch { 1 => One(s.Subtitle), 20 => One(s.Message), _ => null },
            SlideKind.Bullets => idx switch { 1 => List(s.Bullets), 20 => One(s.KeyMessage), _ => null },
            SlideKind.TwoColumn => idx switch { 1 => One(s.LeftHeading), 2 => List(s.LeftBullets), 3 => One(s.RightHeading), 4 => List(s.RightBullets), _ => null },
            SlideKind.KeyStat => idx switch { 20 => One(s.Stat), 21 => One(s.StatLabel), 22 => List(s.Bullets), _ => null },
            SlideKind.ThreeCards or SlideKind.Process => idx >= 20 && (idx - 20) / 2 < s.Cards.Count
                ? (idx % 2 == 0 ? One(s.Cards[(int)(idx - 20) / 2].Heading) : One(s.Cards[(int)(idx - 20) / 2].Text))
                : null,
            SlideKind.Statement => idx switch { 20 => One(s.Statement), 21 => One(s.Attribution), _ => null },
            SlideKind.Closing => idx switch { 20 => One(s.Message), 1 => List(s.Bullets), _ => null },
            SlideKind.LocalAiSummary => idx == 1 ? List(s.Bullets) : null,
            _ => null
        };
    }

    /// <summary>For other templates: ordered text blocks that fill the layout's content placeholders in turn.</summary>
    private static List<List<Para>> GenericBlocks(SlideContent s, LayoutRef layout)
    {
        var blocks = new List<List<Para>>();
        List<Para> Bullets(IEnumerable<string> items) => items.Where(i => i.Length > 0).Select(i => new Para(i)).ToList();
        var slots = layout.ContentPlaceholders.Count;

        switch (s.Kind)
        {
            case SlideKind.Title:
                var sub = new List<Para>();
                if (s.Subtitle.Length > 0) sub.Add(new Para(s.Subtitle, NoBullet: true));
                if (s.Message.Length > 0) sub.Add(new Para(s.Message, NoBullet: true));
                blocks.Add(sub);
                break;
            case SlideKind.Section:
                blocks.Add(new List<Para> { new(s.Message.Length > 0 ? s.Message : s.Eyebrow, NoBullet: true) });
                break;
            case SlideKind.TwoColumn when slots >= 4:
                blocks.Add(new() { new(s.LeftHeading, Bold: true, NoBullet: true) });
                blocks.Add(Bullets(s.LeftBullets));
                blocks.Add(new() { new(s.RightHeading, Bold: true, NoBullet: true) });
                blocks.Add(Bullets(s.RightBullets));
                break;
            case SlideKind.TwoColumn when slots >= 2:
                blocks.Add(new List<Para> { new(s.LeftHeading, Bold: true, NoBullet: true) }.Concat(Bullets(s.LeftBullets)).ToList());
                blocks.Add(new List<Para> { new(s.RightHeading, Bold: true, NoBullet: true) }.Concat(Bullets(s.RightBullets)).ToList());
                break;
            case SlideKind.TwoColumn:
                blocks.Add(new List<Para> { new(s.LeftHeading, Bold: true, NoBullet: true) }
                    .Concat(Bullets(s.LeftBullets))
                    .Append(new Para(s.RightHeading, Bold: true, NoBullet: true))
                    .Concat(Bullets(s.RightBullets)).ToList());
                break;
            case SlideKind.KeyStat when slots >= 2:
                blocks.Add(new List<Para> { new(s.Stat, NoBullet: true) });
                blocks.Add(new List<Para> { new(s.StatLabel, NoBullet: true) }.Concat(Bullets(s.Bullets)).ToList());
                break;
            case SlideKind.KeyStat when layout.ContentPlaceholders.FirstOrDefault()?.BaseSize >= 4000:
                // A "big number" layout: the figure only; the label and points stay in the speaker notes.
                blocks.Add(new List<Para> { new(s.Stat, NoBullet: true) });
                break;
            case SlideKind.KeyStat:
                blocks.Add(new List<Para> { new(s.StatLabel, NoBullet: true, Lead: s.Stat + "  ") }.Concat(Bullets(s.Bullets)).ToList());
                break;
            case SlideKind.ThreeCards or SlideKind.Process when s.Cards.Count > 0 && slots >= s.Cards.Count * 2:
                foreach (var c in s.Cards)
                {
                    blocks.Add(new List<Para> { new(c.Heading, Bold: true, NoBullet: true) });
                    blocks.Add(new List<Para> { new(c.Text, NoBullet: true) });
                }
                break;
            case SlideKind.ThreeCards or SlideKind.Process when s.Cards.Count > 0 && slots >= s.Cards.Count:
                foreach (var c in s.Cards)
                    blocks.Add(new List<Para> { new(c.Heading, Bold: true, NoBullet: true), new(c.Text, NoBullet: true) });
                break;
            case SlideKind.ThreeCards:
            case SlideKind.Process:
                blocks.Add(s.Cards.Select(c => new Para(c.Text, Lead: c.Heading + ": ")).ToList());
                break;
            case SlideKind.Statement:
                blocks.Add(new List<Para> { new(s.Statement, NoBullet: true) });
                if (s.Attribution.Length > 0)
                    blocks.Add(new List<Para> { new(s.Attribution, NoBullet: true) });
                break;
            case SlideKind.Closing when slots >= 2:
                blocks.Add(new List<Para> { new(s.Message, NoBullet: true) });
                blocks.Add(Bullets(s.Bullets));
                break;
            case SlideKind.Closing:
                blocks.Add(new List<Para> { new(s.Message, NoBullet: true) }.Concat(Bullets(s.Bullets)).ToList());
                break;
            case SlideKind.LocalAiSummary:
                blocks.Add(s.Metrics.Select(m => new Para(m.Text, Lead: m.Heading + " ")).Concat(Bullets(s.Bullets)).ToList());
                break;
            default:
                blocks.Add(Bullets(s.Bullets));
                break;
        }
        return blocks.Where(b => b.Count > 0).ToList();
    }

    private static string PlaceholderShape(int id, PlaceholderRef ph, List<Para> paras, LayoutRef layout, TemplateInfo template)
    {
        var size = FitSize(paras, ph, template);
        var sz = size < ph.BaseSize - 50 ? (int?)size : null;
        var body = new StringBuilder();
        foreach (var para in paras)
        {
            var pPr = para.NoBullet ? "<a:pPr marL=\"0\" indent=\"0\"><a:buNone/></a:pPr>" : para.Level > 0 ? $"<a:pPr lvl=\"{para.Level}\"/>" : "";
            body.Append("<a:p>").Append(pPr);
            if (para.Lead is { Length: > 0 } lead)
                body.Append(Ox.Run(lead, Ox.RPr(size: sz, bold: true)));
            body.Append(Ox.Run(para.Text, Ox.RPr(size: sz, bold: para.Bold ? true : null)));
            body.Append("</a:p>");
        }
        var phXml = new StringBuilder("<p:ph");
        if (ph.Type is not null and not "obj")
            phXml.Append($" type=\"{ph.Type}\"");
        if (ph.Index is { } idx)
            phXml.Append($" idx=\"{idx}\"");
        phXml.Append("/>");
        return $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{Ox.Esc(ph.Name.Length > 0 ? ph.Name : $"Placeholder {id}")}\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr>{phXml}</p:nvPr></p:nvSpPr>"
               + $"<p:spPr/><p:txBody><a:bodyPr><a:normAutofit/></a:bodyPr><a:lstStyle/>{body}</p:txBody></p:sp>";
    }

    private static string FooterShape(int id, PlaceholderRef ph, string text) =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"Footer {id}\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"ftr\" sz=\"quarter\"{(ph.Index is { } i ? $" idx=\"{i}\"" : "")}/></p:nvPr></p:nvSpPr>"
        + $"<p:spPr/><p:txBody><a:bodyPr/><a:lstStyle/>{Ox.Para(text)}</p:txBody></p:sp>";

    private static string SlideNumberShape(int id, PlaceholderRef ph) =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"Slide Number {id}\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"sldNum\" sz=\"quarter\"{(ph.Index is { } i ? $" idx=\"{i}\"" : "")}/></p:nvPr></p:nvSpPr>"
        + "<p:spPr/><p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:fld id=\"{B6F15528-21DE-4FAA-801E-634DDDAF4B2B}\" type=\"slidenum\"><a:rPr lang=\"en-GB\"/><a:t>‹#›</a:t></a:fld><a:endParaRPr lang=\"en-GB\"/></a:p></p:txBody></p:sp>";

    /// <summary>Metric tiles and detail lines for the Local AI appendix, drawn with theme colours so they suit any template.</summary>
    private static string LocalAiShapes(ref int id, SlideContent slide, string? cardFill, (long W, long H) size)
    {
        var sb = new StringBuilder();
        var scaleX = size.W / (double)Ox.SlideWidth;
        var scaleY = size.H / (double)Ox.SlideHeight;
        long X(double inches) => (long)(Ox.In(inches) * scaleX);
        long Y(double inches) => (long)(Ox.In(inches) * scaleY);
        var fill = cardFill ?? Ox.Solid(Ox.Scheme("bg2"));
        var tiles = slide.Metrics.Take(4).ToList();
        var gap = 0.25;
        var width = (11.93 - gap * (tiles.Count - 1)) / Math.Max(1, tiles.Count);
        for (var i = 0; i < tiles.Count; i++)
        {
            var x = 0.7 + i * (width + gap);
            var text = Ox.Para(tiles[i].Heading, Ox.PPr("l"), Ox.RPr(size: tiles[i].Heading.Length > 9 ? 2000 : 2800, bold: true, color: Ox.Scheme($"accent{(i % 2) + 1}"), font: "+mj-lt"))
                       + Ox.Para(tiles[i].Text, Ox.PPr("l", spaceBeforePt: 4), Ox.RPr(size: 1300, color: Ox.Scheme("tx2")));
            sb.Append(Ox.Shape(id++, $"Metric {i + 1}", X(x), Y(1.85), X(width), Y(1.6), "roundRect", fill, Ox.NoLine, text,
                "<a:gd name=\"adj\" fmla=\"val 8000\"/>", userDrawn: false,
                bodyPr: Ox.BodyPr("ctr", 0.25, "<a:normAutofit/>")));
        }
        var lines = new StringBuilder();
        foreach (var bullet in slide.Bullets)
        {
            lines.Append(Ox.Para(bullet,
                $"<a:pPr marL=\"285750\" indent=\"-285750\"><a:spcBef><a:spcPts val=\"900\"/></a:spcBef><a:buClr>{Ox.Scheme("accent1")}</a:buClr><a:buFont typeface=\"Arial\"/><a:buChar char=\"•\"/></a:pPr>",
                Ox.RPr(size: 1600, color: Ox.Scheme("tx1"))));
        }
        sb.Append(Ox.TextBox(id++, "Local AI details", X(0.7), Y(3.75), X(11.93), Y(2.7), lines.ToString(), Ox.BodyPr("t", 0, "<a:normAutofit/>"), userDrawn: false));
        return sb.ToString();
    }

    /// <summary>Shrinks text that would overflow its placeholder. Returns the font size in hundredths of a point.</summary>
    private static int FitSize(List<Para> paras, PlaceholderRef ph, TemplateInfo template)
    {
        var basePt = ph.BaseSize / 100.0;
        var widthPt = ph.Cx / 12700.0 - 10;
        var heightPt = ph.Cy / 12700.0 - 6;
        if (widthPt <= 20 || heightPt <= 10)
            return ph.BaseSize;
        var heavyFont = ph.IsTitle && (template.MajorFont.Contains("Black", StringComparison.OrdinalIgnoreCase) || template.MajorFont.Contains("Bold", StringComparison.OrdinalIgnoreCase));
        var factor = heavyFont ? 0.6 : ph.IsTitle ? 0.53 : 0.5;
        var bulletIndent = paras.Any(p => !p.NoBullet) ? 27 : 0;
        var size = basePt;
        while (size > basePt * 0.55)
        {
            var charsPerLine = Math.Max(6, (widthPt - bulletIndent) / (size * factor));
            double lines = 0;
            foreach (var para in paras)
                lines += Math.Max(1, Math.Ceiling(((para.Lead?.Length ?? 0) + para.Text.Length) / charsPerLine));
            var spacing = ph.IsTitle ? 0 : (paras.Count - 1) * size * 0.45;
            var height = lines * size * (ph.IsTitle ? 1.0 : 1.18) + spacing;
            if (height <= heightPt * 0.96)
                break;
            size -= 1;
        }
        return (int)Math.Round(size * 100);
    }

    // ------------------------------------------------------------------ notes

    private static void AddNotes(SlidePart slidePart, NotesMasterPart notesMaster, string notes)
    {
        var notesPart = slidePart.AddNewPart<NotesSlidePart>();
        notesPart.AddPart(notesMaster);
        notesPart.AddPart(slidePart);
        var paragraphs = new StringBuilder();
        var lines = (notes ?? "").Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0)
            paragraphs.Append("<a:p><a:endParaRPr lang=\"en-GB\"/></a:p>");
        foreach (var line in lines)
            paragraphs.Append(Ox.Para(line));
        var xml = $"<p:notes {Ox.Ns}><p:cSld><p:spTree>{Ox.GroupHeader}"
                  + "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Slide Image Placeholder 1\"/><p:cNvSpPr><a:spLocks noGrp=\"1\" noRot=\"1\" noChangeAspect=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"sldImg\"/></p:nvPr></p:nvSpPr><p:spPr/></p:sp>"
                  + "<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"Notes Placeholder 2\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"body\" idx=\"1\"/></p:nvPr></p:nvSpPr>"
                  + $"<p:spPr/><p:txBody><a:bodyPr/><a:lstStyle/>{paragraphs}</p:txBody></p:sp>"
                  + "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:notes>";
        notesPart.NotesSlide = new P.NotesSlide(xml);
        notesPart.NotesSlide.Save();
    }
}

/// <summary>Creates a notes master when a template has none, so every deck can carry speaker notes.</summary>
internal static class NotesMasterFactory
{
    public static NotesMasterPart Ensure(PresentationPart pres)
    {
        if (pres.NotesMasterPart is { } existing)
            return existing;

        var part = pres.AddNewPart<NotesMasterPart>();
        var themeXml = pres.SlideMasterParts.First().ThemePart?.Theme?.OuterXml;
        var theme = part.AddNewPart<ThemePart>();
        theme.Theme = themeXml is not null
            ? new DocumentFormat.OpenXml.Drawing.Theme(themeXml)
            : new DocumentFormat.OpenXml.Drawing.Theme(ThemeBuilder.Xml("Notes", "000000", "FFFFFF", "44546A", "E7E6E6",
                new[] { "4472C4", "ED7D31", "A5A5A5", "FFC000", "5B9BD5", "70AD47" }, "Calibri", "Calibri"));
        theme.Theme.Save();
        part.NotesMaster = new P.NotesMaster(Xml());
        part.NotesMaster.Save();

        var presentation = pres.Presentation!;
        presentation.NotesMasterIdList ??= new P.NotesMasterIdList();
        presentation.NotesMasterIdList.RemoveAllChildren();
        presentation.NotesMasterIdList.Append(new P.NotesMasterId { Id = pres.GetIdOfPart(part) });
        presentation.NotesSize ??= new P.NotesSize { Cx = 6858000, Cy = 9144000 };
        return part;
    }

    public static string Xml()
    {
        static string Ph(int id, string name, string type, int? idx, long x, long y, long cx, long cy, string align, string anchor, int size, string text) =>
            $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{name}\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"{type}\" sz=\"quarter\"{(idx is { } i ? $" idx=\"{i}\"" : "")}/></p:nvPr></p:nvSpPr>"
            + $"<p:spPr>{Ox.Xfrm(x, y, cx, cy)}<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr>"
            + $"<p:txBody><a:bodyPr vert=\"horz\" lIns=\"91440\" tIns=\"45720\" rIns=\"91440\" bIns=\"45720\" rtlCol=\"0\" anchor=\"{anchor}\"/><a:lstStyle><a:lvl1pPr algn=\"{align}\"><a:defRPr sz=\"{size}\"/></a:lvl1pPr></a:lstStyle>{text}</p:txBody></p:sp>";

        var levels = new StringBuilder();
        for (var i = 1; i <= 9; i++)
            levels.Append($"<a:lvl{i}pPr marL=\"{(i - 1) * 457200}\" algn=\"l\" defTabSz=\"914400\" rtl=\"0\" eaLnBrk=\"1\" latinLnBrk=\"0\" hangingPunct=\"1\"><a:defRPr sz=\"1200\" kern=\"1200\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill><a:latin typeface=\"+mn-lt\"/><a:ea typeface=\"+mn-ea\"/><a:cs typeface=\"+mn-cs\"/></a:defRPr></a:lvl{i}pPr>");

        return $"<p:notesMaster {Ox.Ns}><p:cSld><p:bg><p:bgRef idx=\"1001\"><a:schemeClr val=\"bg1\"/></p:bgRef></p:bg><p:spTree>{Ox.GroupHeader}"
               + Ph(2, "Header Placeholder 1", "hdr", null, 0, 0, 2971800, 458788, "l", "t", 1200, Ox.Para(""))
               + Ph(3, "Date Placeholder 2", "dt", 1, 3884613, 0, 2971800, 458788, "r", "t", 1200, Ox.Para(""))
               + "<p:sp><p:nvSpPr><p:cNvPr id=\"4\" name=\"Slide Image Placeholder 3\"/><p:cNvSpPr><a:spLocks noGrp=\"1\" noRot=\"1\" noChangeAspect=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"sldImg\" idx=\"2\"/></p:nvPr></p:nvSpPr>"
               + $"<p:spPr>{Ox.Xfrm(685800, 1143000, 5486400, 3086100)}<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:noFill/><a:ln w=\"12700\"><a:solidFill><a:prstClr val=\"black\"/></a:solidFill></a:ln></p:spPr>"
               + "<p:txBody><a:bodyPr vert=\"horz\" lIns=\"91440\" tIns=\"45720\" rIns=\"91440\" bIns=\"45720\" rtlCol=\"0\" anchor=\"ctr\"/><a:lstStyle/><a:p><a:endParaRPr lang=\"en-GB\"/></a:p></p:txBody></p:sp>"
               + "<p:sp><p:nvSpPr><p:cNvPr id=\"5\" name=\"Notes Placeholder 4\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"body\" sz=\"quarter\" idx=\"3\"/></p:nvPr></p:nvSpPr>"
               + $"<p:spPr>{Ox.Xfrm(685800, 4400550, 5486400, 3600450)}<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr>"
               + "<p:txBody><a:bodyPr vert=\"horz\" lIns=\"91440\" tIns=\"45720\" rIns=\"91440\" bIns=\"45720\" rtlCol=\"0\"/><a:lstStyle/><a:p><a:pPr lvl=\"0\"/><a:r><a:rPr lang=\"en-GB\"/><a:t>Speaker notes</a:t></a:r></a:p></p:txBody></p:sp>"
               + Ph(6, "Footer Placeholder 5", "ftr", 4, 0, 8685213, 2971800, 458787, "l", "b", 1200, Ox.Para(""))
               + Ph(7, "Slide Number Placeholder 6", "sldNum", 5, 3884613, 8685213, 2971800, 458787, "r", "b", 1200,
                   "<a:p><a:fld id=\"{B6F15528-21DE-4FAA-801E-634DDDAF4B2B}\" type=\"slidenum\"><a:rPr lang=\"en-GB\"/><a:t>‹#›</a:t></a:fld><a:endParaRPr lang=\"en-GB\"/></a:p>")
               + "</p:spTree></p:cSld>"
               + "<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/>"
               + $"<p:notesStyle>{levels}</p:notesStyle></p:notesMaster>";
    }
}
