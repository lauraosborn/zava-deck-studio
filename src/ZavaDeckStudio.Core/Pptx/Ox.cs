using System.Globalization;
using System.Security;
using System.Text;

namespace ZavaDeckStudio.Core.Pptx;

/// <summary>Small helpers that build DrawingML / PresentationML fragments as strings.</summary>
internal static class Ox
{
    public const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    public const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public const string P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    public const string Ns = "xmlns:a=\"" + A + "\" xmlns:r=\"" + R + "\" xmlns:p=\"" + P + "\"";

    public const long SlideWidth = 12192000;
    public const long SlideHeight = 6858000;

    public static long In(double inches) => (long)Math.Round(inches * 914400);

    public static string Esc(string? text) => SecurityElement.Escape(text ?? "") ?? "";

    private static string I(long v) => v.ToString(CultureInfo.InvariantCulture);

    // ---------- colour
    public static string Srgb(string hex, int? alpha = null, int? lumMod = null, int? lumOff = null) =>
        $"<a:srgbClr val=\"{hex.TrimStart('#').ToUpperInvariant()}\">{Mods(alpha, lumMod, lumOff)}</a:srgbClr>";

    public static string Scheme(string name, int? alpha = null, int? lumMod = null, int? lumOff = null) =>
        $"<a:schemeClr val=\"{name}\">{Mods(alpha, lumMod, lumOff)}</a:schemeClr>";

    private static string Mods(int? alpha, int? lumMod, int? lumOff)
    {
        var sb = new StringBuilder();
        if (lumMod is { } m) sb.Append($"<a:lumMod val=\"{m * 1000}\"/>");
        if (lumOff is { } o) sb.Append($"<a:lumOff val=\"{o * 1000}\"/>");
        if (alpha is { } a) sb.Append($"<a:alpha val=\"{a * 1000}\"/>");
        return sb.ToString();
    }

    public static string Solid(string color) => $"<a:solidFill>{color}</a:solidFill>";

    public const string NoFill = "<a:noFill/>";

    /// <summary>Linear gradient; angle in degrees (0 = left to right, 90 = top to bottom).</summary>
    public static string Linear(double angle, params (int Pos, string Color)[] stops)
    {
        var sb = new StringBuilder("<a:gradFill flip=\"none\" rotWithShape=\"1\"><a:gsLst>");
        foreach (var (pos, color) in stops)
            sb.Append($"<a:gs pos=\"{pos * 1000}\">{color}</a:gs>");
        sb.Append($"</a:gsLst><a:lin ang=\"{(int)(angle * 60000)}\" scaled=\"0\"/></a:gradFill>");
        return sb.ToString();
    }

    public static string Radial(params (int Pos, string Color)[] stops)
    {
        var sb = new StringBuilder("<a:gradFill flip=\"none\" rotWithShape=\"1\"><a:gsLst>");
        foreach (var (pos, color) in stops)
            sb.Append($"<a:gs pos=\"{pos * 1000}\">{color}</a:gs>");
        sb.Append("</a:gsLst><a:path path=\"circle\"><a:fillToRect l=\"50000\" t=\"50000\" r=\"50000\" b=\"50000\"/></a:path></a:gradFill>");
        return sb.ToString();
    }

    public const string NoLine = "<a:ln><a:noFill/></a:ln>";

