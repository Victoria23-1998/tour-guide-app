import { DestroyRef, Injectable, inject, signal } from '@angular/core';

/** Longest piece spoken at once: Chrome stops long utterances after about 15 seconds. */
const MAX_CHUNK_LENGTH = 200;

/** Reads text aloud with the browser's text-to-speech (Web Speech API). */
@Injectable({ providedIn: 'root' })
export class Narrator {
  /** Kept from the start, so stop() on destroy still works if the global goes away (as in tests). */
  private readonly synthesis =
    typeof speechSynthesis !== 'undefined' && typeof SpeechSynthesisUtterance !== 'undefined'
      ? { engine: speechSynthesis, Utterance: SpeechSynthesisUtterance }
      : null;

  readonly supported = this.synthesis !== null;
  readonly speaking = signal(false);

  /** Increases on every speak/stop, so callbacks from an older story don't change `speaking`. */
  private session = 0;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.stop());
  }

  /** `language` is the language of the text ("es", "en"…), so a matching voice reads it. */
  speak(text: string, language = 'en'): void {
    if (!this.synthesis) {
      return;
    }
    this.stop();
    const session = ++this.session;
    const chunks = splitIntoChunks(text);
    if (chunks.length === 0) {
      return;
    }

    const { engine, Utterance } = this.synthesis;
    const voice = pickVoice(engine.getVoices(), language);
    const finish = () => {
      if (session === this.session) {
        this.speaking.set(false);
      }
    };
    // A failed piece cancels the rest, so the audio and the Stop button stay in step.
    const fail = () => {
      if (session === this.session) {
        engine.cancel();
        this.speaking.set(false);
      }
    };
    this.speaking.set(true);
    chunks.forEach((chunk, index) => {
      const utterance = new Utterance(chunk);
      // Without a matching voice (or before the browser has loaded its voices), the language still
      // lets the browser choose a voice that can read the text.
      // Android writes "es_US"; utterance.lang must be a standard tag ("es-US").
      utterance.lang = voice?.lang.replace('_', '-') ?? language;
      if (voice) {
        utterance.voice = voice;
      }
      if (index === chunks.length - 1) {
        utterance.onend = finish;
      }
      utterance.onerror = fail;
      engine.speak(utterance);
    });
  }

  stop(): void {
    if (!this.synthesis) {
      return;
    }
    this.session++;
    this.synthesis.engine.cancel();
    this.speaking.set(false);
  }

  /**
   * Call from a tap. iPhone Safari only lets a page speak later (e.g. when tour mode opens a place)
   * if speech was started once inside a user gesture.
   */
  unlock(): void {
    if (this.synthesis && !this.speaking()) {
      // A silent space: Safari may not count an empty utterance as speech.
      const silent = new this.synthesis.Utterance(' ');
      silent.volume = 0;
      this.synthesis.engine.speak(silent);
    }
  }
}

/** Splits text into sentences, joined into pieces of at most MAX_CHUNK_LENGTH characters. */
export function splitIntoChunks(text: string, maxLength = MAX_CHUNK_LENGTH): string[] {
  // Split only where punctuation is followed by a space, so "1.5 km" stays one number.
  const sentences = text
    .replace(/\s+/g, ' ')
    .trim()
    .split(/(?<=[.!?]["'”’)]*) /);
  const chunks: string[] = [];
  let current = '';
  for (const sentence of sentences.map((s) => s.trim()).filter(Boolean)) {
    for (const piece of splitLong(sentence, maxLength)) {
      if (current && current.length + 1 + piece.length > maxLength) {
        chunks.push(current);
        current = piece;
      } else {
        current = current ? `${current} ${piece}` : piece;
      }
    }
  }
  if (current) {
    chunks.push(current);
  }
  return chunks;
}

/** A sentence longer than maxLength is cut at the last space before the limit. */
function splitLong(sentence: string, maxLength: number): string[] {
  const pieces: string[] = [];
  let rest = sentence;
  while (rest.length > maxLength) {
    const cut = rest.lastIndexOf(' ', maxLength);
    const at = cut > 0 ? cut : maxLength;
    pieces.push(rest.slice(0, at).trim());
    rest = rest.slice(at).trim();
  }
  if (rest) {
    pieces.push(rest);
  }
  return pieces;
}

/**
 * Picks a voice for `language` ("es" matches "es-ES", "es-MX" and Android's "es_US"), preferring the
 * best quality the phone has (a downloaded premium or enhanced voice), then Google's voices, then the
 * device's default.
 */
export function pickVoice(
  voices: SpeechSynthesisVoice[],
  language: string,
): SpeechSynthesisVoice | null {
  const wanted = language.toLowerCase();
  const matching = voices.filter((voice) => {
    const lang = voice.lang.toLowerCase().replace('_', '-');
    return lang === wanted || lang.startsWith(`${wanted}-`);
  });
  // Best first. Safari often gives the basic and the premium voice the same name ("Mónica"): the quality is
  // only in voiceURI ("com.apple.voice.premium.es-ES.Monica"), so both are checked.
  const quality = (voice: SpeechSynthesisVoice) => `${voice.name} ${voice.voiceURI ?? ''}`;
  const ranks = [/premium/i, /enhanced|mejorada/i, /natural|neural/i, /google/i];
  for (const rank of ranks) {
    const found = matching.find((voice) => rank.test(quality(voice)));
    if (found) {
      return found;
    }
  }
  return matching.find((voice) => voice.default) ?? matching[0] ?? null;
}
