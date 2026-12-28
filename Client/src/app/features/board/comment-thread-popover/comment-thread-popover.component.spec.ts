import { ComponentFixture, TestBed } from '@angular/core/testing';
import { BoardCommentDto, BoardMemberDto, BoardRole } from '../../../core/models/board.models';
import {
  CommentThreadPopoverComponent,
  parseCommentSegments,
} from './comment-thread-popover.component';

describe('CommentThreadPopoverComponent', () => {
  let component: CommentThreadPopoverComponent;
  let fixture: ComponentFixture<CommentThreadPopoverComponent>;

  const root: BoardCommentDto = {
    id: 'c-1',
    boardId: 'b-1',
    parentCommentId: null,
    shapeId: null,
    worldX: 100,
    worldY: 200,
    body: 'Please check @bob on this service',
    authorId: 'u-1',
    authorUsername: 'alice',
    isResolved: false,
    resolvedAt: null,
    resolvedById: null,
    resolvedByUsername: null,
    createdAt: '2026-12-28T10:00:00Z',
    modifiedAt: '2026-12-28T10:00:00Z',
  };

  const members: BoardMemberDto[] = [
    {
      id: 'm-1',
      boardId: 'b-1',
      userId: 'u-1',
      username: 'alice',
      email: 'alice@example.com',
      role: BoardRole.Owner,
      createdAt: '2026-12-28T10:00:00Z',
    },
    {
      id: 'm-2',
      boardId: 'b-1',
      userId: 'u-2',
      username: 'bob',
      email: 'bob@example.com',
      role: BoardRole.Editor,
      createdAt: '2026-12-28T10:00:00Z',
    },
  ];

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CommentThreadPopoverComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(CommentThreadPopoverComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('rootComment', root);
    fixture.componentRef.setInput('members', members);
    fixture.componentRef.setInput('currentUserId', 'u-1');
    fixture.componentRef.setInput('currentUserRole', BoardRole.Owner);
    fixture.detectChanges();
  });

  it('splits comment bodies safely into text and @mention segments', () => {
    const segments = parseCommentSegments('Hey @bob review @alice_2 please');
    expect(segments).toEqual([
      { text: 'Hey ', isMention: false },
      { text: '@bob', isMention: true },
      { text: ' review ', isMention: false },
      { text: '@alice_2', isMention: true },
      { text: ' please', isMention: false },
    ]);
  });

  it('suggests matching non-self members for @mentions and inserts username', () => {
    component['draftBody'].set('Ping @bo');
    expect(component['mentionSuggestions']().map((m) => m.username)).toEqual(['bob']);

    component['applyMentionSuggestion'](members[1]);
    expect(component['draftBody']()).toBe('Ping @bob ');
  });

  it('emits submitComment, toggleResolve, and deleteComment events', () => {
    const submitSpy = vi.fn();
    const resolveSpy = vi.fn();
    const deleteSpy = vi.fn();
    component.submitComment.subscribe(submitSpy);
    component.toggleResolve.subscribe(resolveSpy);
    component.deleteComment.subscribe(deleteSpy);

    component['draftBody'].set('Looks great @bob');
    component['onSubmit']();
    expect(submitSpy).toHaveBeenCalledWith({
      body: 'Looks great @bob',
      parentCommentId: 'c-1',
    });

    component['onToggleResolve']();
    expect(resolveSpy).toHaveBeenCalledWith({ commentId: 'c-1', isResolved: true });

    component['onDelete']('c-1');
    expect(deleteSpy).toHaveBeenCalledWith('c-1');
  });
});
