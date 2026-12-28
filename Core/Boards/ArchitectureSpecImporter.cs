using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using App.Core.Exceptions;

namespace App.Core.Boards;

public static partial class ArchitectureSpecImporter
{
    public const int MaxSpecLength = 300_000;

    private static readonly string[] EdgeKeywords =
    [
        "nginx",
        "traefik",
        "caddy",
        "haproxy",
        "envoy",
        "gateway",
        "proxy",
        "ingress",
        "cloudflare",
        "kong",
    ];

    private static readonly string[] DataKeywords =
    [
        "postgres",
        "postgresql",
        "mysql",
        "mariadb",
        "mssql",
        "sqlserver",
        "sql-server",
        "mongo",
        "redis",
        "memcached",
        "rabbit",
        "rabbitmq",
        "kafka",
        "nats",
        "elastic",
        "elasticsearch",
        "opensearch",
        "minio",
        "cassandra",
        "clickhouse",
        "sqlite",
        "database",
        "cache",
        "broker",
        "queue",
        "db",
    ];

    public static ParsedDiagramSpec Parse(string specContent, string format = "auto")
    {
        if (string.IsNullOrWhiteSpace(specContent))
        {
            throw new DomainValidationException(
                "Architecture spec content must not be empty.",
                "Empty architecture spec"
            );
        }

        if (specContent.Length > MaxSpecLength)
        {
            throw new DomainValidationException(
                $"Architecture spec exceeds maximum length of {MaxSpecLength:N0} characters.",
                "Architecture spec too large"
            );
        }

        var normalizedFormat = string.IsNullOrWhiteSpace(format)
            ? "auto"
            : format.Trim().ToLowerInvariant();

        var resolved = normalizedFormat switch
        {
            "docker-compose" or "compose" => "docker-compose",
            "openapi" or "swagger" => "openapi",
            "auto" => AutoDetectFormat(specContent),
            _ => throw new DomainValidationException(
                $"Unknown architecture spec format '{format}'. Valid options: auto, docker-compose, openapi.",
                "Invalid architecture format"
            ),
        };

        return resolved == "docker-compose"
            ? ParseDockerCompose(specContent)
            : ParseOpenApi(specContent);
    }

