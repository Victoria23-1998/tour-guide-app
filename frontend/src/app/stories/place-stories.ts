import { httpResource } from '@angular/common/http';
import { Injectable, computed, signal } from '@angular/core';
import { PlaceStory } from './place-story';

export type StoryStatus = 'idle' | 'loading' | 'ready' | 'error';

/**
 * Loads the story of one place at a time. Stories use the AI's daily quota (the backend caches them),
 * so a story is only requested when the user asks for it, never just because a card is open.
 */
@Injectable({ providedIn: 'root' })
export class PlaceStories {
  private readonly requestedId = signal<number | null>(null);

  private readonly resource = httpResource<PlaceStory>(() => {
    const pageId = this.requestedId();
    return pageId === null ? undefined : `/api/places/${pageId}/story`;
  });

  /** The page whose story is loading or loaded. */
  readonly pageId = this.requestedId.asReadonly();

  readonly story = computed(() => (this.resource.hasValue() ? this.resource.value() : null));

  readonly status = computed<StoryStatus>(() => {
    if (this.requestedId() === null) {
      return 'idle';
    }
    if (this.resource.error()) {
      return 'error';
    }
    return this.resource.isLoading() ? 'loading' : 'ready';
  });

  load(pageId: number): void {
    if (this.requestedId() !== pageId) {
      this.requestedId.set(pageId);
    } else if (this.status() === 'error') {
      this.resource.reload();
    }
    // Same page, already loading or loaded: nothing to do, so a double tap sends one request.
  }

  clear(): void {
    this.requestedId.set(null);
  }
}
