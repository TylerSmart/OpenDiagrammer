import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import {
  CanvasExportService,
  computeExportBounds,
  escapeXml,
  extractPlainTextLines,
  getTextWidth,
  parseAndValidateBoardSnapshotJson,
  resolveCssColor,
  wrapTextLines,
} from './canvas-export.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { CanvasShape } from './shape.models';
import { RenderedConnection } from './connection.models';

describe('CanvasExportService', () => {
  let service: CanvasExportService;
  let mockThemeService: Partial<ThemeService>;

  const mockShapes: CanvasShape[] = [
    {
      id: 'shape-1',
      type: 'rectangle',
      x: 100,
      y: 100,
      width: 120,
      height: 80,
      fillColor: 'var(--canvas-color-blue-fill)',
      strokeColor: 'var(--canvas-color-blue-stroke)',
      strokeWidth: 2,
      text: 'Process Step',
      zIndex: 1,
    },
    {
      id: 'shape-2',
      type: 'ellipse',
      x: 300,
      y: 100,
      width: 100,
      height: 100,
      fillColor: '#ffffff',
      strokeColor: '#333333',
      strokeWidth: 1.5,
      text: 'End',
      zIndex: 2,
    },
    {
      id: 'frame-1',
      type: 'frame',
      x: 50,
      y: 50,
      width: 500,
      height: 400,
      fillColor: 'rgba(0,0,0,0.02)',
      strokeColor: '#999999',
      strokeWidth: 1.5,
      text: 'Main Frame',
      zIndex: 0,
    },
  ];

  const mockConnections: RenderedConnection[] = [
    {
      id: 'conn-1',
      routing: 'orthogonal',
      pattern: 'solid',
      strokeColor: '#2563eb',
      strokeWidth: 2,
      startMarker: 'none',
      endMarker: 'arrow',
      text: 'Success',
      path: 'M 220 140 L 300 150',
      startPoint: { x: 220, y: 140 },
      endPoint: { x: 300, y: 150 },
      midpoint: { x: 260, y: 145 },
      waypoints: [],
      points: [
        { x: 220, y: 140 },
        { x: 300, y: 150 },
      ],
      segments: [],
    },
  ];

  beforeEach(() => {
    mockThemeService = {
      isDark: signal(false),
    };

    TestBed.configureTestingModule({
      providers: [CanvasExportService, { provide: ThemeService, useValue: mockThemeService }],
    });

    service = TestBed.inject(CanvasExportService);
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  describe('helper functions', () => {
    it('escapeXml should escape special characters', () => {
      expect(escapeXml('<script>alert("hello" & \'bye\')</script>')).toBe(
        '&lt;script&gt;alert(&quot;hello&quot; &amp; &apos;bye&apos;)&lt;/script&gt;',
      );
      expect(escapeXml(null)).toBe('');
    });

    it('extractPlainTextLines should strip HTML and normalize line breaks', () => {
      const html = '<p>First Line</p><br/><div>Second Line</div>';
      const lines = extractPlainTextLines(html);
      expect(lines).toContain('First Line');
      expect(lines).toContain('Second Line');
    });

    it('extractPlainTextLines should preserve line returns from div and br tags without concatenating words', () => {
      expect(extractPlainTextLines('Class<div>Name</div>')).toEqual(['Class', 'Name']);
      expect(extractPlainTextLines('<div>Class</div><div>Name</div>')).toEqual(['Class', 'Name']);
      expect(
        extractPlainTextLines('+ attribute: type<div><br></div><div>- another: type</div>'),
      ).toEqual(['+ attribute: type', '', '- another: type']);
      expect(extractPlainTextLines('Class\nName')).toEqual(['Class', 'Name']);
      expect(extractPlainTextLines('+ attribute: type\n\n- another: type')).toEqual([
        '+ attribute: type',
        '',
        '- another: type',
      ]);
    });

    it('getTextWidth should compute string width proportional to text length and font size', () => {
      expect(getTextWidth('', 14)).toBe(0);
      const w1 = getTextWidth('Hello', 14);
      const w2 = getTextWidth('Hello World', 14);
      expect(w2).toBeGreaterThan(w1);
      const wBold = getTextWidth('Hello', 14, true);
      expect(wBold).toBeGreaterThan(w1);
    });

    it('wrapTextLines should return empty array for empty or whitespace-only input', () => {
      expect(wrapTextLines('', 100, 14)).toEqual([]);
      expect(wrapTextLines(null, 100, 14)).toEqual([]);
    });

    it('wrapTextLines should wrap long sentences into multiple lines', () => {
      const longSentence =
        'This is a very long line of text that needs to wrap properly within a confined width';
      const lines = wrapTextLines(longSentence, 100, 14);
      expect(lines.length).toBeGreaterThan(1);
      expect(lines.join(' ')).toBe(longSentence);
    });

    it('wrapTextLines should break extremely long words that exceed maxWidth', () => {
      const longWord = 'supercalifragilisticexpialidocious';
      const lines = wrapTextLines(longWord, 50, 14);
      expect(lines.length).toBeGreaterThan(1);
      expect(lines.join('')).toBe(longWord);
    });

    it('resolveCssColor should resolve CSS variables for light and dark themes', () => {
      const lightColor = resolveCssColor('var(--canvas-color-blue-fill)', false);
      const darkColor = resolveCssColor('var(--canvas-color-blue-fill)', true);
      expect(lightColor).toBe('#eff6ff');
      expect(darkColor).toBe('#172554');

      const rawHex = resolveCssColor('#ff0000', false);
      expect(rawHex).toBe('#ff0000');
    });

    it('computeExportBounds should return default box for empty canvas', () => {
      const bounds = computeExportBounds([], []);
      expect(bounds.width).toBe(800);
      expect(bounds.height).toBe(600);
    });

    it('computeExportBounds should return padded union box for shapes and connections', () => {
      const bounds = computeExportBounds(mockShapes, mockConnections);
      expect(bounds.minX).toBeLessThanOrEqual(50);
      expect(bounds.maxX).toBeGreaterThanOrEqual(550);
      expect(bounds.width).toBeGreaterThan(0);
      expect(bounds.height).toBeGreaterThan(0);
    });

    it('computeExportBounds should return exact frame dimensions when frameId is specified', () => {
      const bounds = computeExportBounds(mockShapes, mockConnections, 'frame-1');
      expect(bounds.minX).toBe(50);
      expect(bounds.minY).toBe(50);
      expect(bounds.width).toBe(500);
      expect(bounds.height).toBe(400);
    });
  });

  describe('generateSvg', () => {
    it('should generate valid standalone SVG with theme background', () => {
      const svg = service.generateSvg({
        shapes: mockShapes,
        connections: mockConnections,
        background: 'theme',
        isDark: false,
      });

      expect(svg).toContain('<svg xmlns="http://www.w3.org/2000/svg"');
      expect(svg).toContain('fill="#ffffff"'); // Theme background in light mode
      expect(svg).toContain('class="connections-layer"');
      expect(svg).toContain('class="shapes-layer"');
      expect(svg).toContain('id="shape-shape-1"');
      expect(svg).toContain('id="shape-shape-2"');
      expect(svg).toContain('marker-end="url(#arrow-end-0)"');
      expect(svg).toContain('Success');
      expect(svg).toContain('Process Step');
    });

    it('should generate transparent SVG without theme background rect and reserve frame header bounds', () => {
      const svg = service.generateSvg({
        shapes: mockShapes,
        connections: mockConnections,
        background: 'transparent',
        isDark: false,
      });

      expect(svg).toContain('<svg xmlns="http://www.w3.org/2000/svg"');
      // Full-board viewBox reserves 24px above frame top (frame y=50 -> 50 - 24 - 40 = -14)
      expect(svg).toContain('viewBox="10 -14 ');
      expect(svg).not.toContain('<rect x="10" y="-14" width="');
    });

    it('should filter shapes to frame area when exporting a specific frame', () => {
      const outsideShape: CanvasShape = {
        id: 'shape-outside',
        type: 'rectangle',
        x: 1000,
        y: 1000,
        width: 100,
        height: 100,
        fillColor: '#ffffff',
        strokeColor: '#000000',
        strokeWidth: 1,
        zIndex: 1,
      };

      const svg = service.generateSvg({
        shapes: [...mockShapes, outsideShape],
        connections: mockConnections,
        frameId: 'frame-1',
        background: 'transparent',
        isDark: false,
      });

      expect(svg).toContain('shape-shape-1');
      expect(svg).not.toContain('shape-outside');
    });

    it('should render UML class compartments', () => {
      const umlShape: CanvasShape = {
        id: 'uml-1',
        type: 'uml-class',
        x: 100,
        y: 100,
        width: 160,
        height: 120,
        fillColor: '#ffffff',
        strokeColor: '#000000',
        strokeWidth: 1.5,
        text: 'User\n---\n+ id: string\n---\n+ save(): void',
        zIndex: 1,
      };

      const svg = service.generateSvg({
        shapes: [umlShape],
        connections: [],
        background: 'theme',
        isDark: false,
      });

      expect(svg).toContain('User');
      expect(svg).toContain('+ id: string');
      expect(svg).toContain('+ save(): void');
    });

    it('should wrap long text in UML class shapes into multiple tspans', () => {
      const umlShape: CanvasShape = {
        id: 'uml-long',
        type: 'uml-class',
        x: 100,
        y: 100,
        width: 150,
        height: 200,
        fillColor: '#ffffff',
        strokeColor: '#000000',
        strokeWidth: 1.5,
        text: 'ClassName\n---\n+ reallyLongAttributeNameThatWillDefinitelyWrapAcrossMultipleLines: string\n---\n+ executeLongMethodNameWithManyParameters()',
        zIndex: 1,
      };

      const svg = service.generateSvg({
        shapes: [umlShape],
        connections: [],
        background: 'theme',
        isDark: false,
      });

      const tspanMatches = svg.match(/<tspan[^>]*>[^<]+<\/tspan>/g) || [];
      expect(tspanMatches.length).toBeGreaterThan(3);
      expect(svg).toContain('ClassName');
    });

    it('should wrap long text in standard shapes into multiple tspans', () => {
      const rectShape: CanvasShape = {
        id: 'rect-long',
        type: 'rectangle',
        x: 100,
        y: 100,
        width: 120,
        height: 80,
        fillColor: '#ffffff',
        strokeColor: '#000000',
        strokeWidth: 1,
        text: 'This is a very long descriptive text inside a rectangle',
        zIndex: 1,
      };

      const svg = service.generateSvg({
        shapes: [rectShape],
        connections: [],
        background: 'transparent',
        isDark: false,
      });

      const tspanMatches = svg.match(/<tspan[^>]*>[^<]+<\/tspan>/g) || [];
      expect(tspanMatches.length).toBeGreaterThan(1);
    });

    it('should correctly handle manual returns and blank lines in UML class compartments without concatenating or misaligning', () => {
      const umlShape: CanvasShape = {
        id: 'uml-manual-returns',
        type: 'uml-class',
        x: 100,
        y: 100,
        width: 180,
        height: 120,
        fillColor: '#ffffff',
        strokeColor: '#000000',
        strokeWidth: 1.5,
        text: 'Class\nName\n---\n+ attribute: type\n\n- another: type\n---\n+ method(): void',
        zIndex: 1,
      };

      const svg = service.generateSvg({
        shapes: [umlShape],
        connections: [],
        background: 'theme',
        isDark: false,
      });

      // Header should have Class and Name on distinct tspans, not 'ClassName'
      expect(svg).toContain('>Class</tspan>');
      expect(svg).toContain('>Name</tspan>');
      expect(svg).not.toContain('ClassName');

      // Attribute section should preserve the blank line with &#160;
      expect(svg).toContain('+ attribute: type');
      expect(svg).toContain('&#160;</tspan>');
      expect(svg).toContain('- another: type');

      // Methods text should be rendered cleanly
      expect(svg).toContain('+ method(): void');

      // The rect height must be enlarged if needed to fit all sections
      const rectMatch = svg.match(/<rect[^>]*height="([^"]+)"/);
      expect(rectMatch).toBeTruthy();
      const renderedHeight = parseFloat(rectMatch![1]);
      // Total required height for 2 header lines + 3 attr lines + 1 method line is >= 144px
      expect(renderedHeight).toBeGreaterThanOrEqual(144);
    });
  });

  describe('exportCanvas and downloads', () => {
    it('should export SVG as Blob', async () => {
      const blob = await service.exportCanvas({
        shapes: mockShapes,
        connections: mockConnections,
        format: 'svg',
        background: 'transparent',
        isDark: false,
      });

      expect(blob).toBeTruthy();
      expect(blob.type).toContain('image/svg+xml');
    });

    it('should export PDF as Blob', async () => {
      const blob = await service.exportCanvas({
        shapes: mockShapes,
        connections: mockConnections,
        format: 'pdf',
        background: 'theme',
        isDark: false,
      });

      expect(blob).toBeTruthy();
      expect(blob.size).toBeGreaterThan(0);
    });

    it('should trigger downloadExport with sanitized filename', async () => {
      const downloadSpy = vi.spyOn(service, 'downloadBlob').mockImplementation(() => {
        return;
      });

      await service.downloadExport({
        shapes: mockShapes,
        connections: mockConnections,
        format: 'svg',
        background: 'theme',
        isDark: false,
        boardName: 'My Awesome Board!',
      });

      expect(downloadSpy).toHaveBeenCalledWith(expect.any(Blob), 'my-awesome-board-full.svg');
    });

    it('renders SVG layers in strict 3-tier stacking order: frames before connections before shapes', () => {
      const frame = {
        id: 'f-order',
        type: 'frame' as const,
        x: 0,
        y: 0,
        width: 600,
        height: 400,
        fillColor: 'transparent',
        strokeColor: '#888888',
        strokeWidth: 2,
        text: 'Boundary',
        zIndex: 99,
      };
      const shapeA = mockShapes[0];
      const shapeB = mockShapes[1];
      const svg = service.generateSvg({
        shapes: [shapeA, frame, shapeB],
        connections: mockConnections,
        background: 'transparent',
        isDark: false,
      });

      const framesIdx = svg.indexOf('class="frames-layer"');
      const connsIdx = svg.indexOf('class="connections-layer"');
      const shapesIdx = svg.indexOf('class="shapes-layer"');

      expect(framesIdx).toBeGreaterThan(-1);
      expect(connsIdx).toBeGreaterThan(framesIdx);
      expect(shapesIdx).toBeGreaterThan(connsIdx);
    });

    it('renders ER tables, transparent fills, border dash patterns, custom textColor, images, and UML/ERD markers', () => {
      const er: CanvasShape = {
        id: 'er-1',
        type: 'er-table',
        x: 100,
        y: 100,
        width: 220,
        height: 140,
        fillColor: 'transparent',
        strokeColor: '#2563eb',
        strokeWidth: 2,
        strokePattern: 'dashed',
        textColor: '#7c3aed',
        text: 'Accounts\n---\nPK id: uuid\nFK owner_id: uuid',
        zIndex: 1,
      };
      const img: CanvasShape = {
        id: 'img-1',
        type: 'image',
        x: 400,
        y: 100,
        width: 140,
        height: 100,
        fillColor: 'transparent',
        strokeColor: 'transparent',
        strokeWidth: 0,
        imageUrl:
          'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==',
        zIndex: 2,
      };
      const conn: RenderedConnection = {
        ...mockConnections[0],
        startMarker: 'hollow-diamond',
        endMarker: 'crow-many',
      };

      const svg = service.generateSvg({
        shapes: [er, img],
        connections: [conn],
        background: 'theme',
        isDark: false,
      });

      expect(svg).toContain('fill="none"');
      expect(svg).toContain('stroke-dasharray="6,4"');
      expect(svg).toContain('fill="#7c3aed"');
      expect(svg).toContain('>Accounts</text>');
      expect(svg).toContain('<image x="401"');
      expect(svg).toContain('id="hollow-diamond-start-0"');
      expect(svg).toContain('id="crow-many-end-0"');
      expect(svg).toContain('marker-start="url(#hollow-diamond-start-0)"');
      expect(svg).toContain('marker-end="url(#crow-many-end-0)"');
    });

    it('renders inline bold/italic/underline tspans and themed connector pills in SVG', () => {
      const s1: CanvasShape = {
        id: 'fmt-1',
        type: 'rectangle',
        x: 100,
        y: 100,
        width: 240,
        height: 80,
        fillColor: '#ffffff',
        strokeColor: '#111827',
        strokeWidth: 2,
        text: 'Plain <b>Strong</b> <i>Em</i> <u>Line</u> &amp; End',
        zIndex: 1,
      };
      const s2: CanvasShape = {
        id: 'fmt-2',
        type: 'rectangle',
        x: 420,
        y: 100,
        width: 120,
        height: 80,
        fillColor: '#ffffff',
        strokeColor: '#111827',
        strokeWidth: 2,
        text: 'Target',
        zIndex: 2,
      };
      const blueConn: RenderedConnection = {
        ...mockConnections[0],
        strokeColor: 'var(--canvas-color-blue-stroke)',
        text: 'gRPC',
      };
      const inverseConn: RenderedConnection = {
        ...mockConnections[0],
        id: 'conn-inv',
        strokeColor: 'var(--canvas-color-inverse-stroke)',
        midpoint: { x: 260, y: 190 },
        text: 'Sync',
      };

      const svg = service.generateSvg({
        shapes: [s1, s2],
        connections: [blueConn, inverseConn],
        background: 'theme',
        isDark: false,
      });

      expect(svg).toContain('<tspan font-weight="bold">Strong</tspan>');
      expect(svg).toContain('<tspan font-style="italic">Em</tspan>');
      expect(svg).toContain('<tspan text-decoration="underline">Line</tspan>');
      expect(svg).toContain('fill="#eff6ff" stroke="#2563eb"');
      expect(svg).toContain('fill="#1e1e24" stroke="#111827"');
      expect(svg).toContain('fill="#ffffff">Sync</text>');
    });
  });

  describe('selection filter, JSON snapshots, PDF deck, and clipboard', () => {
    it('filters selection-only shapes (including child shapes in selected frame) and internal connectors', async () => {
      const { filterSelectionForExport } = await import('./canvas-export.service');
      const rawConns = [
        {
          id: 'c-in',
          sourceShapeId: 'shape-1',
          sourceAnchor: 'right' as const,
          targetShapeId: 'shape-2',
          targetAnchor: 'left' as const,
          routing: 'straight' as const,
          strokeColor: '#2563eb',
          strokeWidth: 2,
          pattern: 'solid' as const,
          endMarker: 'arrow' as const,
        },
        {
          id: 'c-out',
          sourceShapeId: 'shape-1',
          sourceAnchor: 'right' as const,
          targetShapeId: 'outside',
          targetAnchor: 'left' as const,
          routing: 'straight' as const,
          strokeColor: '#2563eb',
          strokeWidth: 2,
          pattern: 'solid' as const,
          endMarker: 'arrow' as const,
        },
      ];
      const rendered = [
        mockConnections[0] && { ...mockConnections[0], id: 'c-in' },
        mockConnections[0] && { ...mockConnections[0], id: 'c-out' },
      ];

      const filtered = filterSelectionForExport(
        mockShapes,
        rendered,
        rawConns,
        new Set(['shape-1', 'shape-2']),
        new Set(),
      );

      expect(filtered.shapes.map((s) => s.id)).toEqual(['shape-1', 'shape-2']);
      expect(filtered.connections.map((c) => c.id)).toEqual(['c-in']);
      expect(filtered.rawConnections.map((c) => c.id)).toEqual(['c-in']);
    });

    it('exports JSON snapshot and validates safe/unsafe snapshots on import', async () => {
      const { BOARD_SNAPSHOT_SCHEMA_VERSION, parseAndValidateBoardSnapshotJson } =
        await import('./canvas-export.service');
      const rawConns = [
        {
          id: 'c1',
          sourceShapeId: 'shape-1',
          sourceAnchor: 'right' as const,
          targetShapeId: 'shape-2',
          targetAnchor: 'left' as const,
          routing: 'orthogonal' as const,
          strokeColor: '#2563eb',
          strokeWidth: 2,
          pattern: 'solid' as const,
          endMarker: 'arrow' as const,
          text: 'Call',
        },
      ];

      const blob = await service.exportCanvas({
        shapes: mockShapes,
        connections: mockConnections,
        rawConnections: rawConns,
        background: 'theme',
        isDark: false,
        format: 'json',
        boardName: 'TestBoard',
        scope: 'full',
      });
      const jsonText = await blob.text();
      const parsedRaw = JSON.parse(jsonText);
      expect(parsedRaw.schemaVersion).toBe(BOARD_SNAPSHOT_SCHEMA_VERSION);
      expect(parsedRaw.shapes.length).toBe(3);

      const imported = parseAndValidateBoardSnapshotJson(jsonText);
      expect(imported.shapes.length).toBe(3);
      expect(imported.connections.length).toBe(1);

      expect(() => parseAndValidateBoardSnapshotJson('{not json')).toThrow();
      expect(() => parseAndValidateBoardSnapshotJson(JSON.stringify({ shapes: [] }))).toThrow();
      expect(() =>
        parseAndValidateBoardSnapshotJson(
          JSON.stringify({
            shapes: [
              {
                id: 'x',
                type: 'image',
                x: 0,
                y: 0,
                width: 100,
                height: 100,
                imageUrl: 'javascript:alert(1)',
              },
            ],
          }),
        ),
      ).toThrow();
    });

    it('exports multi-page PDF frame deck across multiple frames', async () => {
      const f2: CanvasShape = {
        ...mockShapes[2],
        id: 'frame-2',
        x: 700,
        y: 50,
        text: 'Second Slide',
      };
      const pdfBlob = await service.exportCanvas({
        shapes: [...mockShapes, f2],
        connections: mockConnections,
        background: 'theme',
        isDark: false,
        format: 'pdf',
        scale: 1,
        exportFramesDeck: true,
        frames: [mockShapes[2], f2],
      });
      expect(pdfBlob.size).toBeGreaterThan(100);
    });

    it('copies SVG and PNG to navigator.clipboard', async () => {
      const writeTextSpy = vi.fn().mockResolvedValue(undefined);
      const writeSpy = vi.fn().mockResolvedValue(undefined);
      const origClipboard = navigator.clipboard;
      const origClipboardItem = (globalThis as Record<string, unknown>)['ClipboardItem'];

      Object.defineProperty(navigator, 'clipboard', {
        configurable: true,
        value: { writeText: writeTextSpy, write: writeSpy },
      });
      (globalThis as Record<string, unknown>)['ClipboardItem'] = class MockClipboardItem {
        constructor(public readonly items: Record<string, Blob>) {}
      };

      try {
        await service.copySvgToClipboard({
          shapes: mockShapes,
          connections: mockConnections,
          background: 'theme',
          isDark: false,
        });
        expect(writeTextSpy).toHaveBeenCalledWith(expect.stringContaining('<svg xmlns='));

        await service.copyPngToClipboard({
          shapes: mockShapes,
          connections: mockConnections,
          background: 'theme',
          isDark: false,
          scale: 2,
        });
        expect(writeSpy).toHaveBeenCalledTimes(1);
      } finally {
        Object.defineProperty(navigator, 'clipboard', {
          configurable: true,
          value: origClipboard,
        });
        (globalThis as Record<string, unknown>)['ClipboardItem'] = origClipboardItem;
      }
    });

    it('preserves valid C4 links and rejects unsafe externalUrl in JSON snapshot import', () => {
      const valid = parseAndValidateBoardSnapshotJson(
        JSON.stringify({
          schemaVersion: 1,
          shapes: [
            {
              id: 's1',
              type: 'rounded-rectangle',
              x: 0,
              y: 0,
              width: 120,
              height: 80,
              linkBoardId: 'board-2',
              linkFrameId: 'frame-1',
              externalUrl: 'https://docs.example.com/c4',
            },
          ],
          connections: [],
        }),
      );
      expect(valid.shapes[0].linkBoardId).toBe('board-2');
      expect(valid.shapes[0].linkFrameId).toBe('frame-1');
      expect(valid.shapes[0].externalUrl).toBe('https://docs.example.com/c4');

      expect(() =>
        parseAndValidateBoardSnapshotJson(
          JSON.stringify({
            schemaVersion: 1,
            shapes: [
              {
                id: 'bad',
                type: 'rectangle',
                x: 0,
                y: 0,
                width: 100,
                height: 60,
                externalUrl: 'javascript:alert(1)',
              },
            ],
            connections: [],
          }),
        ),
      ).toThrow(/unsafe externalUrl/i);
    });
  });
});