    private static string AutoDetectFormat(string content)
    {
        var trimmed = content.TrimStart();
        if (trimmed.StartsWith('{'))
        {
            if (
                trimmed.Contains("\"openapi\"", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("\"swagger\"", StringComparison.OrdinalIgnoreCase)
            )
            {
                return "openapi";
            }
        }

        if (TopLevelOpenApiRegex().IsMatch(content))
        {
            return "openapi";
        }

        if (TopLevelServicesRegex().IsMatch(content))
        {
            return "docker-compose";
        }

        throw new DomainValidationException(
            "Unable to detect architecture spec format. Provide a valid docker-compose YAML or OpenAPI 3.x/Swagger 2.0 JSON/YAML specification.",
            "Unrecognized architecture format"
        );
    }

    private static ParsedDiagramSpec ParseDockerCompose(string yaml)
    {
        var lines = yaml.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var services = new Dictionary<string, ComposeService>(StringComparer.OrdinalIgnoreCase);

        var inServices = false;
        var servicesIndent = -1;
        var serviceIndent = -1;
        ComposeService? currentService = null;
        string? currentProp = null;
        var currentPropIndent = -1;

        foreach (var rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }

            var trimmed = StripYamlComment(rawLine).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                continue;
            }

            var indent = CountLeadingSpaces(rawLine);

            if (!inServices)
            {
                if (string.Equals(trimmed, "services:", StringComparison.OrdinalIgnoreCase))
                {
                    inServices = true;
                    servicesIndent = indent;
                }
                continue;
            }

            if (indent <= servicesIndent)
            {
                // Left the services block
                break;
            }

            if (serviceIndent < 0 || indent == serviceIndent)
            {
                if (trimmed.EndsWith(':') && !trimmed.StartsWith('-'))
                {
                    serviceIndent = indent;
                    var svcName = trimmed[..^1].Trim().Trim('"', '\'');
                    currentService = new ComposeService(
                        MermaidDiagramConverter.SanitizeSymbolicId($"svc_{svcName}", "svc"),
                        svcName
                    );
                    services[svcName] = currentService;
                    currentProp = null;
                    currentPropIndent = -1;
                }
                continue;
            }

            if (currentService is null)
            {
                continue;
            }

            // Inside a service property block
            if (indent > currentPropIndent && currentProp is not null)
            {
                if (currentProp == "depends_on")
                {
                    if (trimmed.StartsWith("- ", StringComparison.Ordinal))
                    {
                        var dep = trimmed[2..].Trim().Trim('"', '\'');
                        if (!string.IsNullOrEmpty(dep))
                        {
                            currentService.DependsOn.Add(dep);
                        }
                    }
                    else if (trimmed.EndsWith(':') && indent == currentPropIndent + 2)
                    {
                        var dep = trimmed[..^1].Trim().Trim('"', '\'');
                        if (!string.IsNullOrEmpty(dep))
                        {
                            currentService.DependsOn.Add(dep);
                        }
                    }
                    else if (indent < currentPropIndent + 4 && trimmed.Contains(':'))
                    {
                        var colon = trimmed.IndexOf(':');
                        var dep = trimmed[..colon].Trim().Trim('"', '\'');
                        if (!string.IsNullOrEmpty(dep))
                        {
                            currentService.DependsOn.Add(dep);
                        }
                    }
                }
                else if (
                    currentProp == "ports"
                    && trimmed.StartsWith("- ", StringComparison.Ordinal)
                )
                {
                    var port = trimmed[2..].Trim().Trim('"', '\'');
                    if (!string.IsNullOrEmpty(port))
                    {
                        currentService.Ports.Add(port);
                    }
                }
                continue;
            }

            if (trimmed.Contains(':'))
            {
                var colon = trimmed.IndexOf(':');
                var key = trimmed[..colon].Trim().ToLowerInvariant();
                var value = trimmed[(colon + 1)..].Trim().Trim('"', '\'');
                currentProp = key;
                currentPropIndent = indent;

                if (key == "image" && !string.IsNullOrEmpty(value))
                {
                    currentService.Image = value;
                }
                else if (key == "build" && !string.IsNullOrEmpty(value))
                {
                    currentService.Build = value;
                }
                else if (key == "depends_on" && value.StartsWith('[') && value.EndsWith(']'))
                {
                    foreach (
                        var dep in value[1..^1]
                            .Split(
                                ',',
                                StringSplitOptions.RemoveEmptyEntries
                                    | StringSplitOptions.TrimEntries
                            )
                    )
                    {
                        currentService.DependsOn.Add(dep.Trim('"', '\''));
                    }
                }
                else if (key == "ports" && value.StartsWith('[') && value.EndsWith(']'))
                {
                    foreach (
                        var port in value[1..^1]
                            .Split(
                                ',',
                                StringSplitOptions.RemoveEmptyEntries
                                    | StringSplitOptions.TrimEntries
                            )
                    )
                    {
                        currentService.Ports.Add(port.Trim('"', '\''));
                    }
                }
            }
        }

        if (services.Count == 0)
        {
            throw new DomainValidationException(
                "Docker Compose file contains no valid entries under 'services:'.",
                "Invalid docker-compose"
            );
        }

        var edgeIds = new List<string>();
        var appIds = new List<string>();
        var dataIds = new List<string>();
        var shapes = new List<DiagramShapeInput>();

        foreach (var svc in services.Values)
        {
            var tier = ClassifyComposeService(svc);
            var (shapeType, color) = tier switch
            {
                "edge" => ("rounded-rectangle", "amber"),
                "data" => ("flowchart-database", "teal"),
                _ => ("rounded-rectangle", "blue"),
            };

            var labelLines = new List<string> { svc.Name };
            if (!string.IsNullOrEmpty(svc.Image))
            {
                labelLines.Add(svc.Image);
            }
            else if (!string.IsNullOrEmpty(svc.Build))
            {
                labelLines.Add($"build: {svc.Build}");
            }
            if (svc.Ports.Count > 0)
            {
                labelLines.Add($"ports: {string.Join(", ", svc.Ports.Take(2))}");
            }

            shapes.Add(
                new DiagramShapeInput(
                    Id: svc.Id,
                    Type: shapeType,
                    Text: string.Join('\n', labelLines),
                    Color: color
                )
            );

            switch (tier)
            {
                case "edge":
                    edgeIds.Add(svc.Id);
                    break;
                case "data":
                    dataIds.Add(svc.Id);
                    break;
                default:
                    appIds.Add(svc.Id);
                    break;
            }
        }

