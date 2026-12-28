# OpenDiagrammer Improvement Roadmap

> **Purpose:** Living multi-milestone tracker for upgrading OpenDiagrammer across reliability, canvas ergonomics, styling/exporters, Diagram-as-Code/AI-MCP workflows, public sharing/embeds, Think Mode 2.0, and workspace/multiplayer polish.

---

## Milestone 1 — Sync Reliability, CRDT Undo/Redo, Security & Broken-Flow Fixes (Tier 1)
Status: `[x]`

- [x] Strict rich-text XSS sanitizer (allowlist DOMParser) & Frame plain-text Enter commit (`sanitizePlainText`)
- [x] Fix autosave snap-back (`initialCanvasData` decoupling + sequence guard)
- [x] Wire real CRDT `Y.UndoManager` undo/redo, upgrade `CrdtService` & `YDotNetDiagramCodec` to nested per-property `Y.Map`s, and fix `verticalAlign` CRDT sync
- [x] Server-side `BoardCrdtRoomManager` per-board actor (per-board locking, debounced SQL flush, shutdown flush, idle compaction) + `BoardHub` memory leak fixes (`ActivePresences`, `ConnectionBoards`)
- [x] Real offline-to-online reconnect sync (SignalR rejoin handshake + HTTP CRDT merge fallback + `ngsw-config.json` `/api/boards` + Dashboard `localStorage` cache)
- [x] Unify REST Revision Restore with CRDT-safe `RestoreRevisionWithRealtimeSyncBoardAsync`
- [x] Think Mode Viewer participation persistence, synced Pause/Resume & Facilitator Reveal, preserve `BoardSettingsDialog` fields & wire canvas `backgroundColor`/`backgroundOpacity`, hide Viewer snapshot form + `FormGroupDirective.resetForm`
- [x] Fix `/boards/{id}` -> `/board/{id}` notification deep links, remove unused `Client/package.json` dependencies (`chart.js`, `ng2-charts`, `@azure/msal-*`), fix `README.md` `docs/CONTRIBUTING.md` links & dev port docs

**Verification Log (Milestone 1):**
- Client ESLint (`npm run lint`): 0 errors
- Client Vitest (`npm test -- --watch=false`): 50 test files / 514 tests passed, 0 failed
- Client Production Build (`npm run build:production`): succeeded (`Client/dist/App.Client`)
- `Tests/Core.UnitTests` (`-c Release`): 93 passed, 0 failed
- `Tests/Infrastructure.UnitTests` (`-c Release`): 21 passed, 0 failed
- `Tests/API.IntegrationTests` (`-c Release`): 133 passed, 0 failed (including concurrent CRDT merge test)
- `Tests/Client.E2ETests` (`-c Release`): 21 passed, 0 failed (including 5 new tests in `Milestone1SyncAndReliabilityE2ETests`)

---

## Milestone 2 — Canvas Ergonomics, Selection/Frame UX, Smart Connectors & Refactor (Tier 2A)
Status: `[x]`

- [x] Viewport-clamped floating toolbars, connector Delete + Stroke Width controls, hide inapplicable Frame `B`/`I`/`U`, dark-mode snackbar styling
- [x] Single-click shape creation inside Frames, drag-to-size Frame & shape creation, auto-growing `text-block` + Text (`T`) on main toolbar, Frame/Connection/Shape z-order parity
- [x] Smart Connection Tool (`C`) anchor snapping, distributed perimeter ports, A\* obstacle-avoiding orthogonal routing (frontend + backend), curved self-loop & curved diagnostics parity
- [x] Decompose `CanvasComponent` into focused services/helpers + viewport culling

**Verification Log (Milestone 2):**
- Client ESLint (`npm run lint`): 0 errors
- Client Vitest (`npm test -- --watch=false`): 53 test files / 531 tests passed, 0 failed
- Client Production Build (`npm run build:production`): succeeded (`Client/dist/App.Client`)
- `Tests/Core.UnitTests` (`-c Release`): 96 passed, 0 failed
- `Tests/Infrastructure.UnitTests` (`-c Release`): 21 passed, 0 failed
- `Tests/API.IntegrationTests` (`-c Release`): 133 passed, 0 failed
- `Tests/Client.E2ETests` (`-c Release`): 25 passed, 0 failed (including 4 new tests in `Milestone2CanvasErgonomicsE2ETests`)

---

## Milestone 3 — Power-User Diagramming Controls, Styling, Navigation & Exporters (Tier 2B)
Status: `[x]`

