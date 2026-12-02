import { TestBed } from '@angular/core/testing';
import { Narrator, pickVoice, splitIntoChunks } from './narrator';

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

  beforeEach(() => {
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

  it('does nothing when the browser has no speech', () => {
    vi.unstubAllGlobals();
    vi.stubGlobal('speechSynthesis', undefined);
    const narrator = TestBed.inject(Narrator);

    narrator.speak('Hello.');

    expect(narrator.supported).toBe(false);
    expect(narrator.speaking()).toBe(false);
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

  it('returns nothing for empty text', () => {
    expect(splitIntoChunks('   ')).toEqual([]);
  });
});

describe('pickVoice', () => {
  const voice = (name: string, lang: string, isDefault = false) =>
    ({ name, lang, default: isDefault }) as SpeechSynthesisVoice;

  it('prefers a natural English voice', () => {
    const voices = [
      voice('Monica', 'es-ES', true),
      voice('Alex', 'en-US'),
      voice('Aria Natural', 'en-US'),
    ];

    expect(pickVoice(voices)?.name).toBe('Aria Natural');
  });

  it('returns null without English voices', () => {
    expect(pickVoice([voice('Monica', 'es-ES')])).toBeNull();
  });
});
