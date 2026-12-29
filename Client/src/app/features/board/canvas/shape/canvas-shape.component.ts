import { Component, computed, inject, input, output, signal } from '@angular/core';
import { MatRippleModule } from '@angular/material/core';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { DomSanitizer, SafeHtml, SafeUrl } from '@angular/platform-browser';
import { UserPresenceDto } from '../../../../core/models/board.models';
import { computeShapeRenderZIndex } from '../canvas-geometry.util';
import { AnchorPosition } from '../connection.models';
import { validateSafeImageDataUrl } from '../image-sanitizer.util';
import {
  CanvasShape,
  computeFittingFontSize,
  getShapeStrokeDashArray,
  getShapeTotalVotes,
  hasShapeLink,
  parseErTableText,
  parseUmlClassText,
  parseUmlInterfaceText,
  sanitizeRichText,
} from '../shape.models';

@Component({
  selector: 'app-canvas-shape',
  imports: [MatIconModule, MatRippleModule, MatTooltipModule],
  templateUrl: './canvas-shape.component.html',
  styleUrl: './canvas-shape.component.scss',
})
export class CanvasShapeComponent {
  private readonly sanitizer = inject(DomSanitizer);

  readonly shape = input.required<CanvasShape>();
  readonly isSelected = input<boolean>(false);
  readonly showAnchors = input<boolean>(false);
  readonly allowHoverAnchors = input<boolean>(true);
  readonly isEditing = input<boolean>(false);
  readonly isMasked = input<boolean>(false);
  readonly hideAuthorForce = input<boolean>(false);
  readonly votingActive = input<boolean>(false);
  readonly canAddVote = input<boolean>(false);
  readonly currentUsername = input<string | null>(null);
  readonly isTopVoted = input<boolean>(false);
  readonly remoteCollaborators = input<UserPresenceDto[]>([]);

  readonly primaryCollaborator = computed<UserPresenceDto | null>(
    () => this.remoteCollaborators()[0] ?? null,
  );
  readonly extraCollaboratorCount = computed<number>(() =>
    Math.max(0, this.remoteCollaborators().length - 1),
  );
  readonly anyCollaboratorTyping = computed<boolean>(() =>
    this.remoteCollaborators().some((c) => Boolean(c.isTyping)),
  );

  readonly isHovered = signal<boolean>(false);

  readonly shapeDoubleClick = output<{
    shape: CanvasShape;
    section?: 'header' | 'attributes' | 'methods' | 'columns';
  }>();
  readonly pullStickyNote = output<CanvasShape>();
  readonly linkClick = output<CanvasShape>();
  readonly voteChange = output<{ shape: CanvasShape; delta: 1 | -1 }>();

  readonly anchorPointerDown = output<{
    event: PointerEvent;
    shape: CanvasShape;
    anchor: AnchorPosition;
  }>();

  readonly anchorHover = output<{
    shape: CanvasShape;
    anchor: AnchorPosition;
  } | null>();

  readonly anchors: AnchorPosition[] = ['top', 'right', 'bottom', 'left'];

  readonly isFrame = computed(() => this.shape().type === 'frame');
  readonly strokeDashArray = computed(() => getShapeStrokeDashArray(this.shape()));
  readonly hasVisibleStroke = computed(() => {
    const s = this.shape();
    return s.strokeWidth > 0 && s.strokeColor !== 'transparent' && s.strokeColor !== 'none';
  });

  readonly shapeStyles = computed(() => {
    const s = this.shape();
    return {
      transform: `translate(${s.x}px, ${s.y}px)`,
      width: `${s.width}px`,
      height: `${s.height}px`,
      zIndex: computeShapeRenderZIndex(s),
    };
  });

  readonly diamondPoints = computed(() => {
    const w = this.shape().width;
    const h = this.shape().height;
    return `${w / 2},0 ${w},${h / 2} ${w / 2},${h} 0,${h / 2}`;
  });

