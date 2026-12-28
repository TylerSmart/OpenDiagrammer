export enum BoardRole {
  Owner = 0,
  Admin = 1,
  Editor = 2,
  Viewer = 3,
}

export enum BoardBackgroundType {
  GridLines = 0,
  GridDots = 1,
  None = 2,
}

export enum BoardMode {
  Normal = 0,
  ThinkMode = 1,
}

export interface BoardMemberDto {
  id: string;
  boardId: string;
  userId: string;
  username: string;
  email: string;
  role: BoardRole;
  createdAt: string;
}

export interface BoardSummaryDto {
  id: string;
  name: string;
  description: string | null;
  ownerId: string;
  ownerUsername: string;
  userRole: BoardRole;
  backgroundType: BoardBackgroundType;
  backgroundColor: string | null;
  backgroundOpacity: number;
  mode: BoardMode;
  memberCount: number;
  createdAt: string;
  modifiedAt: string;
  isFavorite?: boolean;
}

export interface BoardDetailDto {
  id: string;
  name: string;
  description: string | null;
  ownerId: string;
  ownerUsername: string;
  userRole: BoardRole;
  backgroundType: BoardBackgroundType;
  backgroundColor: string | null;
  backgroundOpacity: number;
  mode: BoardMode;
  thinkModeConfigJson: string | null;
  canvasDataJson: string | null;
  createdAt: string;
  modifiedAt: string;
  members: BoardMemberDto[];
  crdtState?: string | null;
}

export interface UserPresenceDto {
  userId: string;
  username: string;
  color: string;
  role: BoardRole;
  isTyping?: boolean;
  activeSelectionId?: string | null;
}

export interface CanvasCursorDto {
  userId: string;
  username: string;
  color: string;
  x: number;
  y: number;
}

export interface CanvasViewportDto {
  userId: string;
  username: string;
  color: string;
  panX: number;
  panY: number;
  zoom: number;
}

export interface BoardSyncInitDto {
  boardId: string;
  userRole: BoardRole;
  crdtState?: string | null;
  presences: UserPresenceDto[];
}

export interface CreateBoardRequest {
  name: string;
  description?: string | null;
  backgroundType?: BoardBackgroundType;
  backgroundColor?: string | null;
  backgroundOpacity?: number | null;
  canvasDataJson?: string | null;
}

export interface UpdateBoardRequest {
  name: string;
  description?: string | null;
  backgroundType: BoardBackgroundType;
  backgroundColor?: string | null;
  backgroundOpacity: number;
  mode: BoardMode;
  thinkModeConfigJson?: string | null;
  canvasDataJson?: string | null;
}

export interface UpdateCanvasDataRequest {
  canvasDataJson: string | null;
}

export interface TransferOwnershipRequest {
  newOwnerId: string;
}

export interface AddBoardMemberRequest {
  emailOrUsername: string;
  role: BoardRole;
}

export interface UpdateBoardMemberRoleRequest {
  role: BoardRole;
}

export function getRoleName(role: BoardRole): string {
  switch (role) {
    case BoardRole.Owner:
      return 'Owner';
    case BoardRole.Admin:
      return 'Admin';
    case BoardRole.Editor:
      return 'Editor';
    case BoardRole.Viewer:
      return 'Viewer';
    default:
      return 'Unknown';
  }
}

export function canManageBoardSettings(role: BoardRole): boolean {
  return role === BoardRole.Owner || role === BoardRole.Admin;
}

export function canManageMembers(role: BoardRole): boolean {
  return role === BoardRole.Owner || role === BoardRole.Admin;
}

export function canDeleteBoard(role: BoardRole): boolean {
  return role === BoardRole.Owner;
}

export function canChangeBoardMode(role: BoardRole): boolean {
  return role === BoardRole.Owner || role === BoardRole.Admin;
}

export interface ThinkModeGroup {
  id: string;
  name: string;
  memberUsernames: string[];
}

export type ThinkModePhase = 'ideate' | 'cluster' | 'vote' | 'discuss';

export interface ThinkModeConfig {
  timerSeconds?: number;
  timerStartedAt?: string | null;
  timerEndsAt?: string | null;
  isTimerRunning?: boolean;
  pausedRemainingSeconds?: number | null;
  viewerParticipation?: boolean;
  hideOthersWriting?: boolean;
  facilitatorReveal?: boolean;
  groups?: ThinkModeGroup[];
  phase?: ThinkModePhase;
  votesPerUser?: number;
  anonymousStickies?: boolean;
}

