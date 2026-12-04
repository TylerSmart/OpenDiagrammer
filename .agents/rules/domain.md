# Domain Rules & Invariants

> **Purpose:** Application-specific domain entities, state rules, and collaboration invariants for **OpenDiagrammer** (`App.*`).

---

## 1. Core Domain Entities & Lifecycle

- **`User` (`AppUser` / `Users`):** Authenticated account entity with `Email`, `Username`, optional `PasswordHash`, `OidcSubject`, `OidcProvider`, plus server-synced theme preferences (`ThemeMode`, `ThemeSeedColor`, `ThemeStyle`) and `PersonalAccessTokens`.
- **`Board`:** Collaborative infinite-canvas diagram board owning metadata (`Name`, `Description`, `BackgroundType`, `BackgroundColor`, `BackgroundOpacity`, `Mode` (`Normal` / `Think`), `ThinkModeConfigJson`), `CrdtState` (`byte[]` Yjs state), and timestamps (`CreatedAt`, `ModifiedAt`, `LastOpenedAt`).
- **`BoardMember`:** Per-board RBAC membership joining `BoardId` + `UserId` with `BoardRole` (`Owner`, `Editor`, `Viewer`).
- **`BoardRevision`:** Point-in-time snapshot of a board's CRDT state/label for revision history browsing and restoration.
- **`PersonalAccessToken` (`pat_` prefix):** Scoped, revocable, SHA-256 hashed credentials managed in `/api/account/tokens` for embedded Streamable HTTP MCP (`/api/mcp`). Never accepted on standard REST or SignalR endpoints.

---

## 2. Authorization & Role Matrix

- Every board operation verifies membership via `IBoardService` / `BoardHub`:
  - **`Owner`**: Full control — read, edit canvas/CRDT, change board settings & mode, manage members/roles (`BoardMembersDialogComponent`), delete board.
  - **`Editor`**: Read and edit canvas/CRDT, create revisions, switch modes where permitted; cannot delete the board or manage members unless `Owner`.
  - **`Viewer`**: Read-only canvas access; CRDT mutations must be rejected server-side.
- Canvas Yjs binary updates flow through `YDotNet` (`CrdtMergeService`, `YDotNet.Native.*` runtime assets) and are persisted in EF Core (`Board.CrdtState`) and broadcast over SignalR (`BoardHub` mapped at both `/hubs/board` and `/api/hubs/board`).

---

## 3. MCP Tools (`BoardMcpTools`)

- Embedded MCP server at `/api/mcp` exposes authenticated board tools scoped to `IUserContext.UserId`:
  - `list_boards` (read-only)
  - `get_board` (read-only)
  - `create_board`
  - `list_board_revisions` (read-only)
- PATs authenticate only against `/api/mcp`; SignalR `/hubs/board` and `/api/hubs/board` authenticate via standard JWT (including `?access_token=` query string for WebSockets).
