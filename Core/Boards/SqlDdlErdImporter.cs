using System.Text;
using System.Text.RegularExpressions;
using App.Core.Exceptions;

namespace App.Core.Boards;

public static partial class SqlDdlErdImporter
{
    public const int MaxSqlLength = 300_000;

    private static readonly string[] Palette = ["blue", "teal", "purple", "amber", "green"];

    public static ParsedDiagramSpec Parse(string sqlDdl)
    {
        if (string.IsNullOrWhiteSpace(sqlDdl))
        {
            throw new DomainValidationException(
                "SQL DDL must not be empty.",
                "Empty SQL DDL input"
            );
        }

        if (sqlDdl.Length > MaxSqlLength)
        {
            throw new DomainValidationException(
                $"SQL DDL exceeds maximum length of {MaxSqlLength:N0} characters.",
                "SQL DDL input too large"
            );
        }

        var cleaned = StripSqlComments(sqlDdl);
        var tables = new Dictionary<string, SqlTable>(StringComparer.OrdinalIgnoreCase);
        var tableOrder = new List<SqlTable>();
        var foreignKeys = new List<SqlForeignKey>();

        // 1. Parse CREATE TABLE statements with balanced paren scanning
        foreach (Match match in CreateTableHeaderRegex().Matches(cleaned))
        {
            var rawTableName = match.Groups[1].Value;
            var openParenIdx = match.Index + match.Length - 1;
            var closeParenIdx = FindMatchingCloseParen(cleaned, openParenIdx);
            if (closeParenIdx < 0)
            {
                continue;
            }

            var (normalizedFull, shortName) = NormalizeTableIdentifier(rawTableName);
            if (string.IsNullOrEmpty(shortName))
            {
                continue;
            }

            var body = cleaned[(openParenIdx + 1)..closeParenIdx];
            var table = new SqlTable(
                MermaidDiagramConverter.SanitizeSymbolicId($"tbl_{shortName}", "tbl"),
                shortName
            );

            ParseTableBody(body, table, foreignKeys);

            if (!tables.ContainsKey(normalizedFull))
            {
                tables[normalizedFull] = table;
                tables.TryAdd(shortName, table);
                tableOrder.Add(table);
            }
        }

        // 2. Parse ALTER TABLE ... ADD [CONSTRAINT ...] FOREIGN KEY (...) REFERENCES ...
        foreach (Match alterMatch in AlterTableFkRegex().Matches(cleaned))
        {
            var (_, sourceShort) = NormalizeTableIdentifier(alterMatch.Groups[1].Value);
            var fkCols = ParseColumnList(alterMatch.Groups[2].Value);
            var (_, refShort) = NormalizeTableIdentifier(alterMatch.Groups[3].Value);
            var firstFkCol = fkCols.FirstOrDefault() ?? "fk";

            if (tables.TryGetValue(sourceShort, out var srcTable))
            {
                foreach (var col in srcTable.Columns)
                {
                    if (
                        fkCols.Contains(col.Name, StringComparer.OrdinalIgnoreCase)
                        && !col.Keys.Contains("FK", StringComparer.OrdinalIgnoreCase)
                    )
                    {
                        col.Keys.Add("FK");
                    }
                }
            }

            foreignKeys.Add(new SqlForeignKey(sourceShort, firstFkCol, refShort));
        }

        if (tableOrder.Count == 0)
        {
            throw new DomainValidationException(
                "No valid CREATE TABLE statements were found in the SQL DDL.",
                "Invalid SQL DDL"
            );
        }

        // 3. Build ER table shapes
        var shapes = new List<DiagramShapeInput>();
        for (var i = 0; i < tableOrder.Count; i++)
        {
            var table = tableOrder[i];
            var formattedCols = table
                .Columns.Select(c =>
                {
                    var keyPrefix =
                        c.Keys.Count > 0 ? $"{string.Join(',', c.Keys)} " : string.Empty;
                    return string.IsNullOrEmpty(c.DataType)
                        ? $"{keyPrefix}{c.Name}"
                        : $"{keyPrefix}{c.Name}: {c.DataType}";
                })
                .ToList();

            shapes.Add(
                new DiagramShapeInput(
                    Id: table.Id,
                    Type: "er-table",
                    Color: Palette[i % Palette.Length],
                    ErTable: new ErTableSectionInput(
                        table.Name,
                        formattedCols.Count > 0 ? formattedCols : null
                    )
                )
            );
        }

        // 4. Build crow's-foot connectors (referenced parent -> child table)
        var connections = new List<DiagramConnectionInput>();
        var seenEdges = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var fk in foreignKeys)
        {
            if (
                !tables.TryGetValue(fk.ReferencedTable, out var parentTable)
                || !tables.TryGetValue(fk.SourceTable, out var childTable)
            )
            {
                continue;
            }

            var edgeKey = $"{parentTable.Id}->{childTable.Id}:{fk.ColumnName}";
            if (!seenEdges.Add(edgeKey))
            {
                continue;
            }

            var fkCol = childTable.Columns.FirstOrDefault(c =>
                string.Equals(c.Name, fk.ColumnName, StringComparison.OrdinalIgnoreCase)
            );
            var isNotNull = fkCol?.IsNotNull ?? false;
            var isUnique =
                fkCol is not null
                && (
                    fkCol.Keys.Contains("PK", StringComparer.OrdinalIgnoreCase)
                    || fkCol.Keys.Contains("UK", StringComparer.OrdinalIgnoreCase)
                );

            var endMarker = isUnique
                ? (isNotNull ? "crow-one" : "crow-zero-one")
                : (isNotNull ? "crow-many" : "crow-zero-many");

            connections.Add(
                new DiagramConnectionInput(
                    Id: $"fk_{connections.Count + 1}",
                    SourceShapeId: parentTable.Id,
                    TargetShapeId: childTable.Id,
                    Text: fk.ColumnName,
                    Routing: "orthogonal",
                    StartMarker: "crow-one",
                    EndMarker: endMarker
                )
            );
        }

