/** A story returned by `GET /api/places/{pageId}/story`. */
export interface PlaceStory {
  pageId: number;
  title: string;
  /** About 150 words, written to be read aloud. */
  text: string;
  /**
   * The language of `text` ("es", "en"…). Usually Spanish; English when the AI was not available and the
   * place only has an English article, so the backend sent the Wikipedia text instead.
   */
  language: string;
  wikipediaUrl: string;
  /**
   * The story read aloud by an AI voice (WAV), made on the server. Null for the Wikipedia fallback text,
   * which the phone reads with its own voice.
   */
  audioUrl: string | null;
}
