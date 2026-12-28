<p align="center">
  <img src="docs/branding/social-banner-1280x640.svg" alt="OpenDiagrammer — Real-time collaborative canvas, offline CRDT sync &amp; structured ideation" width="100%" />
</p>

# OpenDiagrammer

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
[![Docker Image](https://img.shields.io/badge/ghcr.io-tylersmart%2Fopendiagrammer-blue?logo=docker)](https://github.com/TylerSmart/OpenDiagrammer/pkgs/container/opendiagrammer)
[![Publish Docker](https://github.com/TylerSmart/OpenDiagrammer/actions/workflows/docker-publish.yml/badge.svg)](https://github.com/TylerSmart/OpenDiagrammer/actions/workflows/docker-publish.yml)

**OpenDiagrammer** is an open-source, self-hostable collaborative diagramming canvas inspired by Miro and Lucidchart. It empowers teams and individuals to maintain named diagram boards with real-time multiplayer editing, live cursors, offline resilience via CRDTs, structured brainstorm sessions, and granular permission controls.

---

## Features

- **Infinite Canvas & Flexible Drawing**: Create flowcharts, system diagrams, mind maps, and wireframes with customizable shapes, rich text, colors, and connection arrows.
- **Real-Time Multiplayer Collaboration**: Work together simultaneously with live cursor tracking, presence indicators, and instant canvas updates powered by SignalR.
- **Offline-First & Conflict-Free**: Keep diagramming seamlessly without an internet connection. Changes sync automatically upon reconnecting using CRDTs (Yjs).
- **Think Mode**: Facilitate structured team ideation with timers, sticky notes, and brainstorm phases.
- **Role-Based Access Control**: Securely collaborate with project members using fine-grained board permissions (Owner, Admin, Editor, Viewer).
- **Single Sign-On (SSO / OIDC)**: Authenticate with local email/password or connect your external identity provider (Google, Authentik, Keycloak, or Microsoft Entra ID).
- **Exporting & Snapshots**: Export your boards to PNG, SVG, PDF, Mermaid, or JSON board snapshots with complete revision history.
- **Diagram-as-Code & C4 Links**: Import and export Mermaid (`flowchart`, `classDiagram`, `erDiagram`), turn SQL DDL into crow's-foot ERDs, convert `docker-compose` / OpenAPI specs into tiered architecture diagrams, and link shapes to child boards, frames, or external URLs.
- **AI-Native (Embedded MCP Server)**: Built-in Model Context Protocol server at `/api/mcp` with OAuth 2.1 (PKCE + DCR), personal access tokens, Diagram-as-Code tools, layout diagnostics, and server-side PNG rendering for visual self-inspection.
- **Self-Hostable Anywhere**: Packaged as a unified, production-ready multi-arch Docker container (`linux/amd64` and `linux/arm64`).

---

## AI-Native Diagramming (Embedded MCP Server)

OpenDiagrammer ships with a built-in **Model Context Protocol (MCP)** server mounted at **`/api/mcp`**. Connect Claude, Cursor, VS Code Copilot, or any MCP-compatible agent to create, inspect, refine, and export live collaborative boards synced instantly via Yjs CRDTs and SignalR.

### Authentication

- **OAuth 2.1 (PKCE + Dynamic Client Registration)**: Works out of the box with MCP clients that support interactive browser sign-in against your OpenDiagrammer instance.
- **Personal Access Tokens (`od_pat_...`)**: Create scoped tokens in **Account Settings → Personal Access Tokens** for headless scripts and CLI clients.

Example MCP client configuration:

```json
{
  "mcpServers": {
    "opendiagrammer": {
      "url": "https://your-opendiagrammer.example.com/api/mcp",
      "headers": {
        "Authorization": "Bearer od_pat_your_token_here"
      }
    }
  }
}
```

### Visual Self-Inspection Loop

Unlike blind text-to-diagram tools, OpenDiagrammer gives agents real geometric feedback and rendered pixels:

1. **`create_diagram`** — Build a full board (frames, shapes, UML/ER compartments, connectors, auto-layout) in a single call.
2. **`diagnostics`** — Every read/mutation tool returns structured `overlappingShapes`, `sharedConnectorTrunks`, and `connectorShapeCrossings` reports alongside `shapeBounds` and `connectionRoutes`.
3. **`render_board_image`** — Server-side Skia rasterization returns a live PNG preview (with optional `includeAnnotations: true` IDs and coordinate grid) directly to the agent.
4. **`apply_diagram_changes`** — Iteratively nudge shapes, add orthogonal waypoints, or update C4 drill-down links until the diagram is clean and legible.

### Diagram-as-Code & Live Resources

- **Mermaid**: `import_mermaid`, `export_mermaid`, and live resource `opendiagrammer://boards/{boardId}/mermaid` (plus `GET /api/boards/{id}/mermaid` and `POST /api/boards/{id}/import/mermaid`).
- **SQL DDL to ERD**: `import_sql_erd` (`POST /api/boards/{id}/import/sql-erd`) converts `CREATE TABLE` and `FOREIGN KEY` statements into `er-table` shapes with crow's-foot cardinality markers.
- **Architecture Specs**: `import_architecture_spec` (`POST /api/boards/{id}/import/architecture`) turns `docker-compose.yml` or OpenAPI 3.x / Swagger 2.0 JSON/YAML into tiered architecture diagrams.
- **C4 Drill-Down Links**: Attach `linkBoardId`, `linkFrameId`, or `externalUrl` (`http`/`https`) to shapes so high-level system contexts link directly into container/component boards and docs.
- **Vector & Image Resources**: `opendiagrammer://catalog/shapes-and-styles`, `opendiagrammer://boards/{boardId}/svg`, and `opendiagrammer://boards/{boardId}/image`.

---

## Tech Stack

| Layer          | Technology                                                                                          |
| -------------- | --------------------------------------------------------------------------------------------------- |
| **Frontend**   | [Angular 22](https://angular.dev/), TypeScript, [Yjs](https://yjs.dev/) (CRDTs), HTML5 Canvas & SVG |
| **Backend**    | [ASP.NET Core 10](https://dotnet.microsoft.com/), SignalR, [Scalar](https://scalar.com/) OpenAPI    |
| **Data & ORM** | [Microsoft SQL Server](https://www.microsoft.com/sql-server), Entity Framework Core                 |
| **Packaging**  | Docker, Docker Compose, Multi-Arch Container Images via GitHub Actions                              |

---

## Quick Start (Docker)

You can launch OpenDiagrammer in seconds using Docker Compose:

```yaml
name: open-diagrammer-prod

services:
  api:
    image: ghcr.io/tylersmart/opendiagrammer:latest
    container_name: open-diagrammer-api
    restart: unless-stopped
    ports:
      - "62949:8080"
    environment:
      ASPNETCORE_ENVIRONMENT: Production
      ASPNETCORE_HTTP_PORTS: 8080
      ConnectionStrings__DefaultConnection: "Server=sqlserver;Database=OpenDiagrammer;User Id=sa;Password=YourStrongPassword123!_MustIncludeCaps;TrustServerCertificate=True;"
      Authentication__Jwt__Secret: "ReplaceWithAStrongSecretKeyAtLeast32CharactersLong!"
    depends_on:
      sqlserver:
        condition: service_healthy

  sqlserver:
    image: mcr.microsoft.com/mssql/server:2022-latest
    container_name: open-diagrammer-sqlserver
    restart: unless-stopped
    environment:
      ACCEPT_EULA: "Y"
      MSSQL_SA_PASSWORD: "YourStrongPassword123!_MustIncludeCaps"
      MSSQL_PID: "Developer"
    volumes:
      - sqlserver_data:/var/opt/mssql
    healthcheck:
      test:
        [
          "CMD-SHELL",
          "/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'YourStrongPassword123!_MustIncludeCaps' -C -Q 'SELECT 1' -b -o /dev/null",
        ]
      interval: 5s
      timeout: 5s
      retries: 24
      start_period: 20s

volumes:
  sqlserver_data:
```

Run:

```bash
docker compose up -d
```

Open `http://localhost:62949` in your web browser.

---

## Documentation

For comprehensive guides on deployment, configuration, backups, and development, please refer to our dedicated documentation:

- 🐳 **[Production Docker Deployment Guide](docs/deployment/docker-deployment.md)** — Step-by-step production deployment with reverse proxies (Nginx, Caddy, Traefik, Cloudflare Tunnel), automated backups, and environment tuning.
- 🚀 **[TrueNAS Scale Deployment Guide](docs/deployment/truenas-scale.md)** — Native Docker Compose setup for TrueNAS Scale (Electric Eel 24.10+) and Dragonfish (24.04), ZFS datasets, and automated snapshots.
- 🔐 **[OIDC & SSO Authentication Guide](docs/deployment/oidc-authentication.md)** — Configure Single Sign-On with Google OAuth 2.0, Authentik, Keycloak, or Microsoft Entra ID.
- 🛠️ **[Contributing & Development Guide](docs/CONTRIBUTING.md)** — Workstation setup (.NET 10 & Angular 22), database migrations (EF Core), code styling, test execution, and pull request guidelines.
- 🏷️ **[Versioning & Release Guide](docs/releasing.md)** — Cutting versioned `v*.*.*` releases via Git tags or GitHub Releases to publish GHCR images.
- 🎨 **[Brand Assets & Monochrome Guidelines](docs/branding/README.md)** — VectorCraft master brand suite, monochrome SVG/PNG assets, and Material 3 adaptive tokens.

---

## Contributing

Contributions of any kind are welcomed and appreciated! Please see our **[Contributing Guide](docs/CONTRIBUTING.md)** for detailed instructions on getting started with local development and submitting pull requests.

---

## License

OpenDiagrammer is free and open-source software licensed under the **[MIT License](LICENSE)**.