        return new ParsedDiagramSpec(
            "erDiagram",
            DiagramLayoutMode.LeftToRight,
            [],
            shapes,
            connections
        );
    }

    private static void ParseTableBody(string body, SqlTable table, List<SqlForeignKey> foreignKeys)
    {
        var items = SplitTopLevelCommas(body);
        foreach (var rawItem in items)
        {
            var item = rawItem.Trim();
            if (string.IsNullOrWhiteSpace(item))
            {
                continue;
            }

            // Table-level PRIMARY KEY (...)
            var pkMatch = TablePrimaryKeyRegex().Match(item);
            if (pkMatch.Success)
            {
                var cols = ParseColumnList(pkMatch.Groups[1].Value);
                ApplyKeyToColumns(table, cols, "PK", setNotNull: true);
                continue;
            }

            // Table-level UNIQUE (...)
            var ukMatch = TableUniqueRegex().Match(item);
            if (ukMatch.Success)
            {
                var cols = ParseColumnList(ukMatch.Groups[1].Value);
                ApplyKeyToColumns(table, cols, "UK", setNotNull: false);
                continue;
            }

            // Table-level FOREIGN KEY (...) REFERENCES ...
            var fkMatch = TableForeignKeyRegex().Match(item);
            if (fkMatch.Success)
            {
                var cols = ParseColumnList(fkMatch.Groups[1].Value);
                var (_, refShort) = NormalizeTableIdentifier(fkMatch.Groups[2].Value);
                ApplyKeyToColumns(table, cols, "FK", setNotNull: false);
                foreignKeys.Add(
                    new SqlForeignKey(table.Name, cols.FirstOrDefault() ?? "fk", refShort)
                );
                continue;
            }

            // Skip CHECK / EXCLUDE / INDEX / KEY / SPATIAL / FULLTEXT constraints
            if (NonColumnClauseRegex().IsMatch(item))
            {
                continue;
            }

            // Column definition
            var colMatch = ColumnDefRegex().Match(item);
            if (!colMatch.Success)
            {
                continue;
            }

            var colName = UnquoteIdentifier(colMatch.Groups[1].Value);
            var rest = colMatch.Groups[2].Value.Trim();
            var dataType = ExtractColumnDataType(rest);

            var col = new SqlColumn(colName, dataType);
            if (InlinePrimaryKeyRegex().IsMatch(rest))
            {
                col.Keys.Add("PK");
                col.IsNotNull = true;
            }
            if (InlineUniqueRegex().IsMatch(rest))
            {
                col.Keys.Add("UK");
            }
            if (InlineNotNullRegex().IsMatch(rest))
            {
                col.IsNotNull = true;
            }

            var inlineRefMatch = InlineReferencesRegex().Match(rest);
            if (inlineRefMatch.Success)
            {
                if (!col.Keys.Contains("FK", StringComparer.OrdinalIgnoreCase))
                {
                    col.Keys.Add("FK");
                }
                var (_, refShort) = NormalizeTableIdentifier(inlineRefMatch.Groups[1].Value);
                foreignKeys.Add(new SqlForeignKey(table.Name, colName, refShort));
            }

            table.Columns.Add(col);
        }
    }

    private static string ExtractColumnDataType(string rest)
    {
        var tokens = new List<string>();
        var idx = 0;
        var stopKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "NOT",
            "NULL",
            "PRIMARY",
            "UNIQUE",
            "REFERENCES",
            "DEFAULT",
            "CHECK",
            "CONSTRAINT",
            "COLLATE",
            "GENERATED",
            "AUTO_INCREMENT",
            "AUTOINCREMENT",
            "IDENTITY",
            "COMMENT",
            "ON",
        };

        while (idx < rest.Length)
        {
            while (idx < rest.Length && char.IsWhiteSpace(rest[idx]))
            {
                idx++;
            }
            if (idx >= rest.Length)
            {
                break;
            }

            var start = idx;
            while (idx < rest.Length && !char.IsWhiteSpace(rest[idx]) && rest[idx] != '(')
            {
                idx++;
            }
            var word = rest[start..idx];
            if (stopKeywords.Contains(word))
            {
                break;
            }

            if (idx < rest.Length && rest[idx] == '(')
            {
                var close = FindMatchingCloseParen(rest, idx);
                if (close > idx)
                {
                    word = $"{word}{rest[idx..(close + 1)]}";
                    idx = close + 1;
                }
            }

            tokens.Add(word);
            if (tokens.Count >= 4)
            {
                break;
            }
        }

        return string.Join(' ', tokens).Trim();
    }

    private static void ApplyKeyToColumns(
        SqlTable table,
        IReadOnlyList<string> cols,
        string key,
        bool setNotNull
    )
    {
        foreach (var colName in cols)
        {
            var col = table.Columns.FirstOrDefault(c =>
                string.Equals(c.Name, colName, StringComparison.OrdinalIgnoreCase)
            );
            if (col is null)
            {
                continue;
            }
            if (!col.Keys.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                col.Keys.Add(key);
            }
            if (setNotNull)
            {
                col.IsNotNull = true;
            }
        }
    }

    private static List<string> ParseColumnList(string rawList) =>
        rawList
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part =>
            {
                var firstToken = part.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                return UnquoteIdentifier(firstToken);
            })
            .Where(s => !string.IsNullOrEmpty(s))
            .ToList();

    private static (string FullName, string ShortName) NormalizeTableIdentifier(string raw)
    {
        var parts = raw.Split(
                '.',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
            .Select(UnquoteIdentifier)
            .ToList();
        var shortName = parts.LastOrDefault() ?? string.Empty;
        var fullName = string.Join('.', parts);
        return (fullName, shortName);
    }

    private static string UnquoteIdentifier(string raw) => raw.Trim().Trim('"', '`', '[', ']');

    private static int FindMatchingCloseParen(string text, int openIndex)
    {
        var depth = 0;
        var inSingleQuote = false;
        var inDoubleQuote = false;

        for (var i = openIndex; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '\'' && !inDoubleQuote)
            {
                inSingleQuote = !inSingleQuote;
                continue;
            }
            if (ch == '"' && !inSingleQuote)
            {
                inDoubleQuote = !inDoubleQuote;
                continue;
            }
            if (inSingleQuote || inDoubleQuote)
            {
                continue;
            }
            if (ch == '(')
            {
                depth++;
            }
            else if (ch == ')')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static List<string> SplitTopLevelCommas(string body)
    {
        var parts = new List<string>();
        var sb = new StringBuilder();
        var depth = 0;
        var inSingleQuote = false;
        var inDoubleQuote = false;

        for (var i = 0; i < body.Length; i++)
        {
            var ch = body[i];
            if (ch == '\'' && !inDoubleQuote)
            {
                inSingleQuote = !inSingleQuote;
            }
            else if (ch == '"' && !inSingleQuote)
            {
                inDoubleQuote = !inDoubleQuote;
            }
            else if (!inSingleQuote && !inDoubleQuote)
            {
                if (ch == '(')
                {
                    depth++;
                }
                else if (ch == ')' && depth > 0)
                {
                    depth--;
                }
                else if (ch == ',' && depth == 0)
                {
                    parts.Add(sb.ToString());
                    sb.Clear();
                    continue;
                }
            }
            sb.Append(ch);
        }

        if (sb.Length > 0)
        {
            parts.Add(sb.ToString());
        }

        return parts;
    }

    private static string StripSqlComments(string sql)
    {
        var sb = new StringBuilder(sql.Length);
        var inSingleQuote = false;
        var inDoubleQuote = false;

        for (var i = 0; i < sql.Length; i++)
        {
            var ch = sql[i];
            if (ch == '\'' && !inDoubleQuote)
            {
                inSingleQuote = !inSingleQuote;
                sb.Append(ch);
                continue;
            }
            if (ch == '"' && !inSingleQuote)
            {
                inDoubleQuote = !inDoubleQuote;
                sb.Append(ch);
                continue;
            }

            if (!inSingleQuote && !inDoubleQuote)
            {
                if (ch == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
                {
                    while (i < sql.Length && sql[i] != '\n')
                    {
                        i++;
                    }
                    sb.Append('\n');
                    continue;
                }
                if (ch == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < sql.Length && !(sql[i] == '*' && sql[i + 1] == '/'))
                    {
                        i++;
                    }
                    i++;
                    sb.Append(' ');
                    continue;
                }
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    private sealed class SqlTable(string id, string name)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public List<SqlColumn> Columns { get; } = [];
    }

    private sealed class SqlColumn(string name, string dataType)
    {
        public string Name { get; } = name;
        public string DataType { get; } = dataType;
        public List<string> Keys { get; } = [];
        public bool IsNotNull { get; set; }
    }

    private sealed record SqlForeignKey(
        string SourceTable,
        string ColumnName,
        string ReferencedTable
    );

    [GeneratedRegex(
        @"\bCREATE\s+(?:(?:TEMPORARY|TEMP|UNLOGGED|GLOBAL)\s+)?TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?((?:[""`\[][^""`\]]+[""`\]]|[A-Za-z_][A-Za-z0-9_$]*)(?:\.(?:[""`\[][^""`\]]+[""`\]]|[A-Za-z_][A-Za-z0-9_$]*))?)\s*\(",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex CreateTableHeaderRegex();

    [GeneratedRegex(
        @"\bALTER\s+TABLE\s+(?:ONLY\s+)?((?:[""`\[][^""`\]]+[""`\]]|[A-Za-z_][A-Za-z0-9_$]*)(?:\.(?:[""`\[][^""`\]]+[""`\]]|[A-Za-z_][A-Za-z0-9_$]*))?)\s+ADD\s+(?:CONSTRAINT\s+[^\s]+\s+)?FOREIGN\s+KEY\s*\(([^)]+)\)\s+REFERENCES\s+((?:[""`\[][^""`\]]+[""`\]]|[A-Za-z_][A-Za-z0-9_$]*)(?:\.(?:[""`\[][^""`\]]+[""`\]]|[A-Za-z_][A-Za-z0-9_$]*))?)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex AlterTableFkRegex();

    [GeneratedRegex(
        @"^(?:CONSTRAINT\s+[^\s]+\s+)?PRIMARY\s+KEY\s*\(([^)]+)\)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex TablePrimaryKeyRegex();

    [GeneratedRegex(
        @"^(?:CONSTRAINT\s+[^\s]+\s+)?UNIQUE(?:\s+(?:INDEX|KEY))?(?:\s+[^\s(]+)?\s*\(([^)]+)\)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex TableUniqueRegex();

    [GeneratedRegex(
        @"^(?:CONSTRAINT\s+[^\s]+\s+)?FOREIGN\s+KEY\s*\(([^)]+)\)\s+REFERENCES\s+((?:[""`\[][^""`\]]+[""`\]]|[A-Za-z_][A-Za-z0-9_$]*)(?:\.(?:[""`\[][^""`\]]+[""`\]]|[A-Za-z_][A-Za-z0-9_$]*))?)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex TableForeignKeyRegex();

    [GeneratedRegex(
        @"^(?:CONSTRAINT|CHECK|EXCLUDE|KEY|INDEX|UNIQUE\s+KEY|FULLTEXT|SPATIAL)\b",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex NonColumnClauseRegex();

    [GeneratedRegex(@"^([""`\[][^""`\]]+[""`\]]|[A-Za-z_][A-Za-z0-9_$]*)\s+([\s\S]+)$")]
    private static partial Regex ColumnDefRegex();

    [GeneratedRegex(@"\bPRIMARY\s+KEY\b", RegexOptions.IgnoreCase)]
    private static partial Regex InlinePrimaryKeyRegex();

    [GeneratedRegex(@"\bUNIQUE\b", RegexOptions.IgnoreCase)]
    private static partial Regex InlineUniqueRegex();

    [GeneratedRegex(@"\bNOT\s+NULL\b", RegexOptions.IgnoreCase)]
    private static partial Regex InlineNotNullRegex();

    [GeneratedRegex(
        @"\bREFERENCES\s+((?:[""`\[][^""`\]]+[""`\]]|[A-Za-z_][A-Za-z0-9_$]*)(?:\.(?:[""`\[][^""`\]]+[""`\]]|[A-Za-z_][A-Za-z0-9_$]*))?)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex InlineReferencesRegex();
}
