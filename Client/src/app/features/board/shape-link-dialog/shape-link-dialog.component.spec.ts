import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { of } from 'rxjs';
import { BoardBackgroundType, BoardMode, BoardRole } from '../../../core/models/board.models';
import { BoardService } from '../../../core/services/board/board.service';
import { ShapeLinkDialogComponent } from './shape-link-dialog.component';

describe('ShapeLinkDialogComponent', () => {
  let component: ShapeLinkDialogComponent;
  let fixture: ComponentFixture<ShapeLinkDialogComponent>;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    const mockBoardService = {
      getBoards: vi.fn().mockReturnValue(
        of([
          {
            id: 'board-child',
            name: 'Child Architecture Board',
            description: null,
            ownerId: 'u-1',
            ownerUsername: 'owner',
            userRole: BoardRole.Owner,
            backgroundType: BoardBackgroundType.GridLines,
            backgroundColor: null,
            backgroundOpacity: 1,
            mode: BoardMode.Normal,
            memberCount: 1,
            createdAt: '2026-10-01T00:00:00Z',
            modifiedAt: '2026-10-01T00:00:00Z',
          },
        ]),
      ),
    };

    await TestBed.configureTestingModule({
      imports: [ShapeLinkDialogComponent],
      providers: [
        { provide: BoardService, useValue: mockBoardService },
        { provide: MatDialogRef, useValue: mockDialogRef },
        {
          provide: MAT_DIALOG_DATA,
          useValue: {
            currentBoardId: 'board-parent',
            shapeLabel: 'Orders API',
            frames: [{ id: 'frame-1', title: 'Overview' }],
          },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(ShapeLinkDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('rejects javascript: URLs and blocks saving', () => {
    component.externalUrl.set('javascript:alert(1)');
    expect(component.externalUrlError()).toBeTruthy();

    component.save();
    expect(mockDialogRef.close).not.toHaveBeenCalled();
  });

  it('saves valid cross-board link, frame ID, and https URL', () => {
    component.linkBoardId.set('board-child');
    component.linkFrameId.set('frame-child');
    component.externalUrl.set('https://docs.example.com/orders');
    component.save();

    expect(mockDialogRef.close).toHaveBeenCalledWith({
      linkBoardId: 'board-child',
      linkFrameId: 'frame-child',
      externalUrl: 'https://docs.example.com/orders',
    });
  });

  it('clears all links when Clear Link is clicked', () => {
    component.linkBoardId.set('board-child');
    component.clearLink();
    expect(mockDialogRef.close).toHaveBeenCalledWith({});
  });
});