- [x] Granular Fill / Stroke / Text color, transparent fill, shape border width & dash/dot style
- [x] UML & ERD connector markers (open arrow, hollow triangle, filled/hollow diamond, crow's foot) + `er-table` multi-row entity shape
- [x] Shape locking (`Ctrl+Shift+L`), multi-select bounding-box resize, Distribute H/V & Match Width/Height, right-click context menu
- [x] Image / SVG paste & drop (`image` shape with safe SVG sanitization)
- [x] Interactive Minimap, Zoom-to-Fit All (`Shift+1`) / Selection (`Shift+2`) + Zoom % preset dropdown, Find Text on Canvas (`Ctrl+F`), `?` Shortcut Cheat Sheet, Presentation Mode Arrow-Key frame stepping
- [x] JSON Snapshot Export & Import, Selection-Only Export, Multi-Page Frame Deck PDF Export, Export Scale (`1x`/`2x`/`4x`), Copy PNG/SVG to Clipboard, SVG inline `<b>/<i>/<u>` spans, themed connector pills, frame header bounds parity, emoji font in `API/Dockerfile`

**Verification Log (Milestone 3A):**
- Post-format sequential checks (`dotnet csharpier format .`, `npm run lint:fix`, `npm run format`):
  - `Client` lint (`eslint .`): passed (0 errors)
  - `Client` unit tests (`ng test --watch=false`): `54` files / `539` tests passed
  - `Client` production build (`npm run build:production`): succeeded
  - `Tests/Core.UnitTests` (`-c Release`): `100` passed (`0` failed, `0` skipped)
  - `Tests/Infrastructure.UnitTests` (`-c Release`): `21` passed (`0` failed, `0` skipped)
  - `Tests/API.IntegrationTests` (`-c Release`): `133` passed (`0` failed, `0` skipped)
  - `Tests/Client.E2ETests` (`-c Release`): `29` passed (`0` failed, `0` skipped)

**Verification Log (Milestone 3B / Milestone 3 Complete):**
- Post-format sequential checks (`dotnet csharpier format .`, `npm run lint:fix`, `npm run format`):
  - `Client` lint (`eslint .`): passed (0 errors)
  - `Client` unit tests (`ng test --watch=false`): `57` files / `555` tests passed
  - `Client` production build (`npm run build:production`): succeeded
  - `Tests/Core.UnitTests` (`-c Release`): `101` passed (`0` failed, `0` skipped)
  - `Tests/Infrastructure.UnitTests` (`-c Release`): `22` passed (`0` failed, `0` skipped)
  - `Tests/API.IntegrationTests` (`-c Release`): `133` passed (`0` failed, `0` skipped)
  - `Tests/Client.E2ETests` (`-c Release`): `32` passed (`0` failed, `0` skipped)

---

## Milestone 4 — Diagram-as-Code (Mermaid / SQL / OpenAPI) & Living Architecture MCP Superpowers (Tier 3A)
Status: `[x]`

- [x] Bidirectional Mermaid converter (`Core/Boards/MermaidDiagramConverter.cs`), REST + MCP `import_mermaid`/`export_mermaid`, collapsible Canvas Mermaid code drawer + paste auto-detect
- [x] SQL DDL -> `er-table` ERD & `docker-compose.yml`/OpenAPI -> Architecture importers (REST, MCP `import_sql_erd` / `import_architecture_spec`, UI Import Diagram dialog)
- [x] Clickable C4 drill-down links (`linkBoardId`, `linkFrameId`, `externalUrl`) on shapes across CRDT/UI/MCP
- [x] Showcase embedded `/api/mcp`, OAuth 2.1/PAT, Diagram-as-Code, and visual inspection loop in `README.md`

**Verification Log (Milestone 4A — Backend, MCP, C4 Links & README):**
- Formatted via `dotnet csharpier format .`
- `dotnet build -c Release API/App.API.csproj`: succeeded (`0` warnings, `0` errors)
- `Tests/Core.UnitTests` (`-c Release`): `115` passed (`0` failed, `0` skipped)
- `Tests/Infrastructure.UnitTests` (`-c Release`): `22` passed (`0` failed, `0` skipped)
- `Tests/API.IntegrationTests` (`-c Release`): `134` passed (`0` failed, `0` skipped)

**Verification Log (Milestone 4B / Milestone 4 Complete — incl. YDotNet 31-bit client ID tombstone fix):**
- Post-format sequential checks (`dotnet csharpier format ...`, `npm run lint:fix`, `npm run format`):
  - `Client` lint (`eslint .`): passed (0 errors)
  - `Client` unit tests (`ng test --watch=false`): `61` files / `572` tests passed
  - `Client` production build (`npm run build:production`): succeeded
  - `Tests/Core.UnitTests` (`-c Release`): `116` passed (`0` failed, `0` skipped)
  - `Tests/Infrastructure.UnitTests` (`-c Release`): `22` passed (`0` failed, `0` skipped)
  - `Tests/API.IntegrationTests` (`-c Release`): `134` passed (`0` failed, `0` skipped)
  - `Tests/Client.E2ETests` (`-c Release`): `35` passed (`0` failed, `0` skipped)

---

## Milestone 5 — Public Read-Only Share Links, Docs Embeds & Live Markdown SVG Endpoints (Tier 3B)
Status: `[x]`

- [x] `BoardShareLink` entity + EF migration, `IBoardShareLinkService`, management & public read endpoints (`/api/public/share/{token}`, `/svg`, `/png`), MCP `manage_share_links`
- [x] Public Links & Embed tab in `BoardMembersDialogComponent` (Share URL, iframe, Markdown SVG snippets) + `/share/:token` and `/embed/:token` routes

**Verification Log (Milestone 5):**
- EF Core migration `20261228094637_AddBoardShareLinks` generated, applied to local SQL Server, and formatted via `dotnet csharpier format Data/Migrations`
- Post-format sequential checks (`dotnet csharpier format .`, `npm run lint:fix`, `npm run format`):
  - `Client` lint (`eslint .`): passed (0 errors)
  - `Client` unit tests (`ng test --watch=false`): `62` files / `578` tests passed
  - `Client` production build (`npm run build:production`): succeeded
  - `Tests/Core.UnitTests` (`-c Release`): `116` passed (`0` failed, `0` skipped)
  - `Tests/Infrastructure.UnitTests` (`-c Release`): `22` passed (`0` failed, `0` skipped)
  - `Tests/API.IntegrationTests` (`-c Release`): `136` passed (`0` failed, `0` skipped)
  - `Tests/Client.E2ETests` (`-c Release`): `37` passed (`0` failed, `0` skipped)

---

## Milestone 6 — Think Mode 2.0: Guided Phases, Dot Voting & AI Affinity Synthesis (Tier 3C)
Status: `[x]`

- [x] Guided phases (`ideate`, `cluster`, `vote`, `discuss`), `votesPerUser`, true anonymous stickies, CRDT-backed dot votes + leaderboard highlight
- [x] One-click & MCP `synthesize_think_mode` affinity clustering into themed frames

**Verification Log (Milestone 6):**
- Post-format sequential checks (`dotnet csharpier format .`, `npm run lint:fix`, `npm run format`):
  - `Client` lint (`eslint .`): passed (0 errors)
  - `Client` unit tests (`ng test --watch=false`): `62` files / `583` tests passed
  - `Client` production build (`npm run build:production`): succeeded
  - `Tests/Core.UnitTests` (`-c Release`): `120` passed (`0` failed, `0` skipped)
  - `Tests/Infrastructure.UnitTests` (`-c Release`): `22` passed (`0` failed, `0` skipped)
  - `Tests/API.IntegrationTests` (`-c Release`): `136` passed (`0` failed, `0` skipped)
  - `Tests/Client.E2ETests` (`-c Release`): `38` passed (`0` failed, `0` skipped)

---

## Milestone 7 — Workspace Polish: Live Thumbnails, Templates, Duplicate, Revisions Preview, Presence Rings, Follow-Me & Canvas Comments (Tier 4)
Status: `[x]`

- [x] Live SVG board card thumbnails, Duplicate Board (REST + UI + MCP), Starter Templates Gallery, Favorites/Starred & URL query-param persistence
- [x] Revision History live SVG preview, Save as New Board, auto-checkpoint on Think Mode end
- [x] Wired `updatePresence` collaborator selection outlines + typing indicator, Click-Avatar-to-Follow (Spotlight Mode), `+N` presence overflow, `<app-notification-bell />` in board header
- [x] `BoardComment` entity + EF migration, SignalR comments, `@username` mentions wired to notifications + Web Push, Canvas comment pin tool (`K` — `M` remains Minimap) + thread popover + `?comment=` notification deep-link focus

**Verification Log (Milestone 7 — Phase 7A & 7B Complete):**
- Phase 7A EF migration: `20261228101228_AddBoardFavorites` (applied to local SQL Server & formatted)
- Phase 7B EF migration: `20261228103356_AddBoardComments` (applied to local SQL Server & formatted)
- Post-format sequential checks (`dotnet csharpier format .`, `npm run lint:fix`, `npm run format`):
  - `Client` lint (`eslint .`): passed (`0` errors)
  - `Client` unit tests (`ng test --watch=false`): `64` files / `593` tests passed
  - `Client` production build (`npm run build:production`): succeeded
  - `Tests/Core.UnitTests` (`-c Release`): `120` passed (`0` failed, `0` skipped)
  - `Tests/Infrastructure.UnitTests` (`-c Release`): `22` passed (`0` failed, `0` skipped)
  - `Tests/API.IntegrationTests` (`-c Release`): `144` passed (`0` failed, `0` skipped) — includes `27` MCP tools
  - `Tests/Client.E2ETests` (`-c Release`): `42` passed (`0` failed, `0` skipped)
