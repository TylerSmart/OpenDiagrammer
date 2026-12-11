# Domain Rules & Invariants

> **Purpose:** Application-specific domain entities, state rules, and collaboration invariants for **OpenDiagrammer** (`App.*`).

---

## 1. Core Domain Entities & Lifecycle

- **`User` (`IAuditable`):**
  - Stores local credentials (`Email`, `NormalizedEmail`, `Username`, `NormalizedUsername`, `PasswordHash`), `IsAdmin` privilege flag (granted automatically to the first registered user), and optional external OIDC identity (`ExternalProvider`, `ExternalSubjectId`).
  - Persists user-level UI preferences in `ThemeSettings` via `AccountController` (`/api/account/theme`).
- **`UserInvite` (`IAuditable`):**
  - Stores single-use, expiring, SHA-256 hashed invitation tokens (`inv_...` prefix, `TokenPrefix`, `TokenHash`, optional `Email`/`NormalizedEmail`, `ExpiresAt`, `RedeemedAt`, `RedeemedByUserId`, `RevokedAt`) created by Admin users via `/api/account/invites`.
  - Controls account onboarding when `Authentication:Registration:Mode` is `FirstUserOnly` (Production default) or `InviteOnly`.
- **`Board`:** Collaborative infinite-canvas diagram board owning metadata (`Name`, `Description`, `BackgroundType`, `BackgroundColor`, `BackgroundOpacity`, `Mode` (`Normal` / `Think`), `ThinkModeConfigJson`), `CrdtState` (`byte[]` Yjs state), and timestamps (`CreatedAt`, `ModifiedAt`, `LastOpenedAt`).
- **`BoardMember`:** Per-board RBAC membership joining `BoardId` + `UserId` with `BoardRole` (`Owner`, `Admin`, `Editor`, `Viewer`).
- **`BoardRevision`:** Point-in-time snapshot of a board's CRDT state/label for revision history browsing and restoration.
- **`PersonalAccessToken` (`IAuditable`, `pat_` prefix):** Scoped, revocable, SHA-256 hashed credentials managed in `/api/account/tokens` for embedded Streamable HTTP MCP (`/api/mcp`). Never accepted on standard REST or SignalR endpoints.

---

## 2. Authorization & Role Matrix

- Every board operation verifies membership via `IBoardService` / `BoardHub`:
  - **`Owner`**: Full control — read, edit canvas/CRDT, change board settings & mode, manage members/roles (`BoardMembersDialogComponent`), delete board.
  - **`Editor`**: Read and edit canvas/CRDT, create revisions, switch modes where permitted; cannot delete the board or manage members unless `Owner`.
  - **`Viewer`**: Read-only canvas access; CRDT mutations must be rejected server-side.
- Sharing a board (`AddMemberAsync`) or updating a member's role (`UpdateMemberRoleAsync`) dispatches non-fatal PWA Web Push notifications to the affected collaborator (deep-linked to `/boards/{boardId}`, skipping self-actions).
- Canvas Yjs binary updates flow through `YDotNet` (`CrdtMergeService`, `YDotNet.Native.*` runtime assets) and are persisted in EF Core (`Board.CrdtState`) and broadcast over SignalR (`BoardHub` mapped at both `/hubs/board` and `/api/hubs/board`).

---

## 3. MCP Server (`API/Mcp/`)

- Embedded Streamable HTTP MCP server at `/api/mcp` exposes authenticated diagramming tools, prompts, and resources scoped to `IUserContext.UserId` and backed by `YDotNetDiagramCodec`, `DiagramGeometryAnalyzer`, `IBoardImageRenderer` (`SkiaBoardImageRenderer`), and `IBoardRealtimeNotifier` (SignalR live sync):
  - **Discovery & Metadata:** `get_diagram_catalog`, `list_boards`, `get_board` (live CRDT-decoded diagram without raw binary `CrdtState`, including `shapeBounds`, `connectionRoutes`, and `diagnostics`), `create_board`, `update_board_settings`, `delete_board`
  - **Diagram Creation & Editing:** `create_diagram`, `apply_diagram_changes`, `upsert_shapes`, `connect_shapes`, `create_frame`, `delete_diagram_elements`, `auto_layout_diagram` (mutations return `bounds`, `shapeBounds`, `connectionRoutes`, and `diagnostics`)
  - **Collaboration, Revisions, Export & Visual Inspection:** `configure_think_mode`, `list_board_revisions`, `create_board_revision`, `restore_board_revision`, `export_board_svg`, `render_board_image` (returns PNG `ImageContentBlock` + geometry/diagnostics metadata), `manage_board_members`
  - **MCP Prompts & Resources:** `architecture_diagram`, `flowchart_diagram`, `uml_class_diagram`, `brainstorm_session`; `opendiagrammer://catalog/shapes-and-styles`, `opendiagrammer://boards/{boardId}/svg`, and `opendiagrammer://boards/{boardId}/image`
- PATs (`pat_...`) and MCP OAuth access tokens authenticate only against `/api/mcp`; SignalR `/hubs/board` and `/api/hubs/board` authenticate via standard JWT (including `?access_token=` query string for WebSockets).
