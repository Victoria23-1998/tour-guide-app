import { TestBed } from '@angular/core/testing';
import { SwUpdate, UnrecoverableStateEvent, VersionEvent } from '@angular/service-worker';
import { Subject } from 'rxjs';
import { AppUpdates, PAGE_RELOAD } from './app-updates';

describe('AppUpdates', () => {
  let versionUpdates: Subject<VersionEvent>;
  let unrecoverable: Subject<UnrecoverableStateEvent>;
  let reload: ReturnType<typeof vi.fn>;

  function create(isEnabled = true) {
    versionUpdates = new Subject();
    unrecoverable = new Subject();
    reload = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        { provide: PAGE_RELOAD, useValue: reload },
        {
          provide: SwUpdate,
          useValue: {
            isEnabled,
            versionUpdates,
            unrecoverable,
            checkForUpdate: vi.fn(() => Promise.resolve(false)),
          },
        },
      ],
    });
    return TestBed.inject(AppUpdates);
  }

  it('reports a new version once it is ready', () => {
    const updates = create();

    versionUpdates.next({ type: 'VERSION_DETECTED' } as VersionEvent);
    expect(updates.ready()).toBe(false);

    versionUpdates.next({ type: 'VERSION_READY' } as VersionEvent);
    expect(updates.ready()).toBe(true);
  });

  it('reloads when the cached version is broken', () => {
    create();

    unrecoverable.next({ type: 'UNRECOVERABLE_STATE', reason: 'evicted' });

    expect(reload).toHaveBeenCalled();
  });

  it('does nothing without a service worker', () => {
    const updates = create(false);

    versionUpdates.next({ type: 'VERSION_READY' } as VersionEvent);

    expect(updates.ready()).toBe(false);
  });
});