  readonly trianglePoints = computed(() => {
    const w = this.shape().width;
    const h = this.shape().height;
    return `${w / 2},1 ${w - 1},${h - 1} 1,${h - 1}`;
  });

  readonly flowchartIoPoints = computed(() => {
    const w = this.shape().width;
    const h = this.shape().height;
    const slant = Math.min(24, Math.round(w * 0.2));
    return `${slant},1 ${w - 1},1 ${w - slant},${h - 1} 1,${h - 1}`;
  });

  readonly flowchartDocumentPath = computed(() => {
    const w = this.shape().width;
    const h = this.shape().height;
    return `M 1 1 L ${w - 1} 1 L ${w - 1} ${h - 14} Q ${w * 0.75} ${h - 24} ${w * 0.5} ${h - 14} Q ${w * 0.25} ${h - 4} 1 ${h - 14} Z`;
  });

  readonly flowchartDatabaseBodyPath = computed(() => {
    const w = this.shape().width;
    const h = this.shape().height;
    const ry = Math.min(14, Math.round(h * 0.2));
    return `M 1 ${ry} A ${(w - 2) / 2} ${ry} 0 0 0 ${w - 1} ${ry} L ${w - 1} ${h - ry} A ${(w - 2) / 2} ${ry} 0 0 1 1 ${h - ry} Z`;
  });

  readonly flowchartDatabaseRy = computed(() =>
    Math.min(14, Math.round(this.shape().height * 0.2)),
  );

  readonly umlClassDivider1 = computed(() => Math.round(this.shape().height * 0.28));
  readonly umlClassDivider2 = computed(() => Math.round(this.shape().height * 0.62));
  readonly umlInterfaceDivider = computed(() => Math.round(this.shape().height * 0.38));

  readonly umlPackageTabPath = computed(() => {
    const s = this.shape();
    const tabW = Math.min(60, Math.round(s.width * 0.45));
    const tabH = Math.min(20, Math.round(s.height * 0.2));
    return `M 1 ${tabH} L 1 1 L ${tabW} 1 L ${tabW} ${tabH}`;
  });

  readonly umlPackageTabHeight = computed(() =>
    Math.min(20, Math.round(this.shape().height * 0.2)),
  );

  readonly textColor = computed(() => {
    const custom = this.shape().textColor;
    if (custom && custom.trim().length > 0 && custom !== 'transparent') {
      return custom.trim();
    }
    const fill = this.shape().fillColor;
    if (fill.includes('inverse')) {
      return 'var(--canvas-color-inverse-text)';
    }
    return 'var(--mat-sys-on-surface)';
  });

  readonly fittingFontSize = computed(() => {
    const s = this.shape();
    return computeFittingFontSize(s.text, s.width, s.height, s.fontSize || 14);
  });

  readonly safeHtml = computed<SafeHtml>(() => {
    const text = this.shape().text;
    if (!text) {
      return '';
    }
    const sanitized = sanitizeRichText(text);
    return this.sanitizer.bypassSecurityTrustHtml(sanitized);
  });

  readonly isUmlClass = computed(() => this.shape().type === 'uml-class');
  readonly isUmlInterface = computed(() => this.shape().type === 'uml-interface');
  readonly isErTable = computed(() => this.shape().type === 'er-table');
  readonly isImageShape = computed(() => this.shape().type === 'image');
  readonly totalVotes = computed(() => getShapeTotalVotes(this.shape()));
  readonly myVotes = computed(() => {
    const username = this.currentUsername();
    const votes = this.shape().votes;
    if (!username || !votes) {
      return 0;
    }
    return Math.max(0, Math.round(votes[username] ?? 0));
  });
  readonly hasLink = computed(() => hasShapeLink(this.shape()));
  readonly isExternalOnlyLink = computed(
    () =>
      !this.shape().linkBoardId && !this.shape().linkFrameId && Boolean(this.shape().externalUrl),
  );
  readonly linkTooltip = computed(() => {
    const s = this.shape();
    if (s.linkBoardId && s.linkFrameId) {
      return 'Open linked board & frame';
    }
    if (s.linkBoardId) {
      return 'Open linked board';
    }
    if (s.linkFrameId) {
      return `Jump to frame: ${s.linkFrameId}`;
    }
    if (s.externalUrl) {
      return `Open link: ${s.externalUrl}`;
    }
    return 'Open link';
  });

