import { TextFieldModule } from '@angular/cdk/text-field';
import { DatePipe } from '@angular/common';
import { Component, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatListModule } from '@angular/material/list';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTooltipModule } from '@angular/material/tooltip';
import { BoardCommentDto, BoardMemberDto, BoardRole } from '../../../core/models/board.models';

export interface CommentBodySegment {
  readonly text: string;
  readonly isMention: boolean;
}

const MENTION_SPLIT_REGEX = /((?<![A-Za-z0-9_])@[A-Za-z0-9._-]{2,50})/g;
const MENTION_TOKEN_REGEX = /^@[A-Za-z0-9._-]{2,50}$/;
const TRAILING_MENTION_REGEX = /(?:^|\s)@([A-Za-z0-9._-]*)$/;

export function parseCommentSegments(body: string): CommentBodySegment[] {
  if (!body) {
    return [];
  }
  return body
    .split(MENTION_SPLIT_REGEX)
    .filter((part) => part.length > 0)
    .map((part) => ({
      text: part,
      isMention: MENTION_TOKEN_REGEX.test(part),
    }));
}

@Component({
  selector: 'app-comment-thread-popover',
  imports: [
    DatePipe,
    FormsModule,
    TextFieldModule,
    MatButtonModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatListModule,
    MatProgressSpinnerModule,
    MatTooltipModule,
  ],
  templateUrl: './comment-thread-popover.component.html',
  styleUrl: './comment-thread-popover.component.scss',
})
export class CommentThreadPopoverComponent {
  readonly rootComment = input<BoardCommentDto | null>(null);
  readonly replies = input<BoardCommentDto[]>([]);
  readonly members = input<BoardMemberDto[]>([]);
  readonly currentUserId = input<string>('');
  readonly currentUserRole = input<BoardRole>(BoardRole.Viewer);
  readonly isSubmitting = input<boolean>(false);

  readonly submitComment = output<{ body: string; parentCommentId?: string }>();
  readonly toggleResolve = output<{ commentId: string; isResolved: boolean }>();
  readonly deleteComment = output<string>();
  readonly closePopover = output<void>();

  protected readonly draftBody = signal<string>('');

  protected readonly canResolve = computed<boolean>(() => {
    const root = this.rootComment();
    if (!root) {
      return false;
    }
    const role = this.currentUserRole();
    return (
      root.authorId === this.currentUserId() ||
      role === BoardRole.Owner ||
      role === BoardRole.Admin ||
      role === BoardRole.Editor
    );
  });

  protected readonly mentionSuggestions = computed<BoardMemberDto[]>(() => {
    const text = this.draftBody();
    const match = TRAILING_MENTION_REGEX.exec(text);
    if (!match) {
      return [];
    }
    const query = match[1].toLowerCase();
    const myId = this.currentUserId();
    return this.members()
      .filter((m) => m.userId !== myId && (!query || m.username.toLowerCase().includes(query)))
      .slice(0, 5);
  });

  protected canDeleteComment(comment: BoardCommentDto): boolean {
    const role = this.currentUserRole();
    return (
      comment.authorId === this.currentUserId() ||
      role === BoardRole.Owner ||
      role === BoardRole.Admin
    );
  }

  protected segmentsFor(body: string): CommentBodySegment[] {
    return parseCommentSegments(body);
  }

  protected applyMentionSuggestion(member: BoardMemberDto): void {
    const current = this.draftBody();
    const replaced = current.replace(/@([A-Za-z0-9._-]*)$/, `@${member.username} `);
    this.draftBody.set(replaced);
  }

  protected onComposerKeydown(event: KeyboardEvent): void {
    event.stopPropagation();
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault();
      this.onSubmit();
    } else if (event.key === 'Escape') {
      event.preventDefault();
      this.closePopover.emit();
    }
  }

  protected onSubmit(): void {
    const trimmed = this.draftBody().trim();
    if (!trimmed || this.isSubmitting()) {
      return;
    }
    const root = this.rootComment();
    this.submitComment.emit(root ? { body: trimmed, parentCommentId: root.id } : { body: trimmed });
    this.draftBody.set('');
  }

  protected onToggleResolve(): void {
    const root = this.rootComment();
    if (!root) {
      return;
    }
    this.toggleResolve.emit({ commentId: root.id, isResolved: !root.isResolved });
  }

  protected onDelete(commentId: string): void {
    this.deleteComment.emit(commentId);
  }
}
