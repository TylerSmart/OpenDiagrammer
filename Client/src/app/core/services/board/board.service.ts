import { Service, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, map } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  AddBoardMemberRequest,
  BoardCommentDto,
  BoardDetailDto,
  BoardMemberDto,
  BoardRevisionDto,
  BoardRevisionSummaryDto,
  BoardShareLinkDto,
  BoardSummaryDto,
  CreateBoardCommentRequest,
  CreateBoardRequest,
  CreateBoardRevisionRequest,
  CreateBoardShareLinkRequest,
  DiagramMutationResultDto,
  ExportMermaidResultDto,
  ImportBoardArchitectureRequest,
  ImportBoardMermaidRequest,
  ImportBoardSqlErdRequest,
  PublicSharedBoardDto,
  SynthesizeThinkModeRequest,
  ThinkModeSynthesisResultDto,
  TransferOwnershipRequest,
  UpdateBoardMemberRoleRequest,
  UpdateBoardRequest,
  UpdateCanvasDataRequest,
} from '../../models/board.models';

@Service()
export class BoardService {
  private readonly http = inject(HttpClient);

  getBoards(includeAll = false): Observable<BoardSummaryDto[]> {
    const endpoint = includeAll ? '/boards?includeAll=true' : '/boards';
    return this.http.get<BoardSummaryDto[]>(apiUrl(endpoint));
  }

  getBoardById(id: string): Observable<BoardDetailDto> {
    return this.http.get<BoardDetailDto>(apiUrl(`/boards/${id}`));
  }

  createBoard(request: CreateBoardRequest): Observable<BoardDetailDto> {
    return this.http.post<BoardDetailDto>(apiUrl('/boards'), request);
  }

  updateBoard(id: string, request: UpdateBoardRequest): Observable<BoardDetailDto> {
    return this.http.put<BoardDetailDto>(apiUrl(`/boards/${id}`), request);
  }

  updateCanvasData(id: string, request: UpdateCanvasDataRequest): Observable<BoardDetailDto> {
    return this.http.put<BoardDetailDto>(apiUrl(`/boards/${id}/canvas`), request);
  }

  updateCrdtState(id: string, crdtState: string): Observable<BoardDetailDto> {
    return this.http.put<BoardDetailDto>(apiUrl(`/boards/${id}/crdt`), { crdtState });
  }

