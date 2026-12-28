import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialogRef } from '@angular/material/dialog';
import { KeyboardShortcutsDialogComponent } from './keyboard-shortcuts-dialog.component';

describe('KeyboardShortcutsDialogComponent', () => {
  let fixture: ComponentFixture<KeyboardShortcutsDialogComponent>;
  let component: KeyboardShortcutsDialogComponent;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };

    await TestBed.configureTestingModule({
      imports: [KeyboardShortcutsDialogComponent],
      providers: [{ provide: MatDialogRef, useValue: mockDialogRef }],
    }).compileComponents();

    fixture = TestBed.createComponent(KeyboardShortcutsDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('renders categorized keyboard shortcut groups including navigation and presentation', () => {
    expect(component.categories.length).toBe(4);
    const el = fixture.nativeElement as HTMLElement;
    const text = el.textContent || '';
    expect(text).toContain('Keyboard Shortcuts');
    expect(text).toContain('Navigation & View');
    expect(text).toContain('Presentation Mode');
    expect(text).toContain('Shift');
    expect(text).toContain('Ctrl');
    expect(el.querySelectorAll('kbd.key-chip').length).toBeGreaterThan(15);
  });

  it('closes dialog when close button is clicked', () => {
    const btn = fixture.nativeElement.querySelector(
      'button[aria-label="Close shortcuts"]',
    ) as HTMLButtonElement;
    btn.click();
    expect(mockDialogRef.close).toHaveBeenCalledTimes(1);
  });
});
