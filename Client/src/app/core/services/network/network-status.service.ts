import { Service, computed, inject, signal } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Subject } from 'rxjs';
import { BoardRealtimeService } from '../realtime/board-realtime.service';

export type NetworkConnectionStatus = 'online' | 'offline' | 'reconnecting';

@Service()
export class NetworkStatusService {
  private readonly snackBar = inject(MatSnackBar);
  private readonly realtimeService = inject(BoardRealtimeService);
  private readonly onlineSubject$ = new Subject<void>();

  public readonly online$ = this.onlineSubject$.asObservable();

  public readonly isOnline = signal<boolean>(
    typeof navigator !== 'undefined' ? navigator.onLine : true,
  );

  public readonly status = computed<NetworkConnectionStatus>(() => {
    if (!this.isOnline()) {
      return 'offline';
    }

    const realtimeState = this.realtimeService.connectionState();
    if (realtimeState === 'reconnecting' || realtimeState === 'connecting') {
      return 'reconnecting';
    }

    return 'online';
  });

  constructor() {
    this.initListeners();
  }

  private initListeners(): void {
    if (typeof window === 'undefined') {
      return;
    }

    window.addEventListener('online', () => {
      this.isOnline.set(true);
      this.onlineSubject$.next();
      this.snackBar.open('You are back online. Synchronizing board changes...', 'Dismiss', {
        duration: 4000,
      });
    });

    window.addEventListener('offline', () => {
      this.isOnline.set(false);
      this.snackBar.open(
        'You are offline. Changes are saved locally and will sync when you reconnect.',
        'Dismiss',
        {
          duration: 5000,
        },
      );
    });
  }
}
