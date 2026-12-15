import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AUDIO_PLAYER, AUDIO_WAIT_MS, Narrator, pickVoice, splitIntoChunks } from './narrator';

/** A fake `<audio>` element: jsdom can't play audio. */
class FakePlayer {
  src = '';
  onended: (() => void) | null = null;
  onerror: (() => void) | null = null;
  play = vi.fn(() => Promise.resolve());
  pause = vi.fn();
}

/** A fake `speechSynthesis`: records what would be spoken, and lets the test end an utterance. */
class FakeUtterance {
  lang = '';
  voice: SpeechSynthesisVoice | null = null;
  onend: (() => void) | null = null;
  onerror: (() => void) | null = null;
  constructor(public text: string) {}
}

describe('Narrator', () => {
  let spoken: FakeUtterance[];
  let synthesis: {
    speak: ReturnType<typeof vi.fn>;
    cancel: ReturnType<typeof vi.fn>;
    getVoices: () => SpeechSynthesisVoice[];
  };
  let player: FakePlayer;

  beforeEach(() => {
    player = new FakePlayer();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AUDIO_PLAYER, useValue: player },
      ],
    });
    // jsdom has no object URLs for downloaded files.
    URL.createObjectURL = vi.fn(() => 'blob:story');
    URL.revokeObjectURL = vi.fn();
    spoken = [];
    synthesis = {
      speak: vi.fn((utterance: FakeUtterance) => spoken.push(utterance)),
      cancel: vi.fn(() => (spoken = [])),
      getVoices: () => [{ name: 'Daniel', lang: 'en-GB', default: true } as SpeechSynthesisVoice],
    };
    vi.stubGlobal('speechSynthesis', synthesis);
    vi.stubGlobal('SpeechSynthesisUtterance', FakeUtterance);
  });

  afterEach(() => vi.unstubAllGlobals());

  it('speaks the text in sentence chunks and reports when it is done', () => {
    const narrator = TestBed.inject(Narrator);

    narrator.speak('First sentence. Second sentence!');

    expect(narrator.supported).toBe(true);
    expect(narrator.speaking()).toBe(true);
    expect(spoken.map((u) => u.text)).toEqual(['First sentence. Second sentence!']);
    expect(spoken[0].lang).toBe('en-GB');

    spoken[spoken.length - 1].onend?.();
    expect(narrator.speaking()).toBe(false);
  });

  it('reads a Spanish story with a Spanish voice', () => {
    synthesis.getVoices = () => [
      { name: 'Daniel', lang: 'en-GB', default: true } as SpeechSynthesisVoice,
      { name: 'Monica', lang: 'es-ES', default: false } as SpeechSynthesisVoice,
    ];
    const narrator = TestBed.inject(Narrator);

    narrator.speak('Hola. Bienvenido a la Puerta del Sol.', 'es');

    expect(spoken[0].lang).toBe('es-ES');
    expect(spoken[0].voice?.name).toBe('Monica');
  });

  it("sets a standard language tag for Android's voices", () => {
    synthesis.getVoices = () => [
      { name: 'Google español', lang: 'es_US', default: false } as SpeechSynthesisVoice,
    ];
    const narrator = TestBed.inject(Narrator);

    narrator.speak('Hola.', 'es');

    expect(spoken[0].lang).toBe('es-US');
  });

  it('still sets the language when no voice matches', () => {
    const narrator = TestBed.inject(Narrator);

    narrator.speak('Hola.', 'es');

    expect(spoken[0].lang).toBe('es');
    expect(spoken[0].voice).toBeNull();
  });

  it('stops speaking', () => {
    const narrator = TestBed.inject(Narrator);
    narrator.speak('Hello there.');

    narrator.stop();

    expect(synthesis.cancel).toHaveBeenCalled();
    expect(narrator.speaking()).toBe(false);
  });

  it('ignores the end of an older story', () => {
    const narrator = TestBed.inject(Narrator);
    narrator.speak('Old story.');
    const old = spoken[0];

    narrator.speak('New story.');
    old.onend?.();

    expect(narrator.speaking()).toBe(true);
  });

  it('cancels the rest of the story when a piece fails', () => {
    const narrator = TestBed.inject(Narrator);
    narrator.speak('a'.repeat(150) + '. ' + 'b'.repeat(150) + '.');
    expect(spoken.length).toBe(2);

    spoken[0].onerror?.();

    expect(synthesis.cancel).toHaveBeenCalled();
    expect(narrator.speaking()).toBe(false);
  });

  it('unlocks speech with a silent, non-empty utterance', () => {
    const narrator = TestBed.inject(Narrator);

    narrator.unlock();

    expect(spoken[0].text).toBe(' ');
    expect((spoken[0] as FakeUtterance & { volume: number }).volume).toBe(0);
  });

  it('does nothing when the browser has no speech and no audio', () => {
    vi.unstubAllGlobals();
    vi.stubGlobal('speechSynthesis', undefined);
    TestBed.overrideProvider(AUDIO_PLAYER, { useValue: null });
    const narrator = TestBed.inject(Narrator);

    narrator.speak('Hello.', 'en', '/api/places/1/story/audio');

    expect(narrator.supported).toBe(false);
    expect(narrator.speaking()).toBe(false);
  });

  describe('with the AI voice', () => {
    const audioUrl = '/api/places/1/story/audio';
    let http: HttpTestingController;

    beforeEach(() => (http = TestBed.inject(HttpTestingController)));
    afterEach(() => http.verify());

    /** Lets the download's subscriber and play()'s promise run. */
    const settle = () => new Promise((resolve) => setTimeout(resolve));

    it('downloads and plays the audio instead of the phone voice', async () => {
      const narrator = TestBed.inject(Narrator);

      narrator.speak('Hola.', 'es', audioUrl);
      expect(narrator.speaking()).toBe(true);
      expect(narrator.preparing()).toBe(true);

      http.expectOne(audioUrl).flush(new Blob(['RIFF']));
      await settle();
      expect(narrator.preparing()).toBe(false);
      expect(player.src).toBe('blob:story');
      expect(player.play).toHaveBeenCalled();
      expect(spoken).toEqual([]);

      player.onended?.();
      expect(narrator.speaking()).toBe(false);
      expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:story');
    });

    it('reads with the phone voice when the audio download fails', async () => {
      const narrator = TestBed.inject(Narrator);

      narrator.speak('Hola.', 'es', audioUrl);
      http.expectOne(audioUrl).flush(null, { status: 502, statusText: 'Bad Gateway' });
      await settle();

      expect(narrator.preparing()).toBe(false);
      expect(narrator.speaking()).toBe(true);
      expect(spoken.map((u) => u.text)).toEqual(['Hola.']);
      expect(spoken[0].lang).toBe('es');
    });

    it('reads with the phone voice when the browser blocks the audio', async () => {
      player.play.mockReturnValueOnce(Promise.reject(new Error('NotAllowedError')));
      const narrator = TestBed.inject(Narrator);

      narrator.speak('Hola.', 'es', audioUrl);
      http.expectOne(audioUrl).flush(new Blob(['RIFF']));
      await settle();

      expect(spoken.map((u) => u.text)).toEqual(['Hola.']);
    });

    it('falls back only once when a file both fails to play and fires an error', async () => {
      player.play.mockReturnValueOnce(Promise.reject(new Error('NotSupportedError')));
      const narrator = TestBed.inject(Narrator);

      narrator.speak('Hola.', 'es', audioUrl);
      http.expectOne(audioUrl).flush(new Blob(['not audio']));
      player.onerror?.();
      await settle();

      expect(spoken.map((u) => u.text)).toEqual(['Hola.']);
    });

    it('stops waiting for a slow voice and reads with the phone voice', () => {
      vi.useFakeTimers();
      try {
        const narrator = TestBed.inject(Narrator);
        narrator.speak('Hola.', 'es', audioUrl);
        const request = http.expectOne(audioUrl);

        vi.advanceTimersByTime(AUDIO_WAIT_MS);

        expect(request.cancelled).toBe(true);
        expect(narrator.preparing()).toBe(false);
        expect(spoken.map((u) => u.text)).toEqual(['Hola.']);
      } finally {
        vi.useRealTimers();
      }
    });

    it('cancels the download on Stop', () => {
      const narrator = TestBed.inject(Narrator);
      narrator.speak('Hola.', 'es', audioUrl);
      const request = http.expectOne(audioUrl);

      narrator.stop();

      expect(request.cancelled).toBe(true);
      expect(narrator.speaking()).toBe(false);
      expect(narrator.preparing()).toBe(false);
    });

    it('stops the audio on Stop', async () => {
      const narrator = TestBed.inject(Narrator);
      narrator.speak('Hola.', 'es', audioUrl);
      http.expectOne(audioUrl).flush(new Blob(['RIFF']));
      await settle();

      narrator.stop();

      expect(player.pause).toHaveBeenCalled();
      expect(narrator.speaking()).toBe(false);
      // The old story's end no longer changes anything.
      narrator.speak('Otra.', 'es');
      player.onended?.();
      expect(narrator.speaking()).toBe(true);
    });

    it('unlocks the audio player with silence inside a tap', () => {
      const narrator = TestBed.inject(Narrator);

      narrator.unlock();

      // "UklGR" is "RIFF" in base64. Real samples, not an empty file: Safari may ignore that.
      expect(player.src).toMatch(/^data:audio\/wav;base64,UklGR/);
      const wav = atob(player.src.split(',')[1]);
      expect(wav.length).toBe(44 + 800);
      expect(wav.charCodeAt(44)).toBe(128); // silence in 8-bit WAV
      expect(player.play).toHaveBeenCalled();
    });
  });
});

