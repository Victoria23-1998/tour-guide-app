import { NearbyPlace } from '../places/nearby-place';
import { pickNextPlace } from './tour';

describe('pickNextPlace', () => {
  const here = { lat: 40.4169, lon: -3.7035 };
  const place = (pageId: number, lat: number, lon: number): NearbyPlace => ({
    pageId,
    title: `Place ${pageId}`,
    lat,
    lon,
    distanceMeters: 0,
  });
  const close = place(1, 40.4171, -3.7035); // about 22 m north
  const closer = place(2, 40.417, -3.7035); // about 11 m north
  const far = place(3, 40.4185, -3.7035); // about 180 m north

  it('picks the closest place within the radius', () => {
    expect(pickNextPlace(here, [close, far, closer], new Set())).toBe(closer);
  });

  it('skips places whose story was already told', () => {
    expect(pickNextPlace(here, [close, closer], new Set([2]))).toBe(close);
  });

  it('returns null when no untold place is close enough', () => {
    expect(pickNextPlace(here, [far], new Set())).toBeNull();
    expect(pickNextPlace(here, [close], new Set([1]))).toBeNull();
  });

  it('returns null without a position', () => {
    expect(pickNextPlace(null, [close], new Set())).toBeNull();
  });
});