export interface ThinkModeClusterSummaryDto {
  frameId: string;
  title: string;
  stickyNoteIds: string[];
  totalVotes: number;
}

export interface ThinkModeVotedIdeaDto {
  shapeId: string;
  text: string;
  voteCount: number;
  clusterTitle: string | null;
}

export interface ThinkModeSynthesisResultDto {
  boardId: string;
  boardName: string;
  clustersCreated: number;
  stickyNotesClustered: number;
  totalVotesCounted: number;
  clusters: ThinkModeClusterSummaryDto[];
  topVotedIdeas: ThinkModeVotedIdeaDto[];
}

export interface SynthesizeThinkModeRequest {
  clusters?: { title: string; shapeIds: string[]; color?: string }[] | null;
  applyClusterColors?: boolean;
  saveRevisionTitle?: string | null;
}

export interface BoardRevisionSummaryDto {
  id: string;
  boardId: string;
  title: string;
  description?: string | null;
  createdById: string;
  createdByUsername: string;
  createdAt: string;
}

export interface BoardRevisionDto {
  id: string;
  boardId: string;
  title: string;
  description?: string | null;
  createdById: string;
  createdByUsername: string;
  canvasDataJson?: string | null;
  crdtState?: string | null;
  createdAt: string;
}

export interface CreateBoardRevisionRequest {
  title: string;
  description?: string | null;
}

export function canManageRevisions(role: BoardRole): boolean {
  return role === BoardRole.Owner || role === BoardRole.Admin;
}

export function canCreateRevision(role: BoardRole): boolean {
  return role === BoardRole.Owner || role === BoardRole.Admin || role === BoardRole.Editor;
}

export type DiagramLayoutModeName = 'TopToBottom' | 'LeftToRight' | 'Grid' | 'Manual';

export interface ExportMermaidResultDto {
  boardId: string;
  boardName: string;
  diagramType: string;
  mermaidCode: string;
}

export interface ImportBoardMermaidRequest {
  mermaidCode: string;
  replaceExisting?: boolean;
  layout?: DiagramLayoutModeName | null;
}

export interface ImportBoardSqlErdRequest {
  sqlDdl: string;
  replaceExisting?: boolean;
  layout?: DiagramLayoutModeName | null;
}

export interface ImportBoardArchitectureRequest {
  specContent: string;
  format?: 'auto' | 'docker-compose' | 'openapi';
  replaceExisting?: boolean;
  layout?: DiagramLayoutModeName | null;
}

export interface DiagramMutationResultDto {
  boardId: string;
  boardName: string;
  boardPath: string;
  totalShapes: number;
  totalFrames: number;
  totalConnections: number;
  upsertedShapeIds: string[];
  upsertedConnectionIds: string[];
  deletedShapeIds: string[];
  deletedConnectionIds: string[];
}

export interface BoardShareLinkDto {
  id: string;
  boardId: string;
  token: string;
  label: string | null;
  frameId: string | null;
  allowEmbed: boolean;
  expiresAt: string | null;
  revokedAt: string | null;
  createdById: string;
  createdByUsername: string;
  createdAt: string;
  isActive: boolean;
}

export interface CreateBoardShareLinkRequest {
  label?: string | null;
  frameId?: string | null;
  allowEmbed?: boolean;
  expiresAt?: string | null;
  expiresInDays?: number | null;
}

export interface PublicSharedBoardDto {
  boardId: string;
  boardName: string;
  description: string | null;
  backgroundType: BoardBackgroundType;
  backgroundColor: string | null;
  backgroundOpacity: number;
  frameId: string | null;
  allowEmbed: boolean;
  canvasDataJson: string | null;
  modifiedAt: string;
}

export interface BoardCommentDto {
  id: string;
  boardId: string;
  parentCommentId: string | null;
  shapeId: string | null;
  worldX: number;
  worldY: number;
  body: string;
  authorId: string;
  authorUsername: string;
  isResolved: boolean;
  resolvedAt: string | null;
  resolvedById: string | null;
  resolvedByUsername: string | null;
  createdAt: string;
  modifiedAt: string;
}

export interface CreateBoardCommentRequest {
  body: string;
  worldX?: number;
  worldY?: number;
  parentCommentId?: string | null;
  shapeId?: string | null;
}