  deleteBoard(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/boards/${id}`));
  }

  transferOwnership(
    id: string,
    request: TransferOwnershipRequest,
  ): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(apiUrl(`/boards/${id}/transfer-ownership`), request);
  }

  getMembers(boardId: string): Observable<BoardMemberDto[]> {
    return this.http.get<BoardMemberDto[]>(apiUrl(`/boards/${boardId}/members`));
  }

  addMember(boardId: string, request: AddBoardMemberRequest): Observable<BoardMemberDto> {
    return this.http.post<BoardMemberDto>(apiUrl(`/boards/${boardId}/members`), request);
  }

  updateMemberRole(
    boardId: string,
    userId: string,
    request: UpdateBoardMemberRoleRequest,
  ): Observable<BoardMemberDto> {
    return this.http.put<BoardMemberDto>(apiUrl(`/boards/${boardId}/members/${userId}`), request);
  }

  removeMember(boardId: string, userId: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/boards/${boardId}/members/${userId}`));
  }

  getRevisions(boardId: string): Observable<BoardRevisionSummaryDto[]> {
    return this.http.get<BoardRevisionSummaryDto[]>(apiUrl(`/boards/${boardId}/revisions`));
  }

  getRevision(boardId: string, revisionId: string): Observable<BoardRevisionDto> {
    return this.http.get<BoardRevisionDto>(apiUrl(`/boards/${boardId}/revisions/${revisionId}`));
  }

  createRevision(
    boardId: string,
    request: CreateBoardRevisionRequest,
  ): Observable<BoardRevisionDto> {
    return this.http.post<BoardRevisionDto>(apiUrl(`/boards/${boardId}/revisions`), request);
  }

  restoreRevision(boardId: string, revisionId: string): Observable<BoardDetailDto> {
    return this.http.post<BoardDetailDto>(
      apiUrl(`/boards/${boardId}/revisions/${revisionId}/restore`),
      {},
    );
  }

  exportMermaid(boardId: string, type?: string): Observable<ExportMermaidResultDto> {
    const query = type ? `?type=${encodeURIComponent(type)}` : '';
    return this.http.get<ExportMermaidResultDto>(apiUrl(`/boards/${boardId}/mermaid${query}`));
  }

  importMermaid(
    boardId: string,
    request: ImportBoardMermaidRequest,
  ): Observable<DiagramMutationResultDto> {
    return this.http.post<DiagramMutationResultDto>(
      apiUrl(`/boards/${boardId}/import/mermaid`),
      request,
    );
  }

  importSqlErd(
    boardId: string,
    request: ImportBoardSqlErdRequest,
  ): Observable<DiagramMutationResultDto> {
    return this.http.post<DiagramMutationResultDto>(
      apiUrl(`/boards/${boardId}/import/sql-erd`),
      request,
    );
  }

  importArchitecture(
    boardId: string,
    request: ImportBoardArchitectureRequest,
  ): Observable<DiagramMutationResultDto> {
    return this.http.post<DiagramMutationResultDto>(
      apiUrl(`/boards/${boardId}/import/architecture`),
      request,
    );
  }

  getShareLinks(boardId: string): Observable<BoardShareLinkDto[]> {
    return this.http.get<BoardShareLinkDto[]>(apiUrl(`/boards/${boardId}/share-links`));
  }

  createShareLink(
    boardId: string,
    request: CreateBoardShareLinkRequest,
  ): Observable<BoardShareLinkDto> {
    return this.http.post<BoardShareLinkDto>(apiUrl(`/boards/${boardId}/share-links`), request);
  }

  revokeShareLink(boardId: string, shareLinkId: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/boards/${boardId}/share-links/${shareLinkId}`));
  }

  getPublicSharedBoard(token: string): Observable<PublicSharedBoardDto> {
    return this.http.get<PublicSharedBoardDto>(
      apiUrl(`/public/share/${encodeURIComponent(token)}`),
    );
  }

  synthesizeThinkMode(
    boardId: string,
    request: SynthesizeThinkModeRequest = {},
  ): Observable<ThinkModeSynthesisResultDto> {
    return this.http.post<ThinkModeSynthesisResultDto>(
      apiUrl(`/boards/${boardId}/think-mode/synthesize`),
      request,
    );
  }

  getBoardThumbnailSvg(boardId: string, isDark: boolean): Observable<string | null> {
    const theme = isDark ? 'dark' : 'light';
    return this.http
      .get(apiUrl(`/boards/${boardId}/thumbnail?theme=${theme}`), {
        responseType: 'text',
        observe: 'response',
      })
      .pipe(map((resp) => (resp.status === 204 || !resp.body ? null : resp.body)));
  }

  duplicateBoard(boardId: string, name?: string | null): Observable<BoardDetailDto> {
    return this.http.post<BoardDetailDto>(apiUrl(`/boards/${boardId}/duplicate`), {
      name: name ?? null,
    });
  }

  favoriteBoard(boardId: string): Observable<{ boardId: string; isFavorite: boolean }> {
    return this.http.post<{ boardId: string; isFavorite: boolean }>(
      apiUrl(`/boards/${boardId}/favorite`),
      {},
    );
  }

  unfavoriteBoard(boardId: string): Observable<{ boardId: string; isFavorite: boolean }> {
    return this.http.delete<{ boardId: string; isFavorite: boolean }>(
      apiUrl(`/boards/${boardId}/favorite`),
    );
  }

  getRevisionSvg(boardId: string, revisionId: string, isDark: boolean): Observable<string | null> {
    const theme = isDark ? 'dark' : 'light';
    return this.http
      .get(apiUrl(`/boards/${boardId}/revisions/${revisionId}/svg?theme=${theme}`), {
        responseType: 'text',
        observe: 'response',
      })
      .pipe(map((resp) => (resp.status === 204 || !resp.body ? null : resp.body)));
  }

  restoreRevisionAsNewBoard(
    boardId: string,
    revisionId: string,
    name?: string | null,
  ): Observable<BoardDetailDto> {
    return this.http.post<BoardDetailDto>(
      apiUrl(`/boards/${boardId}/revisions/${revisionId}/restore-as-new`),
      { name: name ?? null },
    );
  }

  getComments(boardId: string): Observable<BoardCommentDto[]> {
    return this.http.get<BoardCommentDto[]>(apiUrl(`/boards/${boardId}/comments`));
  }

  createComment(boardId: string, request: CreateBoardCommentRequest): Observable<BoardCommentDto> {
    return this.http.post<BoardCommentDto>(apiUrl(`/boards/${boardId}/comments`), request);
  }

  resolveComment(
    boardId: string,
    commentId: string,
    isResolved: boolean,
  ): Observable<BoardCommentDto> {
    return this.http.patch<BoardCommentDto>(
      apiUrl(`/boards/${boardId}/comments/${commentId}/resolve`),
      { isResolved },
    );
  }

  deleteComment(boardId: string, commentId: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/boards/${boardId}/comments/${commentId}`));
  }
}
