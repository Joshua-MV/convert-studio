using System.Globalization;
using System.Net;
using System.Text;
using ConvertStudio.Core.Conversion;
using ConvertStudio.Core.History;

namespace ConvertStudio.Core.Reports;

/// <summary>Exports conversion history as CSV or a self-contained HTML report (Premium).</summary>
public static class ReportExporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string ToCsv(IEnumerable<HistoryEntry> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Date,Status,Source file,Source format,Output file,Output format,Original size (bytes),Output size (bytes),Saved (%),Settings,Duration (s),Output folder");
        foreach (var e in entries)
        {
            sb.AppendJoin(',',
                Cell(e.CompletedAt.ToString("yyyy-MM-dd HH:mm:ss", Inv)),
                Cell(e.Status.ToString()),
                Cell(e.SourceName),
                Cell(e.SourceFormat),
                Cell(e.OutputName ?? ""),
                Cell(e.TargetFormat),
                Cell(e.SourceSize.ToString(Inv)),
                Cell(e.OutputSize?.ToString(Inv) ?? ""),
                Cell(SavedPercent(e)?.ToString("0.0", Inv) ?? ""),
                Cell(e.Settings ?? ""),
                Cell(e.DurationSeconds.ToString("0.0", Inv)),
                Cell(e.OutputFolder ?? ""));
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public static string ToHtml(IReadOnlyList<HistoryEntry> entries, DateTimeOffset generatedAt)
    {
        var completed = entries.Where(e => e.Status == HistoryStatus.Completed && e.OutputSize is not null).ToList();
        var totalIn = completed.Sum(e => e.SourceSize);
        var totalOut = completed.Sum(e => e.OutputSize!.Value);
        var sb = new StringBuilder();
        sb.Append("""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>Convert Studio report</title><style>
            body{font-family:"Segoe UI Variable","Segoe UI",sans-serif;margin:40px;color:#1f1e1c;background:#faf9f7}
            h1{font-weight:600;font-size:24px;margin:0 0 4px}p.sub{color:#6b6762;margin:0 0 24px}
            .kpis{display:flex;gap:32px;margin-bottom:28px}.kpi b{display:block;font-size:22px;font-weight:600}.kpi span{color:#6b6762;font-size:13px}
            table{border-collapse:collapse;width:100%;font-size:13px;background:#fff}th,td{text-align:left;padding:8px 10px;border-bottom:1px solid #e8e5e0}
            th{font-weight:600;color:#6b6762}td.n{text-align:right;font-variant-numeric:tabular-nums}.failed{color:#a33a2a}
            </style></head><body>
            """);
        sb.Append(CultureInfo.InvariantCulture, $"<h1>Conversion report</h1><p class=\"sub\">Generated {Enc(generatedAt.ToString("d MMMM yyyy, HH:mm", Inv))} · {entries.Count} conversions</p>");
        sb.Append("<div class=\"kpis\">");
        sb.Append(CultureInfo.InvariantCulture, $"<div class=\"kpi\"><b>{completed.Count}</b><span>Completed</span></div>");
        sb.Append(CultureInfo.InvariantCulture, $"<div class=\"kpi\"><b>{Enc(ConversionPlanner.FormatSize(totalIn))}</b><span>Original size</span></div>");
        sb.Append(CultureInfo.InvariantCulture, $"<div class=\"kpi\"><b>{Enc(ConversionPlanner.FormatSize(totalOut))}</b><span>Output size</span></div>");
        if (totalIn > 0)
            sb.Append(CultureInfo.InvariantCulture, $"<div class=\"kpi\"><b>{(1 - (double)totalOut / totalIn) * 100:0.0}%</b><span>Overall change</span></div>");
        sb.Append("</div><table><thead><tr><th>Date</th><th>Source</th><th>Output</th><th>Format</th><th class=n>Original</th><th class=n>Output</th><th class=n>Saved</th><th>Status</th></tr></thead><tbody>");
        foreach (var e in entries)
        {
            var saved = SavedPercent(e);
            sb.Append(CultureInfo.InvariantCulture,
                $"<tr><td>{Enc(e.CompletedAt.ToString("yyyy-MM-dd HH:mm", Inv))}</td><td>{Enc(e.SourceName)}</td><td>{Enc(e.OutputName ?? "—")}</td>" +
                $"<td>{Enc(e.SourceFormat)} → {Enc(e.TargetFormat)}</td><td class=n>{Enc(ConversionPlanner.FormatSize(e.SourceSize))}</td>" +
                $"<td class=n>{Enc(e.OutputSize is long o ? ConversionPlanner.FormatSize(o) : "—")}</td><td class=n>{(saved is double s ? s.ToString("0.0", Inv) + "%" : "—")}</td>" +
                $"<td class=\"{(e.Status == HistoryStatus.Failed ? "failed" : "")}\">{Enc(e.Status.ToString())}</td></tr>");
        }
        sb.Append("</tbody></table></body></html>");
        return sb.ToString();
    }

    public static double? SavedPercent(HistoryEntry e) =>
        e.OutputSize is long o && e.SourceSize > 0 && e.Status == HistoryStatus.Completed ? (1 - (double)o / e.SourceSize) * 100 : null;

    /// <summary>Quotes a CSV cell and neutralises spreadsheet formula injection (=, +, -, @, tab, CR).</summary>
    internal static string Cell(string value)
    {
        if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static string Enc(string s) => WebUtility.HtmlEncode(s);
}
