import {
  Component,
  ElementRef,
  afterNextRender,
  computed,
  input,
  output,
  viewChild,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatTooltipModule } from '@angular/material/tooltip';

@Component({
  selector: 'app-canvas-find-bar',
  imports: [MatButtonModule, MatFormFieldModule, MatIconModule, MatInputModule, MatTooltipModule],
  templateUrl: './canvas-find-bar.component.html',
  styleUrl: './canvas-find-bar.component.scss',
})
export class CanvasFindBarComponent {
  readonly query = input<string>('');
  readonly matchCount = input<number>(0);
  readonly activeMatchIndex = input<number>(0);

  readonly queryChange = output<string>();
  readonly navigateNext = output<void>();
  readonly navigatePrev = output<void>();
  readonly closeFind = output<void>();

  private readonly findInput = viewChild<ElementRef<HTMLInputElement>>('findInput');

  readonly matchLabel = computed(() => {
    const total = this.matchCount();
    if (total > 0) {
      return `${this.activeMatchIndex() + 1} / ${total}`;
    }
    if (this.query().trim().length > 0) {
      return '0 / 0';
    }
    return '';
  });

  constructor() {
    afterNextRender(() => {
      this.focusInput();
    });
  }

  focusInput(): void {
    const el = this.findInput()?.nativeElement;
    if (el) {
      el.focus();
      el.select();
    }
  }

  handleInput(event: Event): void {
    const value = (event.target as HTMLInputElement | null)?.value ?? '';
    this.queryChange.emit(value);
  }

  handleKeyDown(event: KeyboardEvent): void {
    if (event.key === 'Enter') {
      event.preventDefault();
      if (event.shiftKey) {
        this.navigatePrev.emit();
      } else {
        this.navigateNext.emit();
      }
      return;
    }

    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      this.closeFind.emit();
    }
  }
}