        var frames = new List<DiagramFrameInput>();
        if (edgeIds.Count > 0)
        {
            frames.Add(
                new DiagramFrameInput("frame_edge", "Edge & Ingress", ContainShapeIds: edgeIds)
            );
        }
        if (appIds.Count > 0)
        {
            frames.Add(
                new DiagramFrameInput("frame_app", "Application Services", ContainShapeIds: appIds)
            );
        }
        if (dataIds.Count > 0)
        {
            frames.Add(
                new DiagramFrameInput("frame_data", "Data & Messaging", ContainShapeIds: dataIds)
            );
        }

        var connections = new List<DiagramConnectionInput>();
        foreach (var svc in services.Values)
        {
            foreach (var depName in svc.DependsOn)
            {
                if (!services.TryGetValue(depName, out var depSvc))
                {
                    continue;
                }
                connections.Add(
                    new DiagramConnectionInput(
                        Id: $"dep_{connections.Count + 1}",
                        SourceShapeId: svc.Id,
                        TargetShapeId: depSvc.Id,
                        Text: "depends_on",
                        Routing: "orthogonal",
                        EndMarker: "arrow"
                    )
                );
            }
        }

        return new ParsedDiagramSpec(
            "architecture-compose",
            DiagramLayoutMode.LeftToRight,
            frames,
            shapes,
            connections
        );
    }

    private static string ClassifyComposeService(ComposeService svc)
    {
        var haystack = $"{svc.Name} {svc.Image ?? string.Empty}".ToLowerInvariant();
        if (EdgeKeywords.Any(k => haystack.Contains(k, StringComparison.Ordinal)))
        {
            return "edge";
        }
        if (DataKeywords.Any(k => haystack.Contains(k, StringComparison.Ordinal)))
        {
            return "data";
        }
        return "app";
    }

    private static ParsedDiagramSpec ParseOpenApi(string content)
    {
        var trimmed = content.TrimStart();
        if (trimmed.StartsWith('{'))
        {
            return ParseOpenApiJson(trimmed);
        }

        // Convert lightweight YAML OpenAPI into structured data
        return ParseOpenApiYaml(content);
    }

    private static ParsedDiagramSpec ParseOpenApiJson(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new DomainValidationException(
                $"Invalid OpenAPI JSON: {ex.Message}",
                "Invalid OpenAPI JSON"
            );
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (!root.TryGetProperty("openapi", out _) && !root.TryGetProperty("swagger", out _))
            {
                throw new DomainValidationException(
                    "JSON document does not contain an 'openapi' or 'swagger' root property.",
                    "Invalid OpenAPI document"
                );
            }

            var endpointGroups = new Dictionary<string, OpenApiGroup>(
                StringComparer.OrdinalIgnoreCase
            );
            var schemas = new Dictionary<string, OpenApiSchema>(StringComparer.OrdinalIgnoreCase);

            if (
                root.TryGetProperty("paths", out var pathsEl)
                && pathsEl.ValueKind == JsonValueKind.Object
            )
            {
                foreach (var pathProp in pathsEl.EnumerateObject())
                {
                    if (pathProp.Value.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    foreach (var opProp in pathProp.Value.EnumerateObject())
                    {
                        var method = opProp.Name.ToUpperInvariant();
                        if (
                            method
                            is not (
                                "GET"
                                or "POST"
                                or "PUT"
                                or "PATCH"
                                or "DELETE"
                                or "HEAD"
                                or "OPTIONS"
                            )
                        )
                        {
                            continue;
                        }

                        var groupName = ExtractPathGroupName(pathProp.Name, opProp.Value);
                        if (!endpointGroups.TryGetValue(groupName, out var grp))
                        {
                            grp = new OpenApiGroup(
                                MermaidDiagramConverter.SanitizeSymbolicId(
                                    $"api_{groupName}",
                                    "api"
                                ),
                                groupName
                            );
                            endpointGroups[groupName] = grp;
                        }

                        if (grp.Endpoints.Count < 5)
                        {
                            grp.Endpoints.Add($"{method} {pathProp.Name}");
                        }

                        CollectJsonRefs(opProp.Value, grp.Refs);
                    }
                }
            }

            JsonElement schemasEl = default;
            var hasSchemas =
                (
                    root.TryGetProperty("components", out var componentsEl)
                    && componentsEl.ValueKind == JsonValueKind.Object
                    && componentsEl.TryGetProperty("schemas", out schemasEl)
                    && schemasEl.ValueKind == JsonValueKind.Object
                )
                || (
                    root.TryGetProperty("definitions", out schemasEl)
                    && schemasEl.ValueKind == JsonValueKind.Object
                );

            if (hasSchemas)
            {
                foreach (var schemaProp in schemasEl.EnumerateObject().Take(15))
                {
                    var schema = new OpenApiSchema(
                        MermaidDiagramConverter.SanitizeSymbolicId(
                            $"schema_{schemaProp.Name}",
                            "schema"
                        ),
                        schemaProp.Name
                    );

                    if (
                        schemaProp.Value.ValueKind == JsonValueKind.Object
                        && schemaProp.Value.TryGetProperty("properties", out var propsEl)
                        && propsEl.ValueKind == JsonValueKind.Object
                    )
                    {
                        foreach (var prop in propsEl.EnumerateObject().Take(8))
                        {
                            var propType = ResolveJsonPropertyType(prop.Value);
                            schema.Properties.Add($"{prop.Name}: {propType}");
                            CollectJsonRefs(prop.Value, schema.Refs);
                        }
                    }

                    schemas[schemaProp.Name] = schema;
                }
            }

            return BuildOpenApiSpec(endpointGroups, schemas);
        }
    }

    private static ParsedDiagramSpec ParseOpenApiYaml(string yaml)
    {
        var lines = yaml.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var endpointGroups = new Dictionary<string, OpenApiGroup>(StringComparer.OrdinalIgnoreCase);
        var schemas = new Dictionary<string, OpenApiSchema>(StringComparer.OrdinalIgnoreCase);

        var section = string.Empty;
        string? currentPath = null;
        string? currentGroup = null;
        string? currentSchemaName = null;
        var inProperties = false;
        var pathIndent = -1;
        var schemaIndent = -1;
        var propIndent = -1;

        foreach (var rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }
            var trimmed = StripYamlComment(rawLine).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                continue;
            }
            var indent = CountLeadingSpaces(rawLine);

            if (indent == 0 && trimmed.EndsWith(':'))
            {
                section = trimmed[..^1].Trim().ToLowerInvariant();
                currentPath = null;
                currentSchemaName = null;
                inProperties = false;
                continue;
            }

            if (section == "paths")
            {
                if (trimmed.StartsWith('/') && trimmed.EndsWith(':'))
                {
                    currentPath = trimmed[..^1].Trim();
                    pathIndent = indent;
                    var seg =
                        currentPath
                            .Split('/', StringSplitOptions.RemoveEmptyEntries)
                            .FirstOrDefault(s => !s.StartsWith('{'))
                        ?? "root";
                    currentGroup = seg;
                    if (!endpointGroups.TryGetValue(seg, out _))
                    {
                        endpointGroups[seg] = new OpenApiGroup(
                            MermaidDiagramConverter.SanitizeSymbolicId($"api_{seg}", "api"),
                            seg
                        );
                    }
                    continue;
                }

                if (currentPath is not null && indent > pathIndent && trimmed.EndsWith(':'))
                {
                    var method = trimmed[..^1].Trim().ToUpperInvariant();
                    if (
                        method is "GET" or "POST" or "PUT" or "PATCH" or "DELETE"
                        && currentGroup is not null
                        && endpointGroups.TryGetValue(currentGroup, out var grp)
                        && grp.Endpoints.Count < 5
                    )
                    {
                        grp.Endpoints.Add($"{method} {currentPath}");
                    }
                }

                if (currentGroup is not null && trimmed.Contains("$ref:", StringComparison.Ordinal))
                {
                    var refName = ExtractRefNameFromLine(trimmed);
                    if (
                        refName is not null
                        && endpointGroups.TryGetValue(currentGroup, out var grp)
                    )
                    {
                        grp.Refs.Add(refName);
                    }
                }
            }
            else if (section is "components" or "definitions")
            {
                if (section == "components" && trimmed == "schemas:")
                {
                    schemaIndent = indent;
                    continue;
                }

                var isSchemaHeader =
                    (section == "definitions" && indent == 2 && trimmed.EndsWith(':'))
                    || (
                        section == "components"
                        && schemaIndent >= 0
                        && indent == schemaIndent + 2
                        && trimmed.EndsWith(':')
                    );

                if (isSchemaHeader)
                {
                    if (schemas.Count >= 15)
                    {
                        currentSchemaName = null;
                        continue;
                    }
                    currentSchemaName = trimmed[..^1].Trim().Trim('"', '\'');
                    schemas[currentSchemaName] = new OpenApiSchema(
                        MermaidDiagramConverter.SanitizeSymbolicId(
                            $"schema_{currentSchemaName}",
                            "schema"
                        ),
                        currentSchemaName
                    );
                    inProperties = false;
                    propIndent = -1;
                    continue;
                }

                if (
                    currentSchemaName is not null
                    && schemas.TryGetValue(currentSchemaName, out var schema)
                )
                {
                    if (trimmed == "properties:")
                    {
                        inProperties = true;
                        propIndent = indent;
                        continue;
                    }
                    if (inProperties && indent == propIndent + 2 && trimmed.EndsWith(':'))
                    {
                        if (schema.Properties.Count < 8)
                        {
                            schema.Properties.Add($"{trimmed[..^1].Trim()}: any");
                        }
                    }
                    else if (trimmed.Contains("$ref:", StringComparison.Ordinal))
                    {
                        var refName = ExtractRefNameFromLine(trimmed);
                        if (refName is not null)
                        {
                            schema.Refs.Add(refName);
                        }
                    }
                }
            }
        }

        return BuildOpenApiSpec(endpointGroups, schemas);
    }

    private static ParsedDiagramSpec BuildOpenApiSpec(
        Dictionary<string, OpenApiGroup> endpointGroups,
        Dictionary<string, OpenApiSchema> schemas
    )
    {
        if (endpointGroups.Count == 0 && schemas.Count == 0)
        {
            throw new DomainValidationException(
                "OpenAPI specification contains no paths or schemas.",
                "Empty OpenAPI specification"
            );
        }

        var shapes = new List<DiagramShapeInput>();
        var frames = new List<DiagramFrameInput>();
        var connections = new List<DiagramConnectionInput>();
        var apiIds = new List<string>();
        var schemaIds = new List<string>();

        foreach (var grp in endpointGroups.Values)
        {
            var title = $"{grp.Name} API";
            var text =
                grp.Endpoints.Count > 0 ? $"{title}\n{string.Join('\n', grp.Endpoints)}" : title;
            shapes.Add(
                new DiagramShapeInput(
                    Id: grp.Id,
                    Type: "rounded-rectangle",
                    Text: text,
                    Color: "blue"
                )
            );
            apiIds.Add(grp.Id);
        }

        foreach (var schema in schemas.Values)
        {
            shapes.Add(
                new DiagramShapeInput(
                    Id: schema.Id,
                    Type: "er-table",
                    Color: "purple",
                    ErTable: new ErTableSectionInput(
                        schema.Name,
                        schema.Properties.Count > 0 ? schema.Properties : null
                    )
                )
            );
            schemaIds.Add(schema.Id);
        }

        if (apiIds.Count > 0)
        {
            frames.Add(
                new DiagramFrameInput("frame_endpoints", "Endpoints", ContainShapeIds: apiIds)
            );
        }
        if (schemaIds.Count > 0)
        {
            frames.Add(
                new DiagramFrameInput("frame_schemas", "Schemas", ContainShapeIds: schemaIds)
            );
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var grp in endpointGroups.Values)
        {
            foreach (var refName in grp.Refs)
            {
                if (
                    schemas.TryGetValue(refName, out var target)
                    && seen.Add($"{grp.Id}->{target.Id}")
                )
                {
                    connections.Add(
                        new DiagramConnectionInput(
                            Id: $"ref_{connections.Count + 1}",
                            SourceShapeId: grp.Id,
                            TargetShapeId: target.Id,
                            Routing: "orthogonal",
                            EndMarker: "arrow"
                        )
                    );
                }
            }
        }

        foreach (var schema in schemas.Values)
        {
            foreach (var refName in schema.Refs)
            {
                if (
                    !string.Equals(refName, schema.Name, StringComparison.OrdinalIgnoreCase)
                    && schemas.TryGetValue(refName, out var target)
                    && seen.Add($"{schema.Id}->{target.Id}")
                )
                {
                    connections.Add(
                        new DiagramConnectionInput(
                            Id: $"ref_{connections.Count + 1}",
                            SourceShapeId: schema.Id,
                            TargetShapeId: target.Id,
                            Routing: "orthogonal",
                            EndMarker: "open-arrow"
                        )
                    );
                }
            }
        }

        return new ParsedDiagramSpec(
            "architecture-openapi",
            DiagramLayoutMode.LeftToRight,
            frames,
            shapes,
            connections
        );
    }

    private static string ExtractPathGroupName(string path, JsonElement opEl)
    {
        if (
            opEl.TryGetProperty("tags", out var tagsEl)
            && tagsEl.ValueKind == JsonValueKind.Array
            && tagsEl.GetArrayLength() > 0
            && tagsEl[0].ValueKind == JsonValueKind.String
        )
        {
            var tag = tagsEl[0].GetString();
            if (!string.IsNullOrWhiteSpace(tag))
            {
                return tag.Trim();
            }
        }

        return path.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(s => !s.StartsWith('{'))
            ?? "root";
    }

    private static string ResolveJsonPropertyType(JsonElement propEl)
    {
        if (propEl.ValueKind != JsonValueKind.Object)
        {
            return "any";
        }
        if (propEl.TryGetProperty("$ref", out var refEl) && refEl.ValueKind == JsonValueKind.String)
        {
            return ExtractRefShortName(refEl.GetString() ?? string.Empty) ?? "object";
        }
        if (
            propEl.TryGetProperty("type", out var typeEl)
            && typeEl.ValueKind == JsonValueKind.String
        )
        {
            var t = typeEl.GetString() ?? "any";
            if (
                t == "array"
                && propEl.TryGetProperty("items", out var itemsEl)
                && itemsEl.ValueKind == JsonValueKind.Object
            )
            {
                return $"{ResolveJsonPropertyType(itemsEl)}[]";
            }
            return t;
        }
        return "object";
    }

    private static void CollectJsonRefs(JsonElement element, HashSet<string> refs)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    if (prop.Name == "$ref" && prop.Value.ValueKind == JsonValueKind.String)
                    {
                        var shortName = ExtractRefShortName(prop.Value.GetString() ?? string.Empty);
                        if (shortName is not null)
                        {
                            refs.Add(shortName);
                        }
                    }
                    else
                    {
                        CollectJsonRefs(prop.Value, refs);
                    }
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectJsonRefs(item, refs);
                }
                break;
        }
    }

    private static string? ExtractRefNameFromLine(string line)
    {
        var idx = line.IndexOf("$ref:", StringComparison.Ordinal);
        if (idx < 0)
        {
            return null;
        }
        var raw = line[(idx + 5)..].Trim().Trim('"', '\'');
        return ExtractRefShortName(raw);
    }

    private static string? ExtractRefShortName(string refPath)
    {
        if (string.IsNullOrWhiteSpace(refPath))
        {
            return null;
        }
        var lastSlash = refPath.LastIndexOf('/');
        return lastSlash >= 0 ? refPath[(lastSlash + 1)..].Trim() : refPath.Trim();
    }

    private static int CountLeadingSpaces(string line)
    {
        var count = 0;
        foreach (var ch in line)
        {
            if (ch == ' ')
            {
                count++;
            }
            else if (ch == '\t')
            {
                count += 2;
            }
            else
            {
                break;
            }
        }
        return count;
    }

    private static string StripYamlComment(string line)
    {
        var inSingle = false;
        var inDouble = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '\'' && !inDouble)
            {
                inSingle = !inSingle;
            }
            else if (ch == '"' && !inSingle)
            {
                inDouble = !inDouble;
            }
            else if (
                ch == '#'
                && !inSingle
                && !inDouble
                && (i == 0 || char.IsWhiteSpace(line[i - 1]))
            )
            {
                return line[..i];
            }
        }
        return line;
    }

    private sealed class ComposeService(string id, string name)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public string? Image { get; set; }
        public string? Build { get; set; }
        public List<string> Ports { get; } = [];
        public List<string> DependsOn { get; } = [];
    }

    private sealed class OpenApiGroup(string id, string name)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public List<string> Endpoints { get; } = [];
        public HashSet<string> Refs { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class OpenApiSchema(string id, string name)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public List<string> Properties { get; } = [];
        public HashSet<string> Refs { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^(?:openapi|swagger)\s*:", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex TopLevelOpenApiRegex();

    [GeneratedRegex(@"^services\s*:", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex TopLevelServicesRegex();
}
