using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace App.API.Mcp;

[McpServerPromptType]
public sealed class DiagramMcpPrompts
{
    [McpServerPrompt(Name = "architecture_diagram")]
    [Description(
        "Generate a clean multi-tier system architecture diagram in OpenDiagrammer using frames, semantic colors, and orthogonal connectors."
    )]
    public PromptMessage ArchitectureDiagram(
        [Description("Description of the system, components, services, and data stores.")]
            string systemDescription,
        [Description("Optional board title.")] string? boardName = null
    )
    {
        var titleHint = string.IsNullOrWhiteSpace(boardName)
            ? "Choose a concise descriptive board name"
            : $"Use the board name \"{boardName}\"";

        var text = $$"""
            Create a clear, well-organized system architecture diagram in OpenDiagrammer for the following system:
            {{systemDescription}}

            Instructions:
            1. {{titleHint}}.
            2. Call `create_diagram` with `layout: "LeftToRight"` (or `"TopToBottom"` for deep vertical pipelines) and `horizontalSpacing: 90`, `verticalSpacing: 80`.
            3. Group major layers into `frames` (e.g., Clients / Edge, Application Services, Data & Messaging) and assign each shape's `frameId` accordingly.
            4. Use semantic shape types and theme-adaptive `color` presets:
               - `uml-actor` or `rounded-rectangle` (`blue`) for clients/gateways
               - `rounded-rectangle` or `flowchart-process` (`teal` or `purple`) for services/workers
               - `flowchart-database` (`amber` or `green`) for databases/caches/queues
               - `sticky-note` (`yellow`) for brief architectural callouts
            5. Give every shape a short symbolic `id` and connect them with labeled `connections` (`routing: "orthogonal"` or `"curved"`).
            6. Inspect `diagnostics` and `connectionRoutes` in the response and call `render_board_image` to visually verify there are no overlapping shapes, crossed boxes, or tangled connector trunks; refine with `apply_diagram_changes` if needed.
            7. After creating and verifying the board, share the `boardId` and `boardPath` (`/board/{boardId}`) so the user can open it directly.
            """;

        return new PromptMessage
        {
            Role = Role.User,
            Content = new TextContentBlock { Text = text },
        };
    }

    [McpServerPrompt(Name = "flowchart_diagram")]
    [Description(
        "Create a structured flowchart in OpenDiagrammer using terminal, process, decision, I/O, and database nodes."
    )]
    public PromptMessage FlowchartDiagram(
        [Description("Description of the workflow, steps, and decision branches.")]
            string processDescription,
        [Description("Optional board title.")] string? boardName = null
    )
    {
        var titleHint = string.IsNullOrWhiteSpace(boardName)
            ? "Choose a clear workflow board name"
            : $"Use the board name \"{boardName}\"";

        var text = $"""
            Create a structured flowchart in OpenDiagrammer for the following process:
            {processDescription}

            Instructions:
            1. {titleHint}.
            2. Call `create_diagram` with `layout: "TopToBottom"` and `horizontalSpacing: 90`, `verticalSpacing: 75`.
            3. Use proper flowchart shapes and semantic colors:
               - `flowchart-terminal` (`green` for Start, `red` or `orange` for End/Error)
               - `flowchart-process` (`blue`) for actions/steps
               - `flowchart-decision` (`amber`) for conditional branches, with `"Yes"` / `"No"` labels on outgoing `connections`
               - `flowchart-io` (`teal`) for inputs/outputs and `flowchart-document` (`purple`) for generated artifacts
            4. Assign symbolic `id`s to every node and connect all branches cleanly.
            5. Inspect `diagnostics` and call `render_board_image` to visually verify layout clarity before sharing the resulting `boardId` and `boardPath`.
            """;

        return new PromptMessage
        {
            Role = Role.User,
            Content = new TextContentBlock { Text = text },
        };
    }

    [McpServerPrompt(Name = "uml_class_diagram")]
    [Description(
        "Design a UML class and interface diagram in OpenDiagrammer with structured attributes, methods, and relationships."
    )]
    public PromptMessage UmlClassDiagram(
        [Description("Domain entities, interfaces, attributes, methods, and relationships.")]
            string domainDescription,
        [Description("Optional board title.")] string? boardName = null
    )
    {
        var titleHint = string.IsNullOrWhiteSpace(boardName)
            ? "Choose a descriptive domain model board name"
            : $"Use the board name \"{boardName}\"";

        var text = $$"""
            Create a UML class diagram in OpenDiagrammer for the following domain:
            {{domainDescription}}

            Instructions:
            1. {{titleHint}}.
            2. Call `create_diagram` with `layout: "TopToBottom"` (or `"LeftToRight"` for wide hierarchies) and `horizontalSpacing: 100`, `verticalSpacing: 90`.
            3. Use `type: "uml-class"` with structured `umlClass: { className, attributes, methods }` and `type: "uml-interface"` with `umlInterface: { interfaceName, methods }` so compartments auto-size cleanly. Use `uml-package` or `frames` to group modules.
            4. Model relationships using `connections` with clear labels (`"1..*"`, `"implements"`, `"extends"`, `"uses"`) and appropriate `pattern` (`"dashed"` for implements/dependencies, `"solid"` for associations/inheritance).
            5. Inspect `diagnostics` and `shapeBounds`, and call `render_board_image` to visually verify no compartment clipping or connector collisions before sharing the `boardId` and `boardPath`.
            """;

        return new PromptMessage
        {
            Role = Role.User,
            Content = new TextContentBlock { Text = text },
        };
    }

    [McpServerPrompt(Name = "brainstorm_session")]
    [Description(
        "Set up a collaborative Think Mode brainstorming board with themed frames, seed sticky notes, and a live session timer."
    )]
    public PromptMessage BrainstormSession(
        [Description("Brainstorming topic, workshop goal, or retrospective theme.")] string topic,
        [Description("Think Mode countdown timer in minutes (default 10).")] int timerMinutes = 10,
        [Description("Optional board title.")] string? boardName = null
    )
    {
        var titleHint = string.IsNullOrWhiteSpace(boardName)
            ? "Choose an engaging workshop board name"
            : $"Use the board name \"{boardName}\"";
        var timerSeconds = Math.Clamp(timerMinutes, 1, 240) * 60;

        var text = $"""
            Set up a collaborative brainstorming board in OpenDiagrammer for:
            {topic}

            Instructions:
            1. {titleHint}.
            2. Call `create_diagram` with `layout: "Grid"`, creating 2–4 thematic `frames` (e.g., Ideas, Questions, Risks, Next Steps) populated with starter `sticky-note` prompts using distinct `color` presets (`yellow`, `blue`, `green`, `pink`, `purple`).
            3. Then call `configure_think_mode` on the created `boardId` with `action: "start"`, `timerSeconds: {timerSeconds}`, and `viewerParticipation: true` so collaborators can immediately contribute sticky notes.
            4. Call `render_board_image` to visually verify the workspace layout, then share the `boardId`, `boardPath`, and active Think Mode settings.
            """;

        return new PromptMessage
        {
            Role = Role.User,
            Content = new TextContentBlock { Text = text },
        };
    }
}
