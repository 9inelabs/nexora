using System.Text;
using Nexora.Core.Model;

namespace Nexora.Core.Songs;

/// <summary>One song in the CCLI report: how many services it was projected in, and when last.</summary>
public sealed record CcliRow(string Title, string Author, string Ccli, int Times, string LastUsed);

/// <summary>
/// The song usage report for CCLI Copyright Reporting. Each song counts once per day it went on screen,
/// which is what CCLI asks for under "Digital" (projected) use.
/// </summary>
public static class CcliReport
{
    /// <summary>Songs used on or after <paramref name="fromDate"/> (yyyy-MM-dd, "" for all), most used first.</summary>
    public static IReadOnlyList<CcliRow> Rows(IEnumerable<SongUse> uses, string fromDate) => uses
        .Where(u => string.CompareOrdinal(u.Date, fromDate) >= 0)
        .GroupBy(u => u.SongId)
        .Select(g =>
        {
            var last = g.OrderBy(x => x.Date, StringComparer.Ordinal).Last();
            return new CcliRow(last.Title, last.Author, last.Ccli, g.Select(x => x.Date).Distinct().Count(), last.Date);
        })
        .OrderByDescending(r => r.Times).ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase)
        .ToList();

    private static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    /// <summary>
    /// The totals, laid out like CCLI's reporting form: song number first, then the counts per kind of use.
    /// NEXORA only projects, so Print, Record and Translate stay 0 for the church to fill in if needed.
    /// </summary>
    public static string Csv(IReadOnlyList<CcliRow> rows, string licence, string period)
    {
        var sb = new StringBuilder();
        sb.Append("CCLI Song Number,Title,Author,Digital,Print,Record,Translate,Last used\r\n");
        foreach (var r in rows.OrderBy(r => string.IsNullOrWhiteSpace(r.Ccli)).ThenByDescending(r => r.Times))
            sb.Append($"{Q(r.Ccli)},{Q(r.Title)},{Q(r.Author)},{r.Times},0,0,0,{r.LastUsed}\r\n");
        sb.Append("\r\n");
        sb.Append($"{Q("CCLI licence")},{Q(licence)}\r\n");
        sb.Append($"{Q("Period")},{Q(period)}\r\n");
        sb.Append($"{Q("Songs without a CCLI number")},{rows.Count(r => string.IsNullOrWhiteSpace(r.Ccli))}\r\n");
        return sb.ToString();
    }

    /// <summary>Every day each song was used, for checking the totals against the service records.</summary>
    public static string DetailCsv(IEnumerable<SongUse> uses, string fromDate)
    {
        var sb = new StringBuilder("Date,CCLI Song Number,Title,Author\r\n");
        foreach (var u in uses.Where(u => string.CompareOrdinal(u.Date, fromDate) >= 0)
                     .OrderBy(u => u.Date, StringComparer.Ordinal).ThenBy(u => u.Title, StringComparer.OrdinalIgnoreCase))
            sb.Append($"{u.Date},{Q(u.Ccli)},{Q(u.Title)},{Q(u.Author)}\r\n");
        return sb.ToString();
    }
}
