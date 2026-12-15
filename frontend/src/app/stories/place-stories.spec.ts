import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { PlaceStories } from './place-stories';
import { PlaceStory } from './place-story';

describe('PlaceStories', () => {
  const story: PlaceStory = {
    pageId: 42,
    title: 'Puerta del Sol',
    text: 'Welcome to the Puerta del Sol.',
    language: 'es',
    wikipediaUrl: 'https://es.wikipedia.org/wiki/Puerta_del_Sol',
    audioUrl: '/api/places/42/story/audio',
  };

  let http: HttpTestingController;
  let stories: PlaceStories;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    stories = TestBed.inject(PlaceStories);
  });

  afterEach(() => http.verify());

  /** Runs effects, then waits one macrotask so the resource's promises finish. */
  async function settle() {
    TestBed.tick();
    await new Promise((resolve) => setTimeout(resolve));
    TestBed.tick();
  }

  it('requests nothing until a story is asked for', async () => {
    await settle();
    http.expectNone(() => true);
    expect(stories.status()).toBe('idle');
  });

  it('loads a story', async () => {
    stories.load(42);
    await settle();

    const request = http.expectOne('/api/places/42/story');
    expect(stories.status()).toBe('loading');

    request.flush(story);
    await settle();
    expect(stories.status()).toBe('ready');
    expect(stories.story()).toEqual(story);
    expect(stories.pageId()).toBe(42);
  });

  it('sends one request when asked twice for the same place', async () => {
    stories.load(42);
    await settle();
    stories.load(42);
    await settle();

    http.expectOne('/api/places/42/story').flush(story);
  });

  it('reports an error and tries again on the next load', async () => {
    stories.load(42);
    await settle();
    http.expectOne('/api/places/42/story').flush(null, { status: 502, statusText: 'Bad Gateway' });
    await settle();
    expect(stories.status()).toBe('error');

    stories.load(42);
    await settle();
    http.expectOne('/api/places/42/story').flush(story);
    await settle();
    expect(stories.status()).toBe('ready');
  });
});
