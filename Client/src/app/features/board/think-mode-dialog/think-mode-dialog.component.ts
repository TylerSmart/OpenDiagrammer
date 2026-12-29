import { Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatChipsModule } from '@angular/material/chips';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { catchError, of } from 'rxjs';
import { UserDirectoryEntryDto } from '../../../core/models/account.models';
import { ThinkModeConfig, ThinkModeGroup } from '../../../core/models/board.models';
import { BoardService } from '../../../core/services/board/board.service';
import { UserSearchFieldComponent } from '../../../shared/components/user-search-field/user-search-field.component';

export interface ThinkModeDialogData {
  boardId: string;
  isCurrentlyActive: boolean;
  currentConfig: ThinkModeConfig | null;
}

export interface ThinkModeDialogResult {
  action: 'start' | 'update' | 'end';
  config?: ThinkModeConfig;
}

interface GroupEntry {
  id: string;
  name: string;
  members: string[];
  membersText: string;
}

@Component({
  selector: 'app-think-mode-dialog',
  imports: [
    ReactiveFormsModule,
    MatDialogModule,
    MatButtonModule,
    MatChipsModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatSlideToggleModule,
    MatIconModule,
    UserSearchFieldComponent,
  ],
  templateUrl: './think-mode-dialog.component.html',
  styleUrl: './think-mode-dialog.component.scss',
})
export class ThinkModeDialogComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly boardService = inject(BoardService, { optional: true });
  protected readonly dialogRef = inject(MatDialogRef<ThinkModeDialogComponent>);
  readonly data = inject<ThinkModeDialogData>(MAT_DIALOG_DATA);

  readonly groups = signal<GroupEntry[]>([]);
  protected readonly boardMemberOptions = signal<readonly UserDirectoryEntryDto[]>([]);

  readonly form = this.fb.nonNullable.group({
    timerPreset: [300],
    customMinutes: [5, [Validators.min(1), Validators.max(240)]],
    viewerParticipation: [true],
    hideOthersWriting: [true],
    votesPerUser: [5],
    anonymousStickies: [false],
  });

  constructor() {
    const config = this.data.currentConfig;
    if (config) {
      let preset = 0;
      let customMin = 5;
      if (config.timerSeconds) {
        if ([60, 180, 300, 600, 900, 1800].includes(config.timerSeconds)) {
          preset = config.timerSeconds;
        } else {
          preset = -1;
          customMin = Math.round(config.timerSeconds / 60);
        }
      }
      this.form.patchValue({
        timerPreset: preset,
        customMinutes: customMin,
        viewerParticipation: config.viewerParticipation ?? true,
        hideOthersWriting: config.hideOthersWriting ?? true,
        votesPerUser: config.votesPerUser ?? 5,
        anonymousStickies: config.anonymousStickies ?? false,
      });

      if (config.groups && config.groups.length > 0) {
        this.groups.set(
          config.groups.map((g) => ({
            id: g.id,
            name: g.name,
            members: [...g.memberUsernames],
            membersText: g.memberUsernames.join(', '),
          })),
        );
      }
    }
  }

  ngOnInit(): void {
    if (this.boardService && typeof this.boardService.getMembers === 'function') {
      this.boardService
        .getMembers(this.data.boardId)
        .pipe(catchError(() => of([])))
        .subscribe((members) => {
          this.boardMemberOptions.set(
            members.map((m) => ({ id: m.userId, username: m.username, email: m.email })),
          );
        });
    }
  }

  addGroup(): void {
    const count = this.groups().length + 1;
    this.groups.update((list) => [
      ...list,
      {
        id: `g_${Date.now()}`,
        name: `Team ${String.fromCharCode(64 + count)}`,
        members: [],
        membersText: '',
      },
    ]);
  }

  removeGroup(id: string): void {
    this.groups.update((list) => list.filter((g) => g.id !== id));
  }

  updateGroupName(id: string, name: string): void {
    this.groups.update((list) => list.map((g) => (g.id === id ? { ...g, name } : g)));
  }

  addMemberToGroup(groupId: string, username: string): void {
    const trimmed = username.trim();
    if (!trimmed) {
      return;
    }
    this.groups.update((list) =>
      list.map((g) => {
        if (g.id !== groupId) {
          return g;
        }
        if (g.members.some((m) => m.toLowerCase() === trimmed.toLowerCase())) {
          return g;
        }
        const nextMembers = [...g.members, trimmed];
        return { ...g, members: nextMembers, membersText: nextMembers.join(', ') };
      }),
    );
  }

  removeMemberFromGroup(groupId: string, username: string): void {
    this.groups.update((list) =>
      list.map((g) => {
        if (g.id !== groupId) {
          return g;
        }
        const nextMembers = g.members.filter((m) => m !== username);
        return { ...g, members: nextMembers, membersText: nextMembers.join(', ') };
      }),
    );
  }

  updateGroupMembers(id: string, membersText: string): void {
    const parsed = membersText
      .split(',')
      .map((m) => m.trim())
      .filter((m) => m.length > 0);
    this.groups.update((list) =>
      list.map((g) => (g.id === id ? { ...g, members: parsed, membersText } : g)),
    );
  }

  onSubmit(): void {
    if (this.form.invalid) {
      return;
    }
    const val = this.form.getRawValue();
    let timerSec = val.timerPreset;
    if (timerSec === -1) {
      timerSec = (val.customMinutes || 5) * 60;
    }

    const now = new Date();
    const endsAt = timerSec > 0 ? new Date(now.getTime() + timerSec * 1000).toISOString() : null;

    const parsedGroups: ThinkModeGroup[] = this.groups()
      .map((g) => ({
        id: g.id,
        name: g.name.trim() || 'Team',
        memberUsernames: [...g.members],
      }))
      .filter((g) => g.memberUsernames.length > 0);

    const config: ThinkModeConfig = {
      timerSeconds: timerSec > 0 ? timerSec : undefined,
      timerStartedAt: timerSec > 0 ? now.toISOString() : null,
      timerEndsAt: endsAt,
      isTimerRunning: timerSec > 0,
      viewerParticipation: val.viewerParticipation,
      hideOthersWriting: val.hideOthersWriting,
      groups: parsedGroups.length > 0 ? parsedGroups : undefined,
      phase: this.data.currentConfig?.phase ?? 'ideate',
      votesPerUser: val.votesPerUser,
      anonymousStickies: val.anonymousStickies,
    };

    this.dialogRef.close({
      action: this.data.isCurrentlyActive ? 'update' : 'start',
      config,
    } as ThinkModeDialogResult);
  }

  onEndThinkMode(): void {
    this.dialogRef.close({ action: 'end' } as ThinkModeDialogResult);
  }
}
