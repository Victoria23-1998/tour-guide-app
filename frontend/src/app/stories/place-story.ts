/** A story returned by `GET /api/places/{pageId}/story`. */
export interface PlaceStory {
  pageId: number;
  title: string;
  /** About 150 words, written to be read aloud. */
  text: string;
  wikipediaUrl: string;
}
