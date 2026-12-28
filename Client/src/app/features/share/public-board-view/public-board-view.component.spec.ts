import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { BoardBackgroundType, PublicSharedBoardDto } from '../../../core/models/board.models';
import { BoardService } from '../../../core/services/board/board.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { PublicBoardViewComponent } from './public-board-view.component';

describe('PublicBoardViewComponent', () => {
  const sampleBoard: PublicSharedBoardDto = {
    boardId: 'b-pub-1',
    boardName: 'Public Architecture',
    description: 'Read-only shared diagram',
    backgroundType: BoardBackgroundType.GridLines,
    backgroundColor: null,
    backgroundOpacity: 1,
    frameId: null,
    allowEmbed: true,
    canvasDataJson: JSON.stringify({
      shapes: [
        {
          id: 's1',
          type: 'rectangle',
          x: 100,
          y: 100,
          width: 140,
          height: 80,
          fillColor: '#eff6ff',
          strokeColor: '#2563eb',
          strokeWidth: 2,
          text: 'API Node',
          zIndex: 1,
        },
      ],
      connections: [],
    }),
    modifiedAt: '2026-12-28T00:00:00Z',
  };

  async function setup(options: { embed: boolean; response: PublicSharedBoardDto | '404' }) {
    const mockBoardService = {
      getPublicSharedBoard: vi
        .fn()
        .mockReturnValue(
          options.response === '404' ? throwError(() => ({ status: 404 })) : of(options.response),
        ),
    };

    await TestBed.configureTestingModule({
      imports: [PublicBoardViewComponent],
      providers: [
        provideRouter([]),
        { provide: BoardService, useValue: mockBoardService },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              data: { embed: options.embed },
              paramMap: { get: (k: string) => (k === 'token' ? 'tok_abc123' : null) },
            },
            paramMap: of({ get: (k: string) => (k === 'token' ? 'tok_abc123' : null) }),
          },
        },
        ThemeService,
      ],
    }).compileComponents();

    const fixture: ComponentFixture<PublicBoardViewComponent> =
      TestBed.createComponent(PublicBoardViewComponent);
    fixture.detectChanges();
    return { fixture, mockBoardService };
  }

  it('renders read-only header and canvas in share mode', async () => {
    const { fixture, mockBoardService } = await setup({ embed: false, response: sampleBoard });
    expect(mockBoardService.getPublicSharedBoard).toHaveBeenCalledWith('tok_abc123');
    expect(fixture.nativeElement.querySelector('[data-testid="public-share-header"]')).toBeTruthy();
    expect(
      fixture.nativeElement.querySelector('[data-testid="public-share-title"]')?.textContent,
    ).toContain('Public Architecture');
  });

  it('hides top header and shows watermark in embed mode', async () => {
    const { fixture } = await setup({ embed: true, response: sampleBoard });
    expect(fixture.nativeElement.querySelector('[data-testid="public-share-header"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('[data-testid="embed-watermark"]')).toBeTruthy();
  });

  it('shows embed-disabled notice when allowEmbed is false in embed mode', async () => {
    const { fixture } = await setup({
      embed: true,
      response: { ...sampleBoard, allowEmbed: false },
    });
    expect(
      fixture.nativeElement.querySelector('[data-testid="embed-disabled-notice"]'),
    ).toBeTruthy();
  });

  it('shows unavailable error state when share token returns 404', async () => {
    const { fixture } = await setup({ embed: false, response: '404' });
    expect(fixture.nativeElement.querySelector('[data-testid="public-share-error"]')).toBeTruthy();
  });
});