    public static string Line(string color, double widthPt, string? dash = null) =>
        $"<a:ln w=\"{(int)(widthPt * 12700)}\">{Solid(color)}{(dash is null ? "" : $"<a:prstDash val=\"{dash}\"/>")}</a:ln>";

    // ---------- text
    public static string RPr(int? size = null, bool? bold = null, bool? italic = null, string? color = null,
        string? font = null, int? spacing = null, string? cap = null, string tag = "a:rPr")
    {
        var attrs = new StringBuilder(" lang=\"en-GB\"");
        if (size is { } s) attrs.Append($" sz=\"{s}\"");
        if (bold is { } b) attrs.Append($" b=\"{(b ? 1 : 0)}\"");
        if (italic is { } it) attrs.Append($" i=\"{(it ? 1 : 0)}\"");
        if (cap is not null) attrs.Append($" cap=\"{cap}\"");
        if (spacing is { } sp) attrs.Append($" spc=\"{sp}\"");
        attrs.Append(" dirty=\"0\"");
        var children = new StringBuilder();
        if (color is not null) children.Append(Solid(color));
        if (font is not null) children.Append($"<a:latin typeface=\"{Esc(font)}\"/>");
        return children.Length == 0 ? $"<{tag}{attrs}/>" : $"<{tag}{attrs}>{children}</{tag}>";
    }

    public static string Run(string text, string? rPr = null) =>
        $"<a:r>{rPr ?? RPr()}<a:t>{Esc(text)}</a:t></a:r>";

    public static string Para(string text, string? pPr = null, string? rPr = null) =>
        text.Length == 0
            ? $"<a:p>{pPr}<a:endParaRPr lang=\"en-GB\" dirty=\"0\"/></a:p>"
            : $"<a:p>{pPr}{Run(text, rPr)}</a:p>";

    public static string PPr(string? align = null, int? marL = null, int? indent = null, int? level = null,
        int? spaceBeforePt = null, int? lineSpacingPct = null, bool noBullet = false, string? inner = null)
    {
        var attrs = new StringBuilder();
        if (marL is { } m) attrs.Append($" marL=\"{m}\"");
        if (indent is { } i) attrs.Append($" indent=\"{i}\"");
        if (level is { } l && l > 0) attrs.Append($" lvl=\"{l}\"");
        if (align is not null) attrs.Append($" algn=\"{align}\"");
        var children = new StringBuilder();
        if (lineSpacingPct is { } ls) children.Append($"<a:lnSpc><a:spcPct val=\"{ls * 1000}\"/></a:lnSpc>");
        if (spaceBeforePt is { } sb) children.Append($"<a:spcBef><a:spcPts val=\"{sb * 100}\"/></a:spcBef>");
        if (noBullet) children.Append("<a:buNone/>");
        if (inner is not null) children.Append(inner);
        return children.Length == 0 ? $"<a:pPr{attrs}/>" : $"<a:pPr{attrs}>{children}</a:pPr>";
    }

    /// <summary>A list-style level (a:lvlNpPr).</summary>
    public static string Level(int level, int size, string color, string font = "+mn-lt", bool bold = false,
        string? bulletChar = null, string? bulletColor = null, int marL = 0, int indent = 0, int spaceBeforePt = 0,
        int lineSpacingPct = 100, string align = "l", string? cap = null, int? spacing = null, bool italic = false,
        string? autoNumber = null)
    {
        var bullet = bulletChar is not null
            ? $"{(bulletColor is null ? "" : $"<a:buClr>{bulletColor}</a:buClr>")}<a:buSzPct val=\"100000\"/><a:buFont typeface=\"Arial\" panose=\"020B0604020202020204\"/><a:buChar char=\"{Esc(bulletChar)}\"/>"
            : autoNumber is not null
                ? $"{(bulletColor is null ? "" : $"<a:buClr>{bulletColor}</a:buClr>")}<a:buSzPct val=\"100000\"/><a:buFont typeface=\"+mj-lt\"/><a:buAutoNum type=\"{autoNumber}\"/>"
                : "<a:buNone/>";
        var capAttr = cap is null ? "" : $" cap=\"{cap}\"";
        var spcAttr = spacing is null ? "" : $" spc=\"{spacing}\"";
        return $"<a:lvl{level}pPr marL=\"{marL}\" indent=\"{indent}\" algn=\"{align}\" defTabSz=\"914400\" rtl=\"0\" eaLnBrk=\"1\" latinLnBrk=\"0\" hangingPunct=\"1\">"
               + $"<a:lnSpc><a:spcPct val=\"{lineSpacingPct * 1000}\"/></a:lnSpc><a:spcBef><a:spcPts val=\"{spaceBeforePt * 100}\"/></a:spcBef>"
               + bullet
               + $"<a:defRPr sz=\"{size}\" b=\"{(bold ? 1 : 0)}\" i=\"{(italic ? 1 : 0)}\" kern=\"1200\"{capAttr}{spcAttr}>{Solid(color)}<a:latin typeface=\"{font}\"/><a:ea typeface=\"+mn-ea\"/><a:cs typeface=\"+mn-cs\"/></a:defRPr>"
               + $"</a:lvl{level}pPr>";
    }

    public static string BodyPr(string anchor = "t", double insetIn = 0, string autofit = "<a:normAutofit/>", bool wrap = true, string? extra = null)
    {
        var inset = In(insetIn);
        return $"<a:bodyPr vert=\"horz\" wrap=\"{(wrap ? "square" : "none")}\" lIns=\"{inset}\" tIns=\"{inset}\" rIns=\"{inset}\" bIns=\"{inset}\" rtlCol=\"0\" anchor=\"{anchor}\"{extra}>{autofit}</a:bodyPr>";
    }

    // ---------- shapes
    public static string Xfrm(long x, long y, long cx, long cy, int rotation = 0, bool flipH = false) =>
        $"<a:xfrm{(rotation != 0 ? $" rot=\"{rotation * 60000}\"" : "")}{(flipH ? " flipH=\"1\"" : "")}><a:off x=\"{I(x)}\" y=\"{I(y)}\"/><a:ext cx=\"{I(cx)}\" cy=\"{I(cy)}\"/></a:xfrm>";

    /// <summary>A decorative preset shape. <paramref name="userDrawn"/> marks layout/master artwork.</summary>
    public static string Shape(int id, string name, long x, long y, long cx, long cy, string prst, string fill,
        string? line = null, string? text = null, string? adjust = null, int rotation = 0, bool flipH = false,
        bool userDrawn = true, string? bodyPr = null)
    {
        var tx = text is null
            ? ""
            : $"<p:txBody>{bodyPr ?? BodyPr("ctr", 0.05, "")}<a:lstStyle/>{text}</p:txBody>";
        return $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{Esc(name)}\"/><p:cNvSpPr/><p:nvPr{(userDrawn ? " userDrawn=\"1\"" : "")}/></p:nvSpPr>"
               + $"<p:spPr>{Xfrm(x, y, cx, cy, rotation, flipH)}<a:prstGeom prst=\"{prst}\"><a:avLst>{adjust}</a:avLst></a:prstGeom>{fill}{line ?? NoLine}</p:spPr>{tx}</p:sp>";
    }

    public static string TextBox(int id, string name, long x, long y, long cx, long cy, string paragraphs,
        string? bodyPr = null, bool userDrawn = true, string fill = NoFill)
    {
        return $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{Esc(name)}\"/><p:cNvSpPr txBox=\"1\"/><p:nvPr{(userDrawn ? " userDrawn=\"1\"" : "")}/></p:nvSpPr>"
               + $"<p:spPr>{Xfrm(x, y, cx, cy)}<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>{fill}</p:spPr>"
               + $"<p:txBody>{bodyPr ?? BodyPr("t", 0, "<a:noAutofit/>")}<a:lstStyle/>{paragraphs}</p:txBody></p:sp>";
    }

    /// <summary>A placeholder on a layout or master, with optional custom prompt text.</summary>
    public static string Placeholder(int id, string name, string? type, int? idx, long x, long y, long cx, long cy,
        string bodyPr, string levels, string prompt, string? size = null)
    {
        var ph = new StringBuilder("<p:ph");
        if (type is not null) ph.Append($" type=\"{type}\"");
        if (size is not null) ph.Append($" sz=\"{size}\"");
        if (idx is { } i) ph.Append($" idx=\"{i}\"");
        var custom = type is "body" or "obj" or null || type == "subTitle" ? " hasCustomPrompt=\"1\"" : "";
        if (type is "title" or "ctrTitle" or "dt" or "ftr" or "sldNum")
            custom = "";
        ph.Append(custom).Append("/>");
        var text = type is "sldNum"
            ? "<a:p><a:fld id=\"{B6F15528-21DE-4FAA-801E-634DDDAF4B2B}\" type=\"slidenum\"><a:rPr lang=\"en-GB\"/><a:t>‹#›</a:t></a:fld><a:endParaRPr lang=\"en-GB\"/></a:p>"
            : Para(prompt);
        return $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{Esc(name)}\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr>{ph}</p:nvPr></p:nvSpPr>"
               + $"<p:spPr>{Xfrm(x, y, cx, cy)}</p:spPr><p:txBody>{bodyPr}<a:lstStyle>{levels}</a:lstStyle>{text}</p:txBody></p:sp>";
    }

    public const string GroupHeader =
        "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>"
        + "<p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>";

    public static string Background(string fill) => $"<p:bg><p:bgPr>{fill}<a:effectLst/></p:bgPr></p:bg>";
}
