using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using static ZavaDeckStudio.Core.Pptx.Ox;
using D = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;

namespace ZavaDeckStudio.Core.Pptx;

/// <summary>
/// Generates the pre-loaded Zava PowerPoint templates: a real theme, slide master, twelve named slide layouts
/// with placeholders and custom prompts, a notes master and showcase sample slides. The output opens in
/// PowerPoint like any corporate template (View > Slide Master shows every layout).
/// </summary>
public static class TemplateForge
{
    public static readonly string[] LayoutNames =
    {
        "Title Slide", "Agenda", "Section Header", "Title and Content", "Content with Highlight", "Comparison", "Key Stat",
        "Three Cards", "Process", "Statement", "Closing", "Title Only", "Blank"
    };

    // Shared content grid, in inches.
    private const double L = 0.7, W = 11.93, TitleY = 0.45, TitleH = 1.1, BodyY = 1.75, BodyH = 4.85, FooterY = 6.93;

    /// <summary>Creates the template with showcase sample slides that demonstrate every layout.</summary>
    public static void Create(ZavaTemplateSpec spec, string path)
    {
        var bare = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"zava-bare-{Guid.NewGuid():N}.pptx");
        try
        {
            CreateBare(spec, bare);
            var template = TemplateInfo.Load(bare);
            if (!template.IsUsable)
                throw new InvalidOperationException(template.Error);
            if (File.Exists(path))
                File.SetAttributes(path, FileAttributes.Normal);
            PptxDeckWriter.Write(TemplateShowcase.Plan(spec), template, path);
            using var doc = PresentationDocument.Open(path, true);
            var props = doc.PackageProperties;
            props.Title = spec.Name;
            props.Subject = spec.Tagline;
            props.Description = spec.Description;
            props.Category = spec.BestFor;
            props.Keywords = "Zava; PowerPoint template; Zava Deck Studio; Built by Surface AI Factory";
            props.Creator = "Zava";
            props.LastModifiedBy = "Zava Deck Studio template forge";
        }
        finally
        {
            File.Delete(bare);
        }
    }

    /// <summary>Creates the template package (theme, master, layouts, notes master) with no slides.</summary>
    public static void CreateBare(ZavaTemplateSpec spec, string path)
    {
        using var doc = PresentationDocument.Create(path, PresentationDocumentType.Presentation);
        var pres = doc.AddPresentationPart();

        var master = pres.AddNewPart<SlideMasterPart>("rId1");
        var theme = master.AddNewPart<ThemePart>("rId100");
        theme.Theme = new D.Theme(ThemeBuilder.Xml(spec.Name, spec.Dk1, spec.Lt1, spec.Dk2, spec.Lt2, spec.Accents, spec.MajorFont, spec.MinorFont));
        theme.Theme.Save();
        pres.AddPart(theme, "rId2");

        var layoutIds = new List<(string RelId, uint Id)>();
        uint nextId = 2147483649;
        for (var i = 0; i < LayoutNames.Length; i++)
        {
            var relId = $"rId{i + 1}";
            var layoutPart = master.AddNewPart<SlideLayoutPart>(relId);
            layoutPart.SlideLayout = new P.SlideLayout(LayoutXml(spec, LayoutNames[i]));
            layoutPart.SlideLayout.Save();
            layoutPart.AddPart(master, "rId1");
            layoutIds.Add((relId, nextId++));
        }
        master.SlideMaster = new P.SlideMaster(MasterXml(spec, layoutIds));
        master.SlideMaster.Save();

        var notesMaster = pres.AddNewPart<NotesMasterPart>("rId3");
        var notesTheme = notesMaster.AddNewPart<ThemePart>("rId1");
        notesTheme.Theme = new D.Theme(ThemeBuilder.Xml($"{spec.Name} Notes", "000000", "FFFFFF", spec.Dk2, "F2F2F2", spec.Accents, spec.MajorFont, spec.MinorFont));
        notesTheme.Theme.Save();
        notesMaster.NotesMaster = new P.NotesMaster(NotesMasterFactory.Xml());
        notesMaster.NotesMaster.Save();

        var presProps = pres.AddNewPart<PresentationPropertiesPart>("rId4");
        presProps.PresentationProperties = new P.PresentationProperties($"<p:presentationPr {Ns}/>");
        presProps.PresentationProperties.Save();
        var viewProps = pres.AddNewPart<ViewPropertiesPart>("rId5");
        viewProps.ViewProperties = new P.ViewProperties(
            $"<p:viewPr {Ns}><p:normalViewPr><p:restoredLeft sz=\"15620\"/><p:restoredTop sz=\"94660\"/></p:normalViewPr>"
            + "<p:slideViewPr><p:cSldViewPr snapToGrid=\"0\"><p:cViewPr varScale=\"1\"><p:scale><a:sx n=\"100\" d=\"100\"/><a:sy n=\"100\" d=\"100\"/></p:scale><p:origin x=\"0\" y=\"0\"/></p:cViewPr><p:guideLst/></p:cSldViewPr></p:slideViewPr>"
            + "<p:gridSpacing cx=\"76200\" cy=\"76200\"/></p:viewPr>");
        viewProps.ViewProperties.Save();
        var tableStyles = pres.AddNewPart<TableStylesPart>("rId6");
        tableStyles.TableStyleList = new D.TableStyleList($"<a:tblStyleLst xmlns:a=\"{A}\" def=\"{{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}}\"/>");
        tableStyles.TableStyleList.Save();

        var defaultLevels = new StringBuilder("<a:defPPr><a:defRPr lang=\"en-GB\"/></a:defPPr>");
        for (var i = 1; i <= 9; i++)
            defaultLevels.Append($"<a:lvl{i}pPr marL=\"{(i - 1) * 457200}\" algn=\"l\" defTabSz=\"914400\" rtl=\"0\" eaLnBrk=\"1\" latinLnBrk=\"0\" hangingPunct=\"1\"><a:defRPr sz=\"1800\" kern=\"1200\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill><a:latin typeface=\"+mn-lt\"/><a:ea typeface=\"+mn-ea\"/><a:cs typeface=\"+mn-cs\"/></a:defRPr></a:lvl{i}pPr>");

        pres.Presentation = new P.Presentation(
            $"<p:presentation {Ns} saveSubsetFonts=\"1\">"
            + "<p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rId1\"/></p:sldMasterIdLst>"
            + "<p:notesMasterIdLst><p:notesMasterId r:id=\"rId3\"/></p:notesMasterIdLst>"
            + $"<p:sldSz cx=\"{SlideWidth}\" cy=\"{SlideHeight}\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/>"
            + $"<p:defaultTextStyle>{defaultLevels}</p:defaultTextStyle></p:presentation>");
        pres.Presentation.Save();

        var app = doc.AddExtendedFilePropertiesPart();
        app.Properties = new DocumentFormat.OpenXml.ExtendedProperties.Properties(
            new DocumentFormat.OpenXml.ExtendedProperties.Application("Zava Deck Studio"),
            new DocumentFormat.OpenXml.ExtendedProperties.Company("Zava"),
            new DocumentFormat.OpenXml.ExtendedProperties.PresentationFormat("Widescreen"));
        app.Properties.Save();

        doc.PackageProperties.Title = spec.Name;
        doc.PackageProperties.Creator = "Zava";
    }

    // ------------------------------------------------------------------ master

    private static string MasterXml(ZavaTemplateSpec s, List<(string RelId, uint Id)> layouts)
    {
        var id = 2;
        var sb = new StringBuilder();
        sb.Append(Placeholder(id++, "Title Placeholder 1", "title", null, In(L), In(TitleY), In(W), In(TitleH),
            BodyPr("t", 0, "<a:normAutofit/>"), "", "Click to edit the title"));
        sb.Append(Placeholder(id++, "Text Placeholder 2", "body", 1, In(L), In(BodyY), In(W), In(BodyH),
            BodyPr("t", 0, "<a:normAutofit/>"), "",
            "Click to edit text")
            .Replace("<a:p><a:r><a:rPr lang=\"en-GB\" dirty=\"0\"/><a:t>Click to edit text</a:t></a:r></a:p>",
                "<a:p><a:pPr lvl=\"0\"/><a:r><a:rPr lang=\"en-GB\"/><a:t>Click to edit text</a:t></a:r></a:p><a:p><a:pPr lvl=\"1\"/><a:r><a:rPr lang=\"en-GB\"/><a:t>Second level</a:t></a:r></a:p>"));
        sb.Append(Placeholder(id++, "Date Placeholder 3", "dt", 10, In(8.2), In(FooterY), In(3.2), In(0.32),
            BodyPr("ctr", 0, ""), Level(1, 1000, Scheme("tx2"), align: "r"), "", "half"));
        sb.Append(FooterPlaceholders(ref id));
        sb.Append(Brand(ref id, L, FooterY + 0.04, 1.0, Solid(Scheme("accent1")), Scheme("bg1"), Scheme("tx1")));
        sb.Append(ContentMotif(s, ref id));

        var layoutList = string.Concat(layouts.Select(l => $"<p:sldLayoutId id=\"{l.Id}\" r:id=\"{l.RelId}\"/>"));
        var clrMap = s.DarkContent
            ? "<p:clrMap bg1=\"dk1\" tx1=\"lt1\" bg2=\"dk2\" tx2=\"lt2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/>"
            : "<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/>";

        var body = new StringBuilder();
        body.Append(Level(1, 2000, Scheme("tx1"), "+mn-lt", bulletChar: s.BulletChar, bulletColor: Scheme("accent1"), marL: 342900, indent: -342900, spaceBeforePt: 12, lineSpacingPct: 100));
        body.Append(Level(2, 1700, Scheme("tx2"), "+mn-lt", bulletChar: "–", bulletColor: Scheme("accent1"), marL: 685800, indent: -285750, spaceBeforePt: 4));
        body.Append(Level(3, 1500, Scheme("tx2"), "+mn-lt", bulletChar: "•", bulletColor: Scheme("tx2"), marL: 1028700, indent: -228600, spaceBeforePt: 3));
        body.Append(Level(4, 1400, Scheme("tx2"), "+mn-lt", bulletChar: "–", bulletColor: Scheme("tx2"), marL: 1371600, indent: -228600, spaceBeforePt: 3));
        body.Append(Level(5, 1400, Scheme("tx2"), "+mn-lt", bulletChar: "•", bulletColor: Scheme("tx2"), marL: 1714500, indent: -228600, spaceBeforePt: 3));

        var title = Level(1, s.TitleSize, Scheme("tx1"), "+mj-lt", lineSpacingPct: 90);
        var other = "<a:defPPr><a:defRPr lang=\"en-GB\"/></a:defPPr>" + Level(1, 1800, Scheme("tx1"), "+mn-lt");

        return $"<p:sldMaster {Ns}><p:cSld name=\"{TemplateInfo.ZavaMasterName}\">{Background(Solid(Srgb(s.ContentBackground)))}<p:spTree>{GroupHeader}{sb}</p:spTree></p:cSld>"
               + clrMap
               + $"<p:sldLayoutIdLst>{layoutList}</p:sldLayoutIdLst>"
               + "<p:hf hdr=\"0\" dt=\"0\"/>"
               + $"<p:txStyles><p:titleStyle>{title}</p:titleStyle><p:bodyStyle>{body}</p:bodyStyle><p:otherStyle>{other}</p:otherStyle></p:txStyles></p:sldMaster>";
    }

    /// <summary>Artwork shown on ordinary content slides (from the master).</summary>
    private static string ContentMotif(ZavaTemplateSpec s, ref int id, bool includeTitleMarker = true)
    {
        switch (s.Motif)
        {
            case TemplateMotif.Midnight:
                return Shape(id++, "Glow", In(10.3), In(-2.7), In(5.6), In(5.6), "ellipse",
                           Radial((0, Scheme("accent1", 16)), (100, Scheme("accent1", 0))))
                       + (includeTitleMarker ? Shape(id++, "Title Marker", In(0.42), In(0.55), In(0.06), In(0.42), "rect", Solid(Scheme("accent1"))) : "");
            case TemplateMotif.Daylight:
                return includeTitleMarker ? Shape(id++, "Title Marker", In(L), In(0.3), In(0.55), In(0.06), "rect", Solid(Scheme("accent1"))) : "";
            case TemplateMotif.Horizon:
                return Shape(id++, "Horizon Strip", 0, 0, SlideWidth, In(0.1), "rect",
                    Linear(0, (0, Srgb(s.FeatureBackground)), (55, Scheme("accent1")), (100, Scheme("accent3"))));
            default:
                return Shape(id++, "Leaf Circle", In(11.75), In(6.15), In(2.6), In(2.6), "ellipse", Solid(Scheme("accent6", 28)))
                       + (includeTitleMarker ? Shape(id++, "Title Marker", In(0.36), In(0.62), In(0.2), In(0.2), "teardrop", Solid(Scheme("accent1"))) : "");
        }
    }

    private static string Brand(ref int id, double x, double y, double scale, string markFill, string markText, string wordColor)
    {
        var mark = Shape(id++, "Zava Brand Mark", In(x), In(y), In(0.24 * scale), In(0.24 * scale), "roundRect", markFill, NoLine,
            Para("Z", PPr("ctr"), RPr((int)(1050 * scale), true, color: markText, font: "Segoe UI Black")),
            "<a:gd name=\"adj\" fmla=\"val 22000\"/>", bodyPr: BodyPr("ctr", 0, "<a:noAutofit/>"));
        var word = TextBox(id++, "Zava Wordmark", In(x + 0.32 * scale), In(y - 0.03 * scale), In(1.3 * scale), In(0.3 * scale),
            Para("ZAVA", PPr("l"), RPr((int)(1050 * scale), true, color: wordColor, font: "Segoe UI Semibold", spacing: (int)(300 * scale))),
            BodyPr("ctr", 0, "<a:noAutofit/>"));
        return mark + word;
    }

    private static string FooterPlaceholders(ref int id) =>
        Placeholder(id++, "Footer Placeholder", "ftr", 11, In(1.75), In(FooterY), In(6.0), In(0.32),
            BodyPr("ctr", 0, ""), Level(1, 1000, Scheme("tx2"), align: "l"), "", "quarter")
        + Placeholder(id++, "Slide Number Placeholder", "sldNum", 12, In(11.63), In(FooterY), In(1.0), In(0.32),
            BodyPr("ctr", 0, ""), Level(1, 1000, Scheme("tx2"), align: "r"), "", "quarter");

    // ------------------------------------------------------------------ layouts

    private static string LayoutXml(ZavaTemplateSpec s, string name)
    {
        var id = 2;
        var shapes = new StringBuilder();
        string? background = null;
        var showMaster = true;
        var darkFeature = false;
        string type;

        switch (name)
        {
            case "Title Slide":
                type = "title";
                showMaster = false;
                darkFeature = s.Motif != TemplateMotif.Daylight;
                background = s.Motif == TemplateMotif.Daylight ? Background(Solid(Srgb(s.ContentBackground))) : Background(FeatureFill(s));
                shapes.Append(TitleSlide(s, ref id));
                break;
            case "Section Header":
                type = "secHead";
                showMaster = false;
                darkFeature = true;
                background = Background(FeatureFill(s));
                shapes.Append(FeatureArt(s, ref id, compact: true));
                shapes.Append(Placeholder(id++, "Section Number", "body", 1, In(0.9), In(1.35), In(5.0), In(1.8),
                    BodyPr("b", 0, "<a:noAutofit/>"), Level(1, 9600, HeroAccent(s), s.NumberFont, lineSpacingPct: 85), "01"));
                shapes.Append(Placeholder(id++, "Title", "title", null, In(0.9), In(3.3), In(10.4), In(1.55),
                    BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 4400, Scheme("tx1"), "+mj-lt", lineSpacingPct: 90), "Section title"));
                shapes.Append(Placeholder(id++, "Section Summary", "body", 20, In(0.9), In(4.95), In(10.0), In(0.9),
                    BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 1600, Scheme("tx2"), "+mn-lt"), "What this part covers", "quarter"));
                shapes.Append(Brand(ref id, 0.9, FooterY + 0.04, 1.0, Solid(BrandMarkFill(s)), BrandMarkText(s), Scheme("tx1")));
                break;
            case "Agenda":
                type = "obj";
                shapes.Append(TitlePlaceholder(ref id, s));
                shapes.Append(Placeholder(id++, "Agenda Items", "body", 1, In(L), In(1.9), In(7.4), In(4.6),
                    BodyPr("t", 0, "<a:normAutofit/>"),
                    Level(1, 2200, Scheme("tx1"), "+mn-lt", autoNumber: "arabicPeriod", bulletColor: Scheme("accent1"), marL: 571500, indent: -571500, spaceBeforePt: 16),
                    "Agenda item"));
                shapes.Append(AgendaArt(s, ref id));
                shapes.Append(FooterPlaceholders(ref id));
                break;
            case "Title and Content":
                type = "obj";
                shapes.Append(TitlePlaceholder(ref id, s));
                shapes.Append(Placeholder(id++, "Content Placeholder", null, 1, In(L), In(BodyY), In(W), In(BodyH),
                    BodyPr("t", 0, "<a:normAutofit/>"), BulletLevels(s, 2400, 2000, 14), "Click to add text"));
                shapes.Append(FooterPlaceholders(ref id));
                break;
            case "Content with Highlight":
                type = "obj";
                shapes.Append(TitlePlaceholder(ref id, s));
                shapes.Append(Placeholder(id++, "Content Placeholder", null, 1, In(L), In(BodyY), In(7.35), In(BodyH),
                    BodyPr("t", 0, "<a:normAutofit/>"), BulletLevels(s, 2400, 2000, 14), "Click to add text"));
                shapes.Append(Card(s, ref id, "Highlight Panel", 8.6, BodyY, 4.03, BodyH));
                shapes.Append(Shape(id++, "Highlight Accent", In(8.95), In(BodyY + 0.4), In(0.5), In(0.07), "rect", Solid(Scheme("accent1"))));
                shapes.Append(TextBox(id++, "Highlight Label", In(8.95), In(BodyY + 0.55), In(3.3), In(0.4),
                    Para("KEY MESSAGE", PPr("l"), RPr(1100, true, color: Scheme("tx2"), font: "+mn-lt", spacing: 300)), BodyPr("t", 0, "<a:noAutofit/>")));
                shapes.Append(Placeholder(id++, "Key Message", "body", 20, In(8.95), In(BodyY + 1.1), In(3.35), In(3.45),
                    BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 2200, Scheme("tx1"), "+mj-lt", lineSpacingPct: 110), "The one thing to remember from this slide", "quarter"));
                shapes.Append(FooterPlaceholders(ref id));
                break;
            case "Comparison":
                type = "twoTxTwoObj";
                shapes.Append(TitlePlaceholder(ref id, s));
                shapes.Append(Card(s, ref id, "Panel Left", L, BodyY, 5.8, BodyH));
                shapes.Append(Card(s, ref id, "Panel Right", 6.83, BodyY, 5.8, BodyH));
                shapes.Append(Shape(id++, "Panel Left Accent", In(L + 0.35), In(BodyY + 0.32), In(0.5), In(0.07), "rect", Solid(Scheme("tx2"))));
                shapes.Append(Shape(id++, "Panel Right Accent", In(7.18), In(BodyY + 0.32), In(0.5), In(0.07), "rect", Solid(Scheme("accent1"))));
                shapes.Append(Placeholder(id++, "Left Heading", "body", 1, In(1.05), In(2.2), In(5.1), In(0.6),
                    BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 2000, Scheme("tx2"), "+mj-lt"), "Today", "quarter"));
                shapes.Append(Placeholder(id++, "Left Points", null, 2, In(1.05), In(2.95), In(5.1), In(3.4),
                    BodyPr("t", 0, "<a:normAutofit/>"), BulletLevels(s, 1800, 1500), "Points", "half"));
                shapes.Append(Placeholder(id++, "Right Heading", "body", 3, In(7.18), In(2.2), In(5.1), In(0.6),
                    BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 2000, Scheme("accent1"), "+mj-lt"), "A better way", "quarter"));
                shapes.Append(Placeholder(id++, "Right Points", null, 4, In(7.18), In(2.95), In(5.1), In(3.4),
                    BodyPr("t", 0, "<a:normAutofit/>"), BulletLevels(s, 1800, 1500), "Points", "half"));
                shapes.Append(Shape(id++, "Arrow Badge", In(6.34), In(3.85), In(0.66), In(0.66), "ellipse", Solid(Scheme("accent1")), NoLine,
                    Para("→", PPr("ctr"), RPr(1800, true, color: Scheme("bg1"), font: "Segoe UI")), bodyPr: BodyPr("ctr", 0, "<a:noAutofit/>")));
                shapes.Append(FooterPlaceholders(ref id));
                break;
            case "Key Stat":
                type = "obj";
                shapes.Append(TitlePlaceholder(ref id, s));
                if (s.Motif == TemplateMotif.Midnight)
                    shapes.Append(Shape(id++, "Stat Glow", In(-0.5), In(1.1), In(5.4), In(4.8), "ellipse", Radial((0, Scheme("accent1", 22)), (100, Scheme("accent1", 0)))));
                shapes.Append(Placeholder(id++, "Key Figure", "body", 20, In(L), In(1.75), In(6.0), In(2.6),
                    BodyPr("b", 0, "<a:normAutofit/>"), Level(1, 11500, Scheme("accent1"), "+mj-lt", lineSpacingPct: 85), "40%"));
                shapes.Append(Shape(id++, "Figure Marker", In(L), In(4.6), In(0.07), In(0.6), "rect", Solid(Scheme("accent1"))));
                shapes.Append(Placeholder(id++, "Figure Label", "body", 21, In(0.98), In(4.52), In(5.6), In(1.4),
                    BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 2200, Scheme("tx1"), "+mn-lt"), "What the figure means", "quarter"));
                shapes.Append(Card(s, ref id, "Support Panel", 7.0, BodyY, 5.63, BodyH));
                shapes.Append(Placeholder(id++, "Supporting Points", "body", 22, In(7.4), In(2.15), In(4.85), In(4.1),
                    BodyPr("t", 0, "<a:normAutofit/>"), BulletLevels(s, 1800, 1500), "Supporting point", "half"));
                shapes.Append(FooterPlaceholders(ref id));
                break;
            case "Three Cards":
                type = "obj";
                shapes.Append(TitlePlaceholder(ref id, s));
                for (var i = 0; i < 3; i++)
                {
                    var x = L + i * 4.065;
                    const double y = 1.85, w = 3.8, h = 4.55;
                    shapes.Append(Card(s, ref id, $"Card {i + 1}", x, y, w, h));
                    shapes.Append(Shape(id++, $"Card {i + 1} Accent", In(x + 0.35), In(y + 0.4), In(0.5), In(0.07), "rect", Solid(Scheme($"accent{i + 1}"))));
                    shapes.Append(TextBox(id++, $"Card {i + 1} Number", In(x + 0.35), In(y + 0.55), In(1.2), In(0.4),
                        Para($"0{i + 1}", PPr("l"), RPr(1400, true, color: Scheme("tx2"), font: "+mn-lt", spacing: 100)), BodyPr("t", 0, "<a:noAutofit/>")));
                    shapes.Append(Placeholder(id++, $"Card {i + 1} Heading", "body", 20 + i * 2, In(x + 0.35), In(y + 1.05), In(w - 0.7), In(0.95),
                        BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 2000, Scheme("tx1"), "+mj-lt", lineSpacingPct: 95), "Card heading", "quarter"));
                    shapes.Append(Placeholder(id++, $"Card {i + 1} Text", "body", 21 + i * 2, In(x + 0.35), In(y + 2.05), In(w - 0.7), In(2.25),
                        BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 1500, Scheme("tx2"), "+mn-lt", lineSpacingPct: 105), "A short explanation", "quarter"));
                }
                shapes.Append(FooterPlaceholders(ref id));
                break;
            case "Process":
                type = "obj";
                shapes.Append(TitlePlaceholder(ref id, s));
                for (var i = 0; i < 4; i++)
                {
                    var x = L + i * 3.06;
                    if (i < 3)
                        shapes.Append(Shape(id++, $"Connector {i + 1}", In(x + 0.84), In(2.4), In(3.06 - 0.98), 0, "line", "", Line(Scheme("tx2", 60), 1.25, "dash")));
                    shapes.Append(Shape(id++, $"Step {i + 1} Badge", In(x), In(2.05), In(0.7), In(0.7), "ellipse", Solid(Scheme("accent1")), NoLine,
                        Para($"{i + 1}", PPr("ctr"), RPr(2000, true, color: Scheme("bg1"), font: "+mj-lt")), bodyPr: BodyPr("ctr", 0, "<a:noAutofit/>")));
                    shapes.Append(Placeholder(id++, $"Step {i + 1} Heading", "body", 20 + i * 2, In(x), In(3.0), In(2.75), In(0.85),
                        BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 1800, Scheme("tx1"), "+mj-lt", lineSpacingPct: 95), "Step", "quarter"));
                    shapes.Append(Placeholder(id++, $"Step {i + 1} Text", "body", 21 + i * 2, In(x), In(3.9), In(2.75), In(2.6),
                        BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 1400, Scheme("tx2"), "+mn-lt", lineSpacingPct: 105), "What happens in this step", "quarter"));
                }
                shapes.Append(FooterPlaceholders(ref id));
                break;
            case "Statement":
                type = "obj";
                showMaster = false;
                background = Background(Solid(Srgb(s.ContentBackground)));
                shapes.Append(ContentMotif(s, ref id, includeTitleMarker: false));
                shapes.Append(Brand(ref id, L, FooterY + 0.04, 1.0, Solid(Scheme("accent1")), Scheme("bg1"), Scheme("tx1")));
                shapes.Append(TextBox(id++, "Quote Mark", In(0.7), In(0.75), In(1.6), In(1.9),
                    Para("“", PPr("l"), RPr(16000, true, color: Scheme("accent1", 45), font: "Georgia")), BodyPr("t", 0, "<a:noAutofit/>")));
                shapes.Append(Placeholder(id++, "Label", "title", null, In(2.35), In(1.3), In(9.6), In(0.5),
                    BodyPr("b", 0, "<a:normAutofit/>"), Level(1, 1400, Scheme("accent1"), "+mn-lt", bold: true, cap: "all", spacing: 300), "The big idea"));
                shapes.Append(Placeholder(id++, "Statement", "body", 20, In(2.35), In(1.95), In(9.6), In(3.4),
                    BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 4000, Scheme("tx1"), s.StatementFont, lineSpacingPct: 100, italic: s.StatementItalic), "One memorable sentence"));
                shapes.Append(Placeholder(id++, "Attribution", "body", 21, In(2.35), In(5.5), In(9.6), In(0.5),
                    BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 1600, Scheme("tx2"), "+mn-lt"), "Attribution", "quarter"));
                shapes.Append(FooterPlaceholders(ref id));
                break;
            case "Closing":
                type = "obj";
                showMaster = false;
                darkFeature = true;
                background = Background(FeatureFill(s));
                shapes.Append(FeatureArt(s, ref id, compact: false));
                shapes.Append(Placeholder(id++, "Title", "title", null, In(0.9), In(1.3), In(7.4), In(1.75),
                    BodyPr("b", 0, "<a:normAutofit/>"), Level(1, 4400, Scheme("tx1"), "+mj-lt", lineSpacingPct: 90), "Thank you"));
                shapes.Append(Placeholder(id++, "Closing Message", "body", 20, In(0.9), In(3.2), In(7.2), In(1.0),
                    BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 2000, Scheme("tx2"), "+mn-lt"), "One sentence that sums up the talk", "quarter"));
                shapes.Append(Placeholder(id++, "Next Steps", "body", 1, In(0.9), In(4.35), In(7.2), In(2.2),
                    BodyPr("t", 0, "<a:normAutofit/>"),
                    Level(1, 1800, Scheme("tx1"), "+mn-lt", bulletChar: "›", bulletColor: HeroAccent(s), marL: 342900, indent: -342900, spaceBeforePt: 10),
                    "Next step"));
                shapes.Append(Brand(ref id, 0.9, FooterY + 0.04, 1.0, Solid(BrandMarkFill(s)), BrandMarkText(s), Scheme("tx1")));
                break;
            case "Title Only":
                type = "titleOnly";
                shapes.Append(TitlePlaceholder(ref id, s));
                shapes.Append(FooterPlaceholders(ref id));
                break;
            default:
                type = "blank";
                shapes.Append(FooterPlaceholders(ref id));
                break;
        }

        var mapping = darkFeature && !s.DarkContent
            ? "<p:clrMapOvr><a:overrideClrMapping bg1=\"dk1\" tx1=\"lt1\" bg2=\"dk2\" tx2=\"lt2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/></p:clrMapOvr>"
            : "<p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>";
        return $"<p:sldLayout {Ns} type=\"{type}\" preserve=\"1\"{(showMaster ? "" : " showMasterSp=\"0\"")}>"
               + $"<p:cSld name=\"{Esc(name)}\">{background}<p:spTree>{GroupHeader}{shapes}</p:spTree></p:cSld>{mapping}</p:sldLayout>";
    }

    private static string TitlePlaceholder(ref int id, ZavaTemplateSpec s) =>
        Placeholder(id++, "Title", "title", null, In(L), In(TitleY), In(W), In(TitleH),
            BodyPr("t", 0, "<a:normAutofit/>"), Level(1, s.TitleSize, Scheme("tx1"), "+mj-lt", lineSpacingPct: 90), "Click to add title");

    private static string BulletLevels(ZavaTemplateSpec s, int size1, int size2, int spaceBefore = 10) =>
        Level(1, size1, Scheme("tx1"), "+mn-lt", bulletChar: s.BulletChar, bulletColor: Scheme("accent1"), marL: 342900, indent: -342900, spaceBeforePt: spaceBefore)
        + Level(2, size2, Scheme("tx2"), "+mn-lt", bulletChar: "–", bulletColor: Scheme("accent1"), marL: 685800, indent: -285750, spaceBeforePt: 4);

    private static string Card(ZavaTemplateSpec s, ref int id, string name, double x, double y, double w, double h)
    {
        var (prst, adjust) = s.Motif switch
        {
            TemplateMotif.Horizon => ("rect", ""),
            TemplateMotif.Grove => ("roundRect", "<a:gd name=\"adj\" fmla=\"val 7000\"/>"),
            TemplateMotif.Daylight => ("roundRect", "<a:gd name=\"adj\" fmla=\"val 3500\"/>"),
            _ => ("roundRect", "<a:gd name=\"adj\" fmla=\"val 2500\"/>"),
        };
        var line = s.Motif == TemplateMotif.Daylight ? Line(Srgb("E7DED2"), 0.75) : NoLine;
        return Shape(id++, name, In(x), In(y), In(w), In(h), prst, Solid(Scheme(s.CardFill)), line, adjust: adjust);
    }

    private static string FeatureFill(ZavaTemplateSpec s) =>
        s.FeatureBackground2 is { } second
            ? Linear(35, (0, Srgb(s.FeatureBackground)), (100, Srgb(second)))
            : Solid(Srgb(s.FeatureBackground));

    /// <summary>Accent used for eyebrows and numbers on dark bookend slides.</summary>
    private static string HeroAccent(ZavaTemplateSpec s) => s.Motif switch
    {
        TemplateMotif.Midnight => Scheme("accent1"),
        TemplateMotif.Daylight => Scheme("tx2"),
        _ => Scheme("accent2"),
    };

    private static string BrandMarkFill(ZavaTemplateSpec s) => s.Motif switch
    {
        TemplateMotif.Daylight => Scheme("tx1"),
        TemplateMotif.Midnight => Scheme("accent1"),
        _ => Scheme("accent2"),
    };

    private static string BrandMarkText(ZavaTemplateSpec s) => s.Motif switch
    {
        TemplateMotif.Daylight => Scheme("accent1"),
        _ => Srgb(s.Dk1),
    };

    private static string TitleSlide(ZavaTemplateSpec s, ref int id)
    {
        var sb = new StringBuilder();
        if (s.Motif == TemplateMotif.Daylight)
        {
            sb.Append(Shape(id++, "Coral Panel", 0, 0, In(4.75), SlideHeight, "rect", Solid(Scheme("accent1"))));
            sb.Append(Shape(id++, "Ring Large", In(-2.2), In(4.9), In(5.0), In(5.0), "ellipse", NoFill, Line(Scheme("bg1", 45), 1.5)));
            sb.Append(Shape(id++, "Ring Small", In(2.85), In(3.05), In(1.3), In(1.3), "ellipse", NoFill, Line(Scheme("bg1", 40), 1.25)));
            sb.Append(Shape(id++, "Dot", In(3.75), In(2.75), In(0.22), In(0.22), "ellipse", Solid(Scheme("bg1"))));
            sb.Append(Brand(ref id, L, 0.85, 1.5, Solid(Scheme("bg1")), Scheme("accent1"), Scheme("bg1")));
            sb.Append(Placeholder(id++, "Eyebrow", "body", 20, In(L), In(1.5), In(3.7), In(0.45),
                BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 1300, Scheme("bg1"), "+mn-lt", bold: true, cap: "all", spacing: 300), "Customer briefing", "quarter"));
            sb.Append(Placeholder(id++, "Title", "ctrTitle", null, In(5.4), In(1.55), In(7.3), In(3.0),
                BodyPr("b", 0, "<a:normAutofit/>"), Level(1, s.HeroTitleSize, Scheme("tx1"), "+mj-lt", lineSpacingPct: 90, italic: s.HeroTitleItalic), "Presentation title"));
            sb.Append(Placeholder(id++, "Subtitle", "subTitle", 1, In(5.4), In(4.8), In(7.0), In(1.1),
                BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 2000, Scheme("tx2"), "+mn-lt"), "Subtitle"));
            sb.Append(Placeholder(id++, "Presenter and Date", "body", 21, In(5.4), In(6.45), In(7.0), In(0.42),
                BodyPr("ctr", 0, "<a:normAutofit/>"), Level(1, 1200, Scheme("tx2"), "+mn-lt"), "Zava  |  Date", "quarter"));
            return sb.ToString();
        }

        sb.Append(FeatureArt(s, ref id, compact: false));
        sb.Append(Brand(ref id, 0.9, 0.85, 1.5, Solid(BrandMarkFill(s)), BrandMarkText(s), Scheme("tx1")));
        sb.Append(Placeholder(id++, "Eyebrow", "body", 20, In(0.9), In(2.1), In(8.0), In(0.45),
            BodyPr("b", 0, "<a:normAutofit/>"), Level(1, 1400, HeroAccent(s), "+mn-lt", bold: true, cap: "all", spacing: 300), "Customer briefing", "quarter"));
        sb.Append(Placeholder(id++, "Title", "ctrTitle", null, In(0.9), In(2.6), In(8.5), In(1.75),
            BodyPr("t", 0, "<a:normAutofit/>"), Level(1, s.HeroTitleSize, Scheme("tx1"), "+mj-lt", lineSpacingPct: 90), "Presentation title"));
        sb.Append(Placeholder(id++, "Subtitle", "subTitle", 1, In(0.9), In(4.5), In(7.8), In(1.0),
            BodyPr("t", 0, "<a:normAutofit/>"), Level(1, 2000, Scheme("tx2"), "+mn-lt"), "Subtitle"));
        sb.Append(Placeholder(id++, "Presenter and Date", "body", 21, In(0.9), In(6.45), In(8.0), In(0.42),
            BodyPr("ctr", 0, "<a:normAutofit/>"), Level(1, 1200, Scheme("tx2"), "+mn-lt"), "Zava  |  Date", "quarter"));
        return sb.ToString();
    }

    /// <summary>Motif artwork for dark bookend slides (title, section, closing).</summary>
    private static string FeatureArt(ZavaTemplateSpec s, ref int id, bool compact)
    {
        var k = compact ? 0.75 : 1.0;
        var sb = new StringBuilder();
        switch (s.Motif)
        {
            case TemplateMotif.Midnight:
                sb.Append(Shape(id++, "Glow Primary", In(6.9 + (1 - k) * 3), In(-1.9), In(8.6 * k), In(8.6 * k), "ellipse",
                    Radial((0, Scheme("accent1", 42)), (55, Scheme("accent1", 10)), (100, Scheme("accent1", 0)))));
                sb.Append(Shape(id++, "Glow Secondary", In(9.6), In(3.9), In(5.4 * k), In(5.4 * k), "ellipse",
                    Radial((0, Scheme("accent2", 34)), (100, Scheme("accent2", 0)))));
                sb.Append(Shape(id++, "Orbit Ring", In(8.4), In(0.7), In(3.6 * k), In(3.6 * k), "ellipse", NoFill, Line(Scheme("accent1", 45), 1)));
                sb.Append(Shape(id++, "Orbit Dot", In(8.4 + 3.6 * k * 0.85), In(0.7 + 3.6 * k * 0.12), In(0.16), In(0.16), "ellipse", Solid(Scheme("accent1"))));
                break;
            case TemplateMotif.Daylight:
                sb.Append(Shape(id++, "Ring Large", In(8.6), In(2.3), In(6.4 * k), In(6.4 * k), "ellipse", NoFill, Line(Scheme("tx1", 40), 1.5)));
                sb.Append(Shape(id++, "Disc", In(10.4), In(0.9), In(2.1 * k), In(2.1 * k), "ellipse", Solid(Scheme("tx1", 18))));
                sb.Append(Shape(id++, "Dot", In(9.75), In(3.1), In(0.24), In(0.24), "ellipse", Solid(Scheme("tx1"))));
                break;
            case TemplateMotif.Horizon:
                sb.Append(Shape(id++, "Horizon Arc 1", In(4.8), In(3.4), In(12.5 * k), In(12.5 * k), "ellipse", Solid(Scheme("tx1", 6))));
                sb.Append(Shape(id++, "Horizon Arc 2", In(6.8), In(4.6), In(10.0 * k), In(10.0 * k), "ellipse", Solid(Scheme("tx1", 7))));
                sb.Append(Shape(id++, "Horizon Arc 3", In(8.8), In(5.8), In(7.6 * k), In(7.6 * k), "ellipse", Solid(Scheme("tx1", 9))));
                sb.Append(Shape(id++, "Sun", In(10.8), In(1.1), In(1.0 * k), In(1.0 * k), "ellipse", Solid(Scheme("accent2"))));
                break;
            default:
                sb.Append(Shape(id++, "Canopy", In(8.6), In(2.9), In(6.3 * k), In(6.3 * k), "ellipse", Solid(Scheme("accent6", 35))));
                sb.Append(Shape(id++, "Seed", In(10.9), In(4.9), In(2.3 * k), In(2.3 * k), "ellipse", Solid(Scheme("accent2", 90))));
                sb.Append(Shape(id++, "Leaf Glow", In(9.3), In(-1.4), In(3.6 * k), In(3.6 * k), "ellipse", Solid(Scheme("accent1", 55))));
                sb.Append(Shape(id++, "Leaf", In(8.05), In(2.15), In(0.55), In(0.55), "teardrop", Solid(Scheme("accent2"))));
                break;
        }
        return sb.ToString();
    }

    private static string AgendaArt(ZavaTemplateSpec s, ref int id)
    {
        var sb = new StringBuilder();
        const double x = 8.75, y = 1.9, w = 3.88, h = 4.6;
        sb.Append(s.Motif == TemplateMotif.Horizon
            ? Shape(id++, "Agenda Panel", In(x), In(y), In(w), In(h), "rect", Linear(35, (0, Srgb(s.FeatureBackground)), (100, Srgb(s.FeatureBackground2 ?? s.FeatureBackground))))
            : Card(s, ref id, "Agenda Panel", x, y, w, h));
        switch (s.Motif)
        {
            case TemplateMotif.Midnight:
                sb.Append(Shape(id++, "Agenda Glow", In(x + 0.4), In(y + 0.6), In(3.1), In(3.1), "ellipse", Radial((0, Scheme("accent1", 40)), (100, Scheme("accent1", 0)))));
                sb.Append(Shape(id++, "Agenda Ring", In(x + 0.95), In(y + 1.15), In(2.0), In(2.0), "ellipse", NoFill, Line(Scheme("accent1", 70), 1)));
                break;
            case TemplateMotif.Daylight:
                sb.Append(Shape(id++, "Agenda Disc", In(x + 0.75), In(y + 0.9), In(2.4), In(2.4), "ellipse", Solid(Scheme("accent1"))));
                sb.Append(Shape(id++, "Agenda Ring", In(x + 0.45), In(y + 0.6), In(3.0), In(3.0), "ellipse", NoFill, Line(Scheme("accent1", 50), 1)));
                break;
            case TemplateMotif.Horizon:
                sb.Append(Shape(id++, "Agenda Arc", In(x + 0.45), In(y + 1.15), In(3.0), In(3.0), "ellipse", Solid(Srgb("FFFFFF", 10))));
                sb.Append(Shape(id++, "Agenda Arc Inner", In(x + 0.95), In(y + 1.65), In(2.0), In(2.0), "ellipse", Solid(Srgb("FFFFFF", 12))));
                sb.Append(Shape(id++, "Agenda Sun", In(x + 2.6), In(y + 0.5), In(0.8), In(0.8), "ellipse", Solid(Scheme("accent2"))));
                break;
            default:
                sb.Append(Shape(id++, "Agenda Canopy", In(x + 0.55), In(y + 0.8), In(2.8), In(2.8), "ellipse", Solid(Scheme("accent6", 45))));
                sb.Append(Shape(id++, "Agenda Seed", In(x + 2.3), In(y + 2.65), In(1.0), In(1.0), "ellipse", Solid(Scheme("accent2"))));
                sb.Append(Shape(id++, "Agenda Leaf", In(x + 0.75), In(y + 0.7), In(0.45), In(0.45), "teardrop", Solid(Scheme("accent1"))));
                break;
        }
        return sb.ToString();
    }
}
