using System.Text;

namespace ZavaDeckStudio.Core.Pptx;

/// <summary>Builds a DrawingML theme part (colour scheme, font scheme, format scheme).</summary>
internal static class ThemeBuilder
{
    public static string Xml(string name, string dk1, string lt1, string dk2, string lt2, IReadOnlyList<string> accents,
        string majorFont, string minorFont, string? hlink = null, string? folHlink = null)
    {
        static string C(string tag, string hex) => $"<a:{tag}><a:srgbClr val=\"{hex}\"/></a:{tag}>";
        var colors = new StringBuilder();
        colors.Append(C("dk1", dk1)).Append(C("lt1", lt1)).Append(C("dk2", dk2)).Append(C("lt2", lt2));
        for (var i = 0; i < 6; i++)
            colors.Append(C($"accent{i + 1}", accents[i]));
        colors.Append(C("hlink", hlink ?? accents[1])).Append(C("folHlink", folHlink ?? dk2));

        string Font(string tag, string face) =>
            $"<a:{tag}><a:latin typeface=\"{Ox.Esc(face)}\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:{tag}>";

        const string fills =
            "<a:fillStyleLst>"
            + "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>"
            + "<a:solidFill><a:schemeClr val=\"phClr\"><a:tint val=\"60000\"/></a:schemeClr></a:solidFill>"
            + "<a:gradFill rotWithShape=\"1\"><a:gsLst><a:gs pos=\"0\"><a:schemeClr val=\"phClr\"><a:tint val=\"96000\"/></a:schemeClr></a:gs><a:gs pos=\"100000\"><a:schemeClr val=\"phClr\"><a:shade val=\"82000\"/></a:schemeClr></a:gs></a:gsLst><a:lin ang=\"5400000\" scaled=\"0\"/></a:gradFill>"
            + "</a:fillStyleLst>";
        const string lines =
            "<a:lnStyleLst>"
            + "<a:ln w=\"9525\" cap=\"flat\" cmpd=\"sng\" algn=\"ctr\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:prstDash val=\"solid\"/><a:miter lim=\"800000\"/></a:ln>"
            + "<a:ln w=\"12700\" cap=\"flat\" cmpd=\"sng\" algn=\"ctr\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:prstDash val=\"solid\"/><a:miter lim=\"800000\"/></a:ln>"
            + "<a:ln w=\"19050\" cap=\"flat\" cmpd=\"sng\" algn=\"ctr\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:prstDash val=\"solid\"/><a:miter lim=\"800000\"/></a:ln>"
            + "</a:lnStyleLst>";
        const string effects =
            "<a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle>"
            + "<a:effectStyle><a:effectLst><a:outerShdw blurRad=\"57150\" dist=\"19050\" dir=\"5400000\" algn=\"ctr\" rotWithShape=\"0\"><a:srgbClr val=\"000000\"><a:alpha val=\"63000\"/></a:srgbClr></a:outerShdw></a:effectLst></a:effectStyle></a:effectStyleLst>";
        const string backgrounds =
            "<a:bgFillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>"
            + "<a:solidFill><a:schemeClr val=\"phClr\"><a:tint val=\"95000\"/><a:satMod val=\"170000\"/></a:schemeClr></a:solidFill>"
            + "<a:gradFill rotWithShape=\"1\"><a:gsLst><a:gs pos=\"0\"><a:schemeClr val=\"phClr\"><a:tint val=\"93000\"/></a:schemeClr></a:gs><a:gs pos=\"100000\"><a:schemeClr val=\"phClr\"><a:shade val=\"80000\"/></a:schemeClr></a:gs></a:gsLst><a:lin ang=\"5400000\" scaled=\"0\"/></a:gradFill>"
            + "</a:bgFillStyleLst>";

        return $"<a:theme xmlns:a=\"{Ox.A}\" name=\"{Ox.Esc(name)}\"><a:themeElements>"
               + $"<a:clrScheme name=\"{Ox.Esc(name)}\">{colors}</a:clrScheme>"
               + $"<a:fontScheme name=\"{Ox.Esc(name)}\">{Font("majorFont", majorFont)}{Font("minorFont", minorFont)}</a:fontScheme>"
               + $"<a:fmtScheme name=\"{Ox.Esc(name)}\">{fills}{lines}{effects}{backgrounds}</a:fmtScheme>"
               + "</a:themeElements><a:objectDefaults/><a:extraClrSchemeLst/></a:theme>";
    }
}
