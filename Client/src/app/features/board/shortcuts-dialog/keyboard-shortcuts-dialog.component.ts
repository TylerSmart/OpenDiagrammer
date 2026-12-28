import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';

interface ShortcutEntry {
  label: string;
  keys: string[];
}

interface ShortcutCategory {
  title: string;
  icon: string;
  items: ShortcutEntry[];
}

@Component({
  selector: 'app-keyboard-shortcuts-dialog',
  imports: [MatDialogModule, MatButtonModule, MatIconModule],
  templateUrl: './keyboard-shortcuts-dialog.component.html',
  styleUrl: './keyboard-shortcuts-dialog.component.scss',
})
export class KeyboardShortcutsDialogComponent {
  protected readonly dialogRef = inject(MatDialogRef<KeyboardShortcutsDialogComponent>);

  readonly categories: ShortcutCategory[] = [
    {
      title: 'Tools',
      icon: 'build',
      items: [
        { label: 'Select tool', keys: ['V'] },
        { label: 'Pan / Hand tool', keys: ['H'] },
        { label: 'Connection tool', keys: ['C'] },
        { label: 'Rectangle', keys: ['R'] },
        { label: 'Ellipse', keys: ['O'] },
        { label: 'Diamond', keys: ['D'] },
        { label: 'Text block', keys: ['T'] },
        { label: 'Sticky note', keys: ['N'] },
        { label: 'Frame', keys: ['F'] },
        { label: 'Comment pin tool', keys: ['K'] },
      ],
    },
    {
      title: 'Editing & Selection',
      icon: 'edit',
      items: [
        { label: 'Undo / Redo', keys: ['Ctrl', 'Z / Y'] },
        { label: 'Copy / Cut / Paste', keys: ['Ctrl', 'C / X / V'] },
        { label: 'Duplicate selection', keys: ['Ctrl', 'D'] },
        { label: 'Group / Ungroup', keys: ['Ctrl', 'G'] },
        { label: 'Lock / Unlock shape', keys: ['Ctrl', 'Shift', 'L'] },
        { label: 'Edit selected text', keys: ['Enter'] },
        { label: 'Nudge shape (1px / 10px)', keys: ['Arrows'] },
        { label: 'Delete selection', keys: ['Del'] },
      ],
    },
    {
      title: 'Navigation & View',
      icon: 'explore',
      items: [
        { label: 'Zoom in / out / 100%', keys: ['Ctrl', '+ / - / 0'] },
        { label: 'Zoom to fit all', keys: ['Shift', '1'] },
        { label: 'Zoom to selection', keys: ['Shift', '2'] },
        { label: 'Toggle minimap', keys: ['M'] },
        { label: 'Find text on canvas', keys: ['Ctrl', 'F'] },
        { label: 'Global board search', keys: ['Ctrl', 'K'] },
        { label: 'Hold to pan canvas', keys: ['Space'] },
        { label: 'Keyboard shortcuts', keys: ['?'] },
      ],
    },
    {
      title: 'Presentation Mode',
      icon: 'slideshow',
      items: [
        { label: 'Next / Previous slide', keys: ['→ / ←'] },
        { label: 'First / Last slide', keys: ['Home / End'] },
        { label: 'Exit presentation', keys: ['Esc'] },
      ],
    },
  ];

  close(): void {
    this.dialogRef.close();
  }
}
