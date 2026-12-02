import { DestroyRef, Injectable, InjectionToken, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { SwUpdate } from '@angular/service-worker';

/** Reloads the page; a token so tests can replace it (jsdom can't reload). */
export const PAGE_RELOAD = new InjectionToken<() => void>('PAGE_RELOAD', {
  factory: () => () => location.reload(),
});

/** How often an app that stays open (e.g. installed on a phone) checks for a new version. */
const CHECK_INTERVAL_MS = 60 * 60 * 1000;

/**
 * Tells an installed app about a new deployment. Without this, a PWA that stays open keeps running the
 * old version until all its windows are closed.
 */
@Injectable({ providedIn: 'root' })
export class AppUpdates {
  private readonly reloadPage = inject(PAGE_RELOAD);

  /** A new version is downloaded and starts on the next reload. */
  readonly ready = signal(false);

  constructor() {
    // Optional: tests and dev builds have no service worker.
    const updates = inject(SwUpdate, { optional: true });
    if (!updates?.isEnabled) {
      return;
    }

    updates.versionUpdates.pipe(takeUntilDestroyed()).subscribe((event) => {
      if (event.type === 'VERSION_READY') {
        this.ready.set(true);
      }
    });
    // The cached version is broken (e.g. the browser evicted a file): only a reload recovers.
    updates.unrecoverable.pipe(takeUntilDestroyed()).subscribe(() => this.reloadPage());

    const timer = setInterval(
      () => void updates.checkForUpdate().catch(() => {}),
      CHECK_INTERVAL_MS,
    );
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  reload(): void {
    this.reloadPage();
  }
}
