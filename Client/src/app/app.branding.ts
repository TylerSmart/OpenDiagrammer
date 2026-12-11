/**
 * Project-specific branding constants.
 *
 * When initializing a new project from this template (or maintaining a downstream fork),
 * keep all frontend brand names, icons, and localStorage prefixes in this file so shared
 * components and services merge cleanly without conflicts.
 */
export const APP_NAME = 'OpenDiagrammer';
export const APP_STORAGE_PREFIX = 'open-diagrammer';
export const APP_BRAND_ICON = 'account_tree';
export const APP_BRAND_MARK_SRC: string | null = 'branding/mark-current-color.svg';
export const APP_BRAND_MARK_LIGHT_SRC: string | null = 'branding/mark-mono-black.svg';
export const APP_LOGIN_SUBTITLE = 'Sign in to collaborate on diagrams in real time';
export const APP_REGISTER_SUBTITLE =
  'Create an account to create boards and collaborate on diagrams in real time';
export const APP_PWA_SUBTITLE = 'Add to your Home Screen for quick, full-screen access';
export const APP_PUSH_DESCRIPTION =
  'Receive push notifications on this device when someone shares a board with you or updates your board role.';
export const APP_PWA_SUPPRESS_UPDATE_URL_SEGMENTS: readonly string[] = ['/board/'];

export const APP_PREVIEW_HEADING = 'OpenDiagrammer Studio';
export const APP_PREVIEW_CHIP = 'Live Sync';
export const APP_PREVIEW_BODY =
  'Preview how your Material 3 palette and typography look across boards, frames, and collaborative tools.';
export const APP_PREVIEW_PRIMARY_ICON = 'add';
export const APP_PREVIEW_PRIMARY_LABEL = 'New Board';
export const APP_PREVIEW_SECONDARY_ICON = 'psychology';
export const APP_PREVIEW_SECONDARY_LABEL = 'Think Mode';

export const APP_FONT_SAMPLES: Readonly<
  Record<'roboto' | 'roboto-mono' | 'caveat' | 'share-tech' | 'pacifico', string>
> = {
  roboto: 'System Architecture > API Gateway > Auth Service',
  'roboto-mono': 'node_04 -> edge_12 · (x: 420, y: 180)',
  caveat: 'Brainstorming & whiteboard sticky notes',
  'share-tech': 'FRAME 01 // FLOWCHART // 100% ZOOM',
  pacifico: 'Creative Design Workshop',
};

export const APP_MCP_DESCRIPTION =
  'Personal access tokens allow external tools and AI agents (such as Antigravity, Claude Desktop, or Open WebUI) to securely read, create, and update boards, shapes, connectors, and frames in OpenDiagrammer via the Model Context Protocol (MCP).';
export const APP_MCP_PLACEHOLDER = 'e.g. Antigravity Diagramming Agent';
export const APP_MCP_CAPABILITIES: readonly { readonly icon: string; readonly label: string }[] = [
  { icon: 'space_dashboard', label: 'Boards & Frames' },
  { icon: 'account_tree', label: 'Shapes & Connectors' },
  { icon: 'psychology', label: 'Think Mode' },
  { icon: 'history', label: 'Revisions & Export' },
];