  readonly erTableData = computed(() => parseErTableText(this.shape().text));

  readonly trustedImageUrl = computed<SafeUrl | null>(() => {
    const url = this.shape().imageUrl;
    if (!url || !validateSafeImageDataUrl(url)) {
      return null;
    }
    if (url.toLowerCase().startsWith('data:image/svg+xml;base64,')) {
      try {
        const b64 = url.split(',')[1] ?? '';
        const decoded = atob(b64);
        if (
          /<(?:script|foreignObject|iframe|object|embed|link|meta|base|audio|video|form)\b/i.test(
            decoded,
          ) ||
          /\bon[a-z]+\s*=/i.test(decoded) ||
          /javascript\s*:/i.test(decoded)
        ) {
          return null;
        }
      } catch {
        return null;
      }
    }
    return this.sanitizer.bypassSecurityTrustUrl(url);
  });

  readonly umlHeaderFontSize = computed(() => {
    const fs = this.shape().fontSize;
    return fs ? Math.max(14, fs) : 14;
  });
  readonly umlContentFontSize = computed(() => this.shape().fontSize || 13);

  readonly umlClassSections = computed(() => {
    const s = this.shape();
    const parsed = parseUmlClassText(s.text);
    return {
      classNameHtml: this.sanitizer.bypassSecurityTrustHtml(sanitizeRichText(parsed.className)),
      attributesHtml: this.sanitizer.bypassSecurityTrustHtml(sanitizeRichText(parsed.attributes)),
      methodsHtml: this.sanitizer.bypassSecurityTrustHtml(sanitizeRichText(parsed.methods)),
    };
  });

  readonly umlInterfaceSections = computed(() => {
    const s = this.shape();
    const parsed = parseUmlInterfaceText(s.text);
    return {
      nameHtml: this.sanitizer.bypassSecurityTrustHtml(sanitizeRichText(parsed.interfaceName)),
      methodsHtml: this.sanitizer.bypassSecurityTrustHtml(sanitizeRichText(parsed.methods)),
    };
  });

  handleDoubleClick(event: MouseEvent): void {
    event.stopPropagation();
    if (this.isMasked()) {
      return;
    }
    const target = event.target as HTMLElement | null;
    const umlSection = target?.closest('[data-uml-section]')?.getAttribute('data-uml-section');
    const erSection = target?.closest('[data-er-section]')?.getAttribute('data-er-section');
    const section = (umlSection || erSection || undefined) as
      'header' | 'attributes' | 'methods' | 'columns' | undefined;
    this.shapeDoubleClick.emit({ shape: this.shape(), section });
  }

  handlePullNote(event: MouseEvent): void {
    event.stopPropagation();
    this.pullStickyNote.emit(this.shape());
  }

  handleLinkClick(event: MouseEvent): void {
    event.stopPropagation();
    event.preventDefault();
    this.linkClick.emit(this.shape());
  }

  handleVoteClick(event: MouseEvent, delta: 1 | -1): void {
    event.stopPropagation();
    event.preventDefault();
    this.voteChange.emit({ shape: this.shape(), delta });
  }

  handleAnchorDown(event: PointerEvent, anchor: AnchorPosition): void {
    event.stopPropagation();
    this.anchorPointerDown.emit({
      event,
      shape: this.shape(),
      anchor,
    });
  }

  handleAnchorEnter(anchor: AnchorPosition): void {
    this.anchorHover.emit({ shape: this.shape(), anchor });
  }

  handleAnchorLeave(): void {
    this.anchorHover.emit(null);
  }
}
