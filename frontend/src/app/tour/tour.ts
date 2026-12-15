import { Injectable, computed, inject, signal } from '@angular/core';
import { LatLon, distanceMeters } from '../location/distance';
import { UserLocation } from '../location/user-location';
import { NearbyPlace } from '../places/nearby-place';
import { NearbyPlaces } from '../places/nearby-places';

/** In tour mode, a place's story starts when the user is this close to it. */
export const TOUR_RADIUS_METERS = 60;

/**
 * Tour mode: while it's on, the app tells the story of each place the user walks up to, once.
 * This service only decides which place is next; the App opens it and plays it.
 */
@Injectable({ providedIn: 'root' })
export class Tour {
  private readonly location = inject(UserLocation);
  private readonly nearby = inject(NearbyPlaces);
  private readonly told = signal<ReadonlySet<number>>(new Set());

  readonly active = signal(false);

  /** The closest place within the tour radius whose story hasn't been told yet. */
  readonly next = computed(() =>
    this.active()
      ? pickNextPlace(this.location.position(), this.nearby.places(), this.told())
      : null,
  );

  start(): void {
    this.active.set(true);
  }

  stop(): void {
    this.active.set(false);
  }

  markTold(pageId: number): void {
    this.told.update((told) => new Set(told).add(pageId));
  }

  /**
   * When the user presses Stop, they want silence, not the next story around them. Marking every
   * place in range as told makes the tour wait until they walk to new places.
   */
  skipNearby(): void {
    const position = this.location.position();
    if (!position) {
      return;
    }
    const inRange = this.nearby
      .places()
      .filter((place) => distanceMeters(position, place) <= TOUR_RADIUS_METERS);
    this.told.update((told) => new Set([...told, ...inRange.map((place) => place.pageId)]));
  }
}

export function pickNextPlace(
  position: LatLon | null,
  places: NearbyPlace[],
  told: ReadonlySet<number>,
  radiusMeters = TOUR_RADIUS_METERS,
): NearbyPlace | null {
  if (!position) {
    return null;
  }
  let nearest: NearbyPlace | null = null;
  let nearestDistance = Infinity;
  for (const place of places) {
    const distance = distanceMeters(position, place);
    if (!told.has(place.pageId) && distance <= radiusMeters && distance < nearestDistance) {
      nearest = place;
      nearestDistance = distance;
    }
  }
  return nearest;
}
