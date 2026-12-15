import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { distanceMeters } from './location/distance';
import { LocationStatus, UserLocation } from './location/user-location';
import { TourMap } from './map/tour-map';
import { NearbyPlace } from './places/nearby-place';
import { NearbyPlaces } from './places/nearby-places';
import { AppUpdates } from './pwa/app-updates';
import { Narrator } from './speech/narrator';
import { PlaceStories } from './stories/place-stories';
import { Tour } from './tour/tour';

interface LocationProblem {
  title: string;
  text: string;
  canRetry: boolean;
}

const PROBLEMS: Partial<Record<LocationStatus, LocationProblem>> = {
  denied: {
    title: 'Location is turned off',
    text: 'Tour Guide needs your location to show the places around you. Allow location for this site in your browser settings, then try again.',
    canRetry: true,
  },
  unavailable: {
    title: "We can't find your location",
    text: 'Your device could not get a position. Check that location services are on, or move to an open area.',
    canRetry: true,
  },
  unsupported: {
    title: 'Location is not supported',
    text: 'This browser cannot share your location. Try a recent version of Chrome, Safari or Firefox.',
    canRetry: false,
  },
};

@Component({
  imports: [TourMap],
  selector: 'app-root',
  styleUrl: './app.css',
  templateUrl: './app.html',
})
export class App {
  protected readonly location = inject(UserLocation);
  protected readonly nearby = inject(NearbyPlaces);
  protected readonly stories = inject(PlaceStories);
  protected readonly narrator = inject(Narrator);
  protected readonly tour = inject(Tour);
  protected readonly updates = inject(AppUpdates);
  protected readonly problem = computed(() => PROBLEMS[this.location.status()] ?? null);

  protected readonly selectedId = signal<number | null>(null);
  /** Looked up in the current list, so the card closes when a new search no longer returns the place. */
  protected readonly selected = computed(
    () => this.nearby.places().find((place) => place.pageId === this.selectedId()) ?? null,
  );
  /** Live distance to the selected place; the API's distance gets stale while the user walks. */
  protected readonly selectedDistance = computed(() => {
    const place = this.selected();
    const position = this.location.position();
    return place && position ? formatDistance(distanceMeters(position, place)) : null;
  });

  /** The story of the selected place, once loaded. */
  protected readonly story = computed(() => {
    const story = this.stories.story();
    return story && story.pageId === this.selectedId() ? story : null;
  });
  protected readonly storyStatus = computed(() =>
    this.stories.pageId() === this.selectedId() ? this.stories.status() : 'idle',
  );

  /** Set by Listen: speak the story as soon as it has loaded. */
  private readonly playWhenReady = signal(false);

  constructor() {
    this.location.start();

    effect(() => {
      const story = this.story();
      const failed = this.storyStatus() === 'error';
      if ((story || failed) && this.playWhenReady()) {
        untracked(() => {
          // On an error, stop waiting too, or the tour would stay "busy" forever.
          this.playWhenReady.set(false);
          if (story) {
            this.narrator.speak(story.text, story.language, story.audioUrl);
          }
        });
      }
    });

    // Tour mode: when nothing is playing or loading, open and play the next place the user is near.
    effect(() => {
      const next = this.tour.next();
      const busy =
        this.narrator.speaking() || this.playWhenReady() || this.storyStatus() === 'loading';
      if (next && !busy) {
        untracked(() => {
          this.select(next.pageId);
          this.listen(next);
        });
      }
    });

    // Stop talking when the place's card closes (the place left the list).
    effect(() => {
      if (!this.selected()) {
        untracked(() => this.stopListening());
      }
    });

    // A location problem replaces the card, so stop the story and the tour: no talking without a Stop button.
    effect(() => {
      if (this.problem()) {
        untracked(() => {
          this.tour.stop();
          this.stopListening();
        });
      }
    });
  }

  protected select(pageId: number | null): void {
    if (pageId !== this.selectedId()) {
      this.stopListening();
      this.selectedId.set(pageId);
    }
  }

  /** A tap on the map or the card's Close. In tour mode the user's choice wins, like Stop. */
  protected selectByUser(pageId: number | null): void {
    if (this.tour.active() && pageId !== this.selectedId()) {
      this.tour.skipNearby();
    }
    this.select(pageId);
  }

  protected listen(place: NearbyPlace): void {
    // Inside the Listen tap: iPhone Safari blocks speech that starts later, after the story loads.
    this.narrator.unlock();
    // Heard once is enough: the tour won't tell it again.
    this.tour.markTold(place.pageId);
    this.playWhenReady.set(this.narrator.supported);
    this.stories.load(place.pageId);
  }

  protected stopListening(): void {
    this.playWhenReady.set(false);
    this.narrator.stop();
  }

  /** The Stop button. In tour mode it also skips the other places here, so the tour goes quiet. */
  protected stopByUser(): void {
    if (this.tour.active()) {
      this.tour.skipNearby();
    }
    this.stopListening();
  }

  protected toggleTour(): void {
    if (this.tour.active()) {
      this.tour.stop();
      this.stopListening();
    } else {
      // This tap is the user gesture that lets the tour speak later on iPhone Safari.
      this.narrator.unlock();
      this.tour.start();
    }
  }
}

function formatDistance(meters: number): string {
  // Round before choosing the unit, so 996 m reads "1.0 km away", not "1000 m away".
  const rounded = Math.round(meters / 10) * 10;
  return rounded < 1000 ? `${rounded} m away` : `${(meters / 1000).toFixed(1)} km away`;
}