describe('splitIntoChunks', () => {
  it('joins short sentences and keeps each chunk under the limit', () => {
    const text = 'One. Two two. Three three three. Four!';

    expect(splitIntoChunks(text, 20)).toEqual(['One. Two two.', 'Three three three.', 'Four!']);
  });

  it('cuts a very long sentence at a space', () => {
    const chunks = splitIntoChunks('word '.repeat(100).trim() + '.', 50);

    expect(chunks.every((chunk) => chunk.length <= 50)).toBe(true);
    expect(chunks.join(' ')).toBe('word '.repeat(100).trim() + '.');
  });

  it('keeps decimal numbers in one piece', () => {
    expect(
      splitIntoChunks('The square is 1.5 km from the palace. It opened in 1.766!', 20),
    ).toEqual(['The square is 1.5 km', 'from the palace.', 'It opened in 1.766!']);
  });

  it('returns nothing for empty text', () => {
    expect(splitIntoChunks('   ')).toEqual([]);
  });
});

describe('pickVoice', () => {
  const voice = (name: string, lang: string, isDefault = false, voiceURI = name) =>
    ({ name, lang, default: isDefault, voiceURI }) as SpeechSynthesisVoice;

  it("finds Safari's premium voice by its id, even with the same name as the basic one", () => {
    const voices = [
      voice('Mónica', 'es-ES', true, 'com.apple.voice.compact.es-ES.Monica'),
      voice('Mónica', 'es-ES', false, 'com.apple.voice.premium.es-ES.Monica'),
    ];

    expect(pickVoice(voices, 'es')?.voiceURI).toBe('com.apple.voice.premium.es-ES.Monica');
  });

  it('prefers premium, then enhanced, then Google, then the default voice', () => {
    const basic = voice('Jorge', 'es-ES', true);
    const google = voice('Google español', 'es-ES');
    const enhanced = voice('Paulina (Mejorada)', 'es-MX');
    const premium = voice('Marisol', 'es-ES', false, 'com.apple.voice.premium.es-ES.Marisol');

    expect(pickVoice([basic, google, enhanced, premium], 'es')).toBe(premium);
    expect(pickVoice([basic, google, enhanced], 'es')).toBe(enhanced);
    expect(pickVoice([basic, google], 'es')).toBe(google);
    expect(pickVoice([voice('Paulina', 'es-MX'), basic], 'es')).toBe(basic);
  });

  it('prefers a natural voice in the language', () => {
    const voices = [
      voice('Monica', 'es-ES', true),
      voice('Alex', 'en-US'),
      voice('Aria Natural', 'en-US'),
    ];

    expect(pickVoice(voices, 'en')?.name).toBe('Aria Natural');
  });

  it('picks a Spanish voice for a Spanish story, the default one first', () => {
    const voices = [
      voice('Aria Natural', 'en-US', true),
      voice('Paulina', 'es-MX'),
      voice('Monica', 'es-ES', true),
    ];

    expect(pickVoice(voices, 'es')?.name).toBe('Monica');
  });

  it("understands Android's underscore in language tags", () => {
    expect(pickVoice([voice('Google español', 'es_US')], 'es')?.name).toBe('Google español');
  });

  it('does not take a language that only starts with the same letters', () => {
    // "est" (Estonian) is not "es".
    expect(pickVoice([voice('Anu', 'et-EE'), voice('Mari', 'est')], 'es')).toBeNull();
  });

  it('returns null without a voice in the language', () => {
    expect(pickVoice([voice('Monica', 'es-ES')], 'en')).toBeNull();
  });
});
