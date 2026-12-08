import assert from 'node:assert/strict';
import { test } from 'node:test';
import { readCapturingRadiance } from '../src/lib/capturing-radiance.ts';

test('keeps distinct estimates for small pity, big pity and a full Radiance counter', () => {
  for (const [Counter, Guaranteed, NextFiveStarFeaturedPercent] of [[0, false, 50], [2, true, 100], [3, false, 100], [3, true, 100]]) {
    assert.deepEqual(readCapturingRadiance({ Availability: 'Available', Counter, Guaranteed, NextFiveStarFeaturedPercent }), {
      availability: 'Available', counter: Counter, guaranteed: Guaranteed, nextFiveStarFeaturedPercent: NextFiveStarFeaturedPercent,
    });
  }
});

test('indicates incomplete history without assuming values the server did not estimate', () => {
  assert.deepEqual(readCapturingRadiance({ Availability: 'IncompleteHistory', Counter: 2, Guaranteed: null }), { availability: 'IncompleteHistory', counter: 2 });
  assert.deepEqual(readCapturingRadiance({ Availability: 'IncompleteHistory', Counter: null }), { availability: 'IncompleteHistory' });
  assert.deepEqual(readCapturingRadiance({ Availability: 'IncompleteHistory', Counter: 1, Guaranteed: false, NextFiveStarFeaturedPercent: 50 }), {
    availability: 'IncompleteHistory', counter: 1, guaranteed: false, nextFiveStarFeaturedPercent: 50,
  });
});

test('never shows numeric results for absent, unclassified or empty archives', () => {
  for (const value of [undefined, null, [], 'Available', { Availability: 'Future', Counter: 3, Guaranteed: false }]) {
    assert.deepEqual(readCapturingRadiance(value), { availability: 'Unavailable' });
  }
  for (const Availability of ['UnknownClassification', 'NoCharacterHistory', 'MetadataUnavailable']) {
    assert.deepEqual(readCapturingRadiance({ Availability, Counter: 0, Guaranteed: false, NextFiveStarFeaturedPercent: 50 }), { availability: Availability });
  }
});

test('rejects invalid and contradictory odds without converting them to a guess', () => {
  assert.deepEqual(readCapturingRadiance({ Availability: 'Available', Counter: 4, Guaranteed: 'false', NextFiveStarFeaturedPercent: 55 }), { availability: 'Unavailable' });
  for (const [Counter, Guaranteed, NextFiveStarFeaturedPercent] of [[2, true, 50], [3, false, 50], [1, false, 100]]) {
    assert.deepEqual(readCapturingRadiance({ Availability: 'Available', Counter, Guaranteed, NextFiveStarFeaturedPercent }), {
      availability: 'Available', counter: Counter, guaranteed: Guaranteed,
    });
  }
});
