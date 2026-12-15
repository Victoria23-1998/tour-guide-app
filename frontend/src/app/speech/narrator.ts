import { HttpClient } from '@angular/common/http';
import { DestroyRef, Injectable, InjectionToken, inject, signal } from '@angular/core';
import { Subscription, timeout } from 'rxjs';

/** Longest piece spoken at once: Chrome stops long utterances after about 15 seconds. */
const MAX_CHUNK_LENGTH = 200;

/** The one `<audio>` element that plays AI voices. A token so tests can use a fake (jsdom can't play). */
export const AUDIO_PLAYER = new InjectionToken<HTMLAudioElement | null>('AUDIO_PLAYER', {
  factory: () => (typeof Audio !== 'undefined' ? new Audio() : null),
});

/**
 * The phone stops waiting for the AI voice after this and uses its own voice. The server keeps
 * recording, so the next Listen gets it from the cache.
 */
export const AUDIO_WAIT_MS = 60_000;

/** A short silent WAV, played inside a tap so iPhone Safari lets the same element play later. */
const SILENT_WAV = silentWav();

/**
 * Reads stories aloud: with the AI voice made on the server when there is one, otherwise with the
 * browser's text-to-speech (Web Speech API).
 */
@Injectable({ providedIn: 'root' })
export class Narrator {
  private readonly http = inject(HttpClient);
  private readonly player = inject(AUDIO_PLAYER);

  /** Kept from the start, so stop() on destroy still works if the global goes away (as in tests). */
  private readonly synthesis =
    typeof speechSynthesis !== 'undefined' && typeof SpeechSynthesisUtterance !== 'undefined'
      ? { engine: speechSynthesis, Utterance: SpeechSynthesisUtterance }
      : null;

  /**
   * The phone can speak. Required even for the AI voice: it is the fallback, and without it a tour
   * would rush through every place in silence.
   */
  readonly supported = this.synthesis !== null;
  /** True from the moment a story starts (also while its audio downloads) until it ends or stops. */
  readonly speaking = signal(false);
  /** Waiting for the AI voice: the first time a story is heard, the server needs about 10 seconds. */
  readonly preparing = signal(false);

  /** Increases on every speak/stop, so callbacks from an older story don't change `speaking`. */
  private session = 0;
  private download: Subscription | null = null;
  private audioUrl: string | null = null;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.stop());
  }

  /**
   * Reads a story aloud. With `audioUrl` it plays the AI voice; without it, or if the audio fails
   * (quota, network, a blocked autoplay), the phone's voice reads `text` in `language` ("es", "en"…).
   */
  speak(text: string, language = 'en', audioUrl: string | null = null): void {
    this.stop();
    const session = ++this.session;
    const player = this.player;
    if (!audioUrl || !player) {
      this.speakWithPhone(text, language, session);
      return;
    }

    const isCurrent = () => session === this.session;
    let fellBack = false;
    // Once only: a file the browser can't play both rejects play() and fires `error`.
    const usePhoneVoice = () => {
      if (isCurrent() && !fellBack) {
        fellBack = true;
        this.releaseAudio();
        this.preparing.set(false);
        this.speakWithPhone(text, language, session);
      }
    };
    this.speaking.set(true);
    this.preparing.set(true);
    // Downloaded first (not `player.src = url`), so a failure is known before anything plays.
    this.download = this.http
      .get(audioUrl, { responseType: 'blob' })
      .pipe(timeout(AUDIO_WAIT_MS))
      .subscribe({
        next: (blob) => {
          if (!isCurrent()) {
            return;
          }
          this.preparing.set(false);
          this.audioUrl = URL.createObjectURL(blob);
          player.onended = () => {
            if (isCurrent()) {
              this.releaseAudio();
              this.speaking.set(false);
            }
          };
          player.onerror = usePhoneVoice;
          player.src = this.audioUrl;
          player.play().catch(usePhoneVoice);
        },
        error: usePhoneVoice,
      });
  }

  private speakWithPhone(text: string, language: string, session: number): void {
    const chunks = splitIntoChunks(text);
    if (!this.synthesis || chunks.length === 0) {
      this.speaking.set(false);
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
    this.session++;
    this.download?.unsubscribe();
    this.download = null;
    this.player?.pause();
    this.releaseAudio();
    this.synthesis?.engine.cancel();
    this.speaking.set(false);
    this.preparing.set(false);
  }

  private releaseAudio(): void {
    if (this.audioUrl) {
      this.player?.pause();
      URL.revokeObjectURL(this.audioUrl);
      this.audioUrl = null;
    }
  }

  /**
   * Call from a tap. iPhone Safari only lets a page play audio or speak later (e.g. when tour mode
   * opens a place) if it was started once inside a user gesture.
   */
  unlock(): void {
    if (this.player && !this.speaking()) {
      this.player.src = SILENT_WAV;
      this.player.play().catch(() => {});
    }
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

/**
 * 0.1 s of silence as a WAV data URI (8 kHz, 8-bit). It has real samples: Safari may not count an
 * empty file as played.
 */
function silentWav(): string {
  const samples = 800;
  const bytes = new Uint8Array(44 + samples).fill(128, 44); // 128 is silence in 8-bit WAV
  const view = new DataView(bytes.buffer);
  const write = (offset: number, text: string) =>
    [...text].forEach((char, i) => view.setUint8(offset + i, char.charCodeAt(0)));
  write(0, 'RIFF');
  view.setUint32(4, 36 + samples, true);
  write(8, 'WAVEfmt ');
  view.setUint32(16, 16, true); // size of the "fmt " chunk
  view.setUint16(20, 1, true); // PCM
  view.setUint16(22, 1, true); // mono
  view.setUint32(24, 8000, true); // sample rate
  view.setUint32(28, 8000, true); // bytes per second
  view.setUint16(32, 1, true); // block align
  view.setUint16(34, 8, true); // bits per sample
  write(36, 'data');
  view.setUint32(40, samples, true);
  return `data:audio/wav;base64,${btoa(String.fromCharCode(...bytes))}`;
}
