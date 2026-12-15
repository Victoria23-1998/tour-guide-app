import { Component, input, output, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { App } from './app';
import { LocationStatus, Position, UserLocation } from './location/user-location';
import { TourMap } from './map/tour-map';
import { NearbyPlace } from './places/nearby-place';
import { NearbyPlaces, PlacesStatus } from './places/nearby-places';
import { AppUpdates } from './pwa/app-updates';
import { Narrator } from './speech/narrator';
import { PlaceStories, StoryStatus } from './stories/place-stories';
import { PlaceStory } from './stories/place-story';

// jsdom has no WebGL, so the real map is replaced with a stub that has the same inputs and output.
@Component({ selector: 'app-tour-map', template: '' })
class FakeTourMap {
  readonly places = input<NearbyPlace[]>([]);
  readonly selectedId = input<number | null>(null);
  readonly placeSelect = output<NearbyPlace | null>();
}

describe('App', () => {
  const sol: NearbyPlace = {
    pageId: 42,
    title: 'Puerta del Sol',
    lat: 40.4169,
    lon: -3.7035,
    distanceMeters: 5,
  };

  let location: {
    status: ReturnType<typeof signal<LocationStatus>>;
    position: ReturnType<typeof signal<Position | null>>;
    start: ReturnType<typeof vi.fn>;
  };
  let nearby: {
    status: ReturnType<typeof signal<PlacesStatus>>;
    places: ReturnType<typeof signal<NearbyPlace[]>>;
    reload: ReturnType<typeof vi.fn>;
  };
  let stories: ReturnType<typeof fakeStories>;
  let narrator: ReturnType<typeof fakeNarrator>;

  /** Like PlaceStories, without HTTP: the test calls finish() to deliver a story. */
  function fakeStories() {
    const pageId = signal<number | null>(null);
    const story = signal<PlaceStory | null>(null);
    const status = signal<StoryStatus>('idle');
    return {
      pageId,
      story,
      status,
      load: vi.fn((id: number) => {
        pageId.set(id);
        status.set('loading');
      }),
      clear: vi.fn(),
      finish(value: PlaceStory) {
        story.set(value);
        status.set('ready');
      },
    };
  }

  /** Like Narrator, without speech (jsdom has none). */
  function fakeNarrator() {
    const speaking = signal(false);
    return {
      supported: true,
      speaking,
      preparing: signal(false),
      speak: vi.fn(() => speaking.set(true)),
      stop: vi.fn(() => speaking.set(false)),
      unlock: vi.fn(),
    };
  }

  beforeEach(async () => {
    stories = fakeStories();
    narrator = fakeNarrator();
    location = {
      status: signal<LocationStatus>('locating'),
      position: signal<Position | null>(null),
      start: vi.fn(),
    };
    nearby = {
      status: signal<PlacesStatus>('idle'),
      places: signal<NearbyPlace[]>([]),
      reload: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [App],
      providers: [
        { provide: UserLocation, useValue: location },
        { provide: NearbyPlaces, useValue: nearby },
        { provide: PlaceStories, useValue: stories },
        { provide: Narrator, useValue: narrator },
      ],
    })
      .overrideComponent(App, { remove: { imports: [TourMap] }, add: { imports: [FakeTourMap] } })
      .compileComponents();
  });

  async function render(status: LocationStatus, placesStatus: PlacesStatus = 'idle') {
    location.status.set(status);
    nearby.status.set(placesStatus);
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    return fixture;
  }

  it('starts watching the location', async () => {
    await render('locating');
    expect(location.start).toHaveBeenCalledTimes(1);
  });

  it('renders the app name', async () => {
    const page = (await render('tracking')).nativeElement as HTMLElement;
    expect(page.querySelector('h1')?.textContent).toContain('Tour Guide');
  });

  it('shows a message while locating', async () => {
    const page = (await render('locating')).nativeElement as HTMLElement;
    expect(page.querySelector('[role="status"]')?.textContent).toContain('Finding your location');
  });

  it('shows no message when places are shown', async () => {
    nearby.places.set([sol]);
    const page = (await render('tracking', 'ready')).nativeElement as HTMLElement;
    expect(page.querySelector('[role="status"], [role="alert"]')).toBeNull();
  });

  it('explains denied permission and lets the user try again', async () => {
    const page = (await render('denied')).nativeElement as HTMLElement;
    const alert = page.querySelector('[role="alert"]');
    expect(alert?.textContent).toContain('Location is turned off');

    alert?.querySelector('button')?.click();
    expect(location.start).toHaveBeenCalledTimes(2);
  });

  it('has no retry button when geolocation is unsupported', async () => {
    const page = (await render('unsupported')).nativeElement as HTMLElement;
    expect(page.querySelector('[role="alert"]')?.textContent).toContain('not supported');
    expect(page.querySelector('[role="alert"] button')).toBeNull();
  });

  it('shows a message while places load', async () => {
    const page = (await render('tracking', 'loading')).nativeElement as HTMLElement;
    expect(page.querySelector('[role="status"]')?.textContent).toContain('Finding places nearby');
  });

  it('says when no places are found', async () => {
    const page = (await render('tracking', 'empty')).nativeElement as HTMLElement;
    expect(page.querySelector('[role="status"]')?.textContent).toContain('No places found');
  });

  it('lets the user retry when places fail to load', async () => {
    const page = (await render('tracking', 'error')).nativeElement as HTMLElement;
    const alert = page.querySelector('[role="alert"]');
    expect(alert?.textContent).toContain("couldn't load nearby places");

    alert?.querySelector('button')?.click();
    expect(nearby.reload).toHaveBeenCalled();
  });

  it('shows a card for the place tapped on the map', async () => {
    location.position.set({ lat: 40.4169, lon: -3.7074, accuracy: 10 }); // about 330 m west
    nearby.places.set([sol]);
    const fixture = await render('tracking', 'ready');
    const map = fixture.debugElement.query(By.directive(FakeTourMap))
      .componentInstance as FakeTourMap;

    map.placeSelect.emit(sol);
    await fixture.whenStable();

    const card = (fixture.nativeElement as HTMLElement).querySelector(
      '[aria-label="Selected place"]',
    );
    expect(card?.querySelector('h2')?.textContent).toContain('Puerta del Sol');
    expect(card?.textContent).toContain('330 m away');
    expect(card?.textContent).toContain('Listen');
    // Stories use the AI's daily quota, so opening a card doesn't load one.
    expect(stories.load).not.toHaveBeenCalled();
    expect(map.selectedId()).toBe(42);

    card?.querySelector<HTMLButtonElement>('[aria-label="Close"]')?.click();
    await fixture.whenStable();
    expect(map.selectedId()).toBeNull();
  });

  it('switches to kilometers when the rounded distance reaches 1000 m', async () => {
    location.position.set({ lat: 40.4169 + 0.00896, lon: -3.7035, accuracy: 10 }); // about 996 m north
    nearby.places.set([sol]);
    const fixture = await render('tracking', 'ready');
    fixture.debugElement.query(By.directive(FakeTourMap)).componentInstance.placeSelect.emit(sol);
    await fixture.whenStable();

    const card = (fixture.nativeElement as HTMLElement).querySelector(
      '[aria-label="Selected place"]',
    );
    expect(card?.textContent).toContain('1.0 km away');
  });

  it('closes the card when a new search no longer returns the place', async () => {
    nearby.places.set([sol]);
    const fixture = await render('tracking', 'ready');
    const map = fixture.debugElement.query(By.directive(FakeTourMap))
      .componentInstance as FakeTourMap;
    map.placeSelect.emit(sol);
    await fixture.whenStable();

    nearby.places.set([{ ...sol, pageId: 7, title: 'Plaza Mayor' }]);
    await fixture.whenStable();

    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('[aria-label="Selected place"]')).toBeNull();
    expect(map.selectedId()).toBeNull();
  });

  it('offers a reload when a new version of the app is ready', async () => {
    const updates = TestBed.inject(AppUpdates);
    const reload = vi.spyOn(updates, 'reload').mockImplementation(() => {});
    const fixture = await render('tracking', 'ready');
    const page = fixture.nativeElement as HTMLElement;
    expect(page.textContent).not.toContain('new version');

    updates.ready.set(true);
    await fixture.whenStable();
    [...page.querySelectorAll('button')].find((b) => b.textContent?.includes('Reload'))!.click();

    expect(page.textContent).toContain('A new version is ready');
    expect(reload).toHaveBeenCalled();
  });

  describe('stories', () => {
    const story: PlaceStory = {
      pageId: 42,
      title: 'Puerta del Sol',
      text: 'Bienvenido a la Puerta del Sol, el corazón de Madrid.',
      language: 'es',
      wikipediaUrl: 'https://es.wikipedia.org/wiki/Puerta_del_Sol',
      audioUrl: '/api/places/42/story/audio',
    };

    async function openCard() {
      nearby.places.set([sol]);
      const fixture = await render('tracking', 'ready');
      fixture.debugElement.query(By.directive(FakeTourMap)).componentInstance.placeSelect.emit(sol);
      await fixture.whenStable();
      const card = () =>
        (fixture.nativeElement as HTMLElement).querySelector('[aria-label="Selected place"]')!;
      const button = (label: string) =>
        [...card().querySelectorAll('button')].find((b) => b.textContent?.includes(label));
      return { fixture, card, button };
    }

    it('loads the story on Listen and reads it aloud when it arrives', async () => {
      const { fixture, card, button } = await openCard();

      button('Listen')!.click();
      await fixture.whenStable();
      expect(stories.load).toHaveBeenCalledWith(42);
      expect(card().textContent).toContain('Getting the story');

      stories.finish(story);
      await fixture.whenStable();
      expect(narrator.speak).toHaveBeenCalledWith(story.text, 'es', story.audioUrl);
      const text = card().querySelector('[data-testid="story-text"]');
      expect(text?.textContent).toContain('corazón de Madrid');
      expect(text?.getAttribute('lang')).toBe('es');
      expect(card().querySelector('a')?.getAttribute('href')).toBe(story.wikipediaUrl);
      expect(button('Stop')).toBeDefined();
    });

    it('stops reading on Stop and when the card closes', async () => {
      const { fixture, button, card } = await openCard();
      button('Listen')!.click();
      stories.finish(story);
      await fixture.whenStable();

      button('Stop')!.click();
      await fixture.whenStable();
      expect(narrator.stop).toHaveBeenCalled();
      expect(button('Listen')).toBeDefined();

      button('Listen')!.click();
      await fixture.whenStable();
      narrator.stop.mockClear();
      card().querySelector<HTMLButtonElement>('[aria-label="Close"]')!.click();
      await fixture.whenStable();
      expect(narrator.stop).toHaveBeenCalled();
    });

    it('explains when the story could not be loaded', async () => {
      const { fixture, card, button } = await openCard();
      button('Listen')!.click();
      stories.status.set('error');
      await fixture.whenStable();

      expect(card().querySelector('[role="alert"]')?.textContent).toContain("couldn't get");
      expect(button('Listen')).toBeDefined();
      expect(narrator.speak).not.toHaveBeenCalled();
    });

    it('opens and reads the nearest place in tour mode, once', async () => {
      location.position.set({ lat: 40.4169, lon: -3.7035, accuracy: 10 }); // at the place
      nearby.places.set([sol]);
      const fixture = await render('tracking', 'ready');
      const page = fixture.nativeElement as HTMLElement;

      page.querySelector<HTMLButtonElement>('[aria-label="Start the tour"]')!.click();
      await fixture.whenStable();
      expect(narrator.unlock).toHaveBeenCalled();
      expect(page.textContent).toContain('Tour on');
      expect(page.querySelector('[aria-label="Selected place"] h2')?.textContent).toContain(
        'Puerta del Sol',
      );
      expect(stories.load).toHaveBeenCalledWith(42);

      stories.finish(story);
      await fixture.whenStable();
      expect(narrator.speak).toHaveBeenCalledTimes(1);

      // The story ends while the user is still there: it isn't told again.
      narrator.speaking.set(false);
      await fixture.whenStable();
      expect(stories.load).toHaveBeenCalledTimes(1);
    });

    /** Three places within 60 m of the user, who stands at `sol`. */
    async function startTourAmongThreePlaces() {
      const metro: NearbyPlace = { ...sol, pageId: 7, title: 'Sol metro', lat: 40.417 }; // 11 m
      const bear: NearbyPlace = { ...sol, pageId: 8, title: 'The Bear', lon: -3.7036 }; // 8 m
      location.position.set({ lat: 40.4169, lon: -3.7035, accuracy: 10 });
      nearby.places.set([sol, metro, bear]);
      const fixture = await render('tracking', 'ready');
      const page = fixture.nativeElement as HTMLElement;
      page.querySelector<HTMLButtonElement>('[aria-label="Start the tour"]')!.click();
      await fixture.whenStable();
      const map = fixture.debugElement.query(By.directive(FakeTourMap))
        .componentInstance as FakeTourMap;
      return { fixture, page, map, metro, bear };
    }

    it('keeps touring after a story fails to load', async () => {
      const { fixture } = await startTourAmongThreePlaces();
      expect(stories.load).toHaveBeenLastCalledWith(42);

      stories.status.set('error');
      await fixture.whenStable();

      expect(stories.load).toHaveBeenLastCalledWith(8);
    });

    it("doesn't override the user's choice in tour mode", async () => {
      const { fixture, page, map, metro } = await startTourAmongThreePlaces();
      stories.finish(story);
      await fixture.whenStable();

      map.placeSelect.emit(metro);
      await fixture.whenStable();

      expect(page.querySelector('[aria-label="Selected place"] h2')?.textContent).toContain(
        'Sol metro',
      );
      expect(stories.load).toHaveBeenCalledTimes(1);
      expect(narrator.speaking()).toBe(false);
    });

    it("doesn't retell a story the user already listened to", async () => {
      const { fixture, button } = await openCard();
      button('Listen')!.click();
      stories.finish(story);
      await fixture.whenStable();
      narrator.speaking.set(false);
      await fixture.whenStable();

      location.position.set({ lat: 40.4169, lon: -3.7035, accuracy: 10 });
      (fixture.nativeElement as HTMLElement)
        .querySelector<HTMLButtonElement>('[aria-label="Start the tour"]')!
        .click();
      await fixture.whenStable();

      expect(stories.load).toHaveBeenCalledTimes(1);
      expect(narrator.speak).toHaveBeenCalledTimes(1);
    });

    it('stops the story and the tour when a location problem appears', async () => {
      const { fixture } = await startTourAmongThreePlaces();
      stories.finish(story);
      await fixture.whenStable();
      expect(narrator.speaking()).toBe(true);

      location.status.set('denied');
      await fixture.whenStable();

      expect(narrator.speaking()).toBe(false);
      expect((fixture.nativeElement as HTMLElement).textContent).not.toContain('Tour on');
      expect(stories.load).toHaveBeenCalledTimes(1);
    });

    it('has no tour button without speech', async () => {
      narrator.supported = false;
      const page = (await render('tracking', 'ready')).nativeElement as HTMLElement;

      expect(page.querySelector('[aria-label="Start the tour"]')).toBeNull();
    });

    it('moves on to the next place when a story ends, but goes quiet after Stop', async () => {
      const metro: NearbyPlace = { ...sol, pageId: 7, title: 'Sol metro', lat: 40.417 }; // 11 m
      const bear: NearbyPlace = { ...sol, pageId: 8, title: 'The Bear', lon: -3.7036 }; // 8 m
      location.position.set({ lat: 40.4169, lon: -3.7035, accuracy: 10 });
      nearby.places.set([sol, metro, bear]);
      const fixture = await render('tracking', 'ready');
      const page = fixture.nativeElement as HTMLElement;
      page.querySelector<HTMLButtonElement>('[aria-label="Start the tour"]')!.click();
      await fixture.whenStable();
      stories.finish(story);
      await fixture.whenStable();

      // The first story ends on its own: the tour opens the next closest place.
      narrator.speaking.set(false);
      await fixture.whenStable();
      expect(stories.load).toHaveBeenLastCalledWith(8);

      // The user presses Stop during that story: the remaining place here is skipped.
      stories.finish({ ...story, pageId: 8 });
      await fixture.whenStable();
      [...page.querySelectorAll('button')].find((b) => b.textContent?.includes('Stop'))!.click();
      await fixture.whenStable();
      expect(stories.load).toHaveBeenCalledTimes(2);
      expect(narrator.speaking()).toBe(false);
    });
  });
});
