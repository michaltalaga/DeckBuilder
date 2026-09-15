using System.Text;

namespace DeckBuilder.Core.Csv;

/// <summary>A parsed delimited file: a header row and data rows of equal or shorter length.</summary>
public sealed class CsvTable
{
    public CsvTable(string[] header, List<string[]> rows, char delimiter)
    {
        Header = header;
        Rows = rows;
        Delimiter = delimiter;
    }

    public string[] Header { get; }
    public List<string[]> Rows { get; }
    public char Delimiter { get; }

    /// <summary>Index of the first header matching one of the names (case-insensitive, trimmed), or -1.</summary>
    public int IndexOf(params string[] names)
    {
        foreach (var name in names)
        {
            for (var i = 0; i < Header.Length; i++)
                if (string.Equals(Header[i].Trim(), name, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    public bool Has(params string[] names) => IndexOf(names) >= 0;

    public static string Get(string[] row, int index)
        => index >= 0 && index < row.Length ? row[index].Trim() : "";
}

/// <summary>Minimal RFC 4180 parser with delimiter detection; tolerant of a BOM, CRLF and ragged rows.</summary>
public static class CsvParser
{
    public static CsvTable Parse(string text)
    {
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var delimiter = DetectDelimiter(text);
        var records = ReadRecords(text, delimiter);
        var header = records.Count > 0 ? records[0] : [];
        var rows = new List<string[]>(Math.Max(0, records.Count - 1));
        for (var i = 1; i < records.Count; i++)
        {
            var r = records[i];
            if (r.Length == 1 && r[0].Length == 0) continue; // blank line
            rows.Add(r);
        }
        return new CsvTable(header, rows, delimiter);
    }

    public static char DetectDelimiter(string text)
    {
        var end = text.IndexOf('\n');
        var line = end < 0 ? text : text[..end];
        int commas = 0, semis = 0, tabs = 0;
        var quoted = false;
        foreach (var ch in line)
        {
            if (ch == '"') quoted = !quoted;
            if (quoted) continue;
            switch (ch)
            {
                case ',': commas++; break;
                case ';': semis++; break;
                case '\t': tabs++; break;
            }
        }
        if (tabs > commas && tabs > semis) return '\t';
        if (semis > commas) return ';';
        return ',';
    }

    private static List<string[]> ReadRecords(string text, char delimiter)
    {
        var records = new List<string[]>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var i = 0;
        var fieldHadQuotes = false;

        while (i < text.Length)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i += 2;
                        continue;
                    }
                    inQuotes = false;
                    i++;
                    continue;
                }
                field.Append(ch);
                i++;
                continue;
            }

            if (ch == '"' && field.Length == 0 && !fieldHadQuotes)
            {
                inQuotes = true;
                fieldHadQuotes = true;
                i++;
                continue;
            }
            if (ch == delimiter)
            {
                fields.Add(field.ToString());
                field.Clear();
                fieldHadQuotes = false;
                i++;
                continue;
            }
            if (ch == '\r')
            {
                i++;
                continue;
            }
            if (ch == '\n')
            {
                fields.Add(field.ToString());
                records.Add(fields.ToArray());
                fields.Clear();
                field.Clear();
                fieldHadQuotes = false;
                i++;
                continue;
            }
            field.Append(ch);
            i++;
        }

        if (field.Length > 0 || fields.Count > 0 || fieldHadQuotes)
        {
            fields.Add(field.ToString());
            records.Add(fields.ToArray());
        }
        return records;
    }
}
