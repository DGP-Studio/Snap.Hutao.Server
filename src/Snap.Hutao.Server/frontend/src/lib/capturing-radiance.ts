export type CapturingRadianceEstimate = {
  availability: 'Available' | 'IncompleteHistory' | 'UnknownClassification' | 'NoCharacterHistory' | 'MetadataUnavailable' | 'Unavailable';
  counter?: 0 | 1 | 2 | 3;
  guaranteed?: boolean;
  nextFiveStarFeaturedPercent?: 50 | 100;
};

// Older servers omit the field. Invalid or unsupported data must not become
// a zero counter, a small guarantee, or a fabricated probability.
export function readCapturingRadiance(value: unknown): CapturingRadianceEstimate {
  if (value === null || typeof value !== 'object') return { availability: 'Unavailable' };
  const { Availability, Counter, Guaranteed, NextFiveStarFeaturedPercent } = value as Record<string, unknown>;
  if (Availability === 'UnknownClassification' || Availability === 'NoCharacterHistory' || Availability === 'MetadataUnavailable') {
    return { availability: Availability };
  }
  if (Availability !== 'Available' && Availability !== 'IncompleteHistory') return { availability: 'Unavailable' };
  const estimate: CapturingRadianceEstimate = { availability: Availability };
  if (Counter === 0 || Counter === 1 || Counter === 2 || Counter === 3) estimate.counter = Counter;
  if (typeof Guaranteed === 'boolean') estimate.guaranteed = Guaranteed;
  const contradictsGuarantee = NextFiveStarFeaturedPercent === 50 && (estimate.guaranteed === true || estimate.counter === 3);
  const contradictsSmallPity = NextFiveStarFeaturedPercent === 100
    && estimate.guaranteed === false && estimate.counter !== undefined && estimate.counter < 3;
  if ((NextFiveStarFeaturedPercent === 50 || NextFiveStarFeaturedPercent === 100) && !contradictsGuarantee && !contradictsSmallPity) {
    estimate.nextFiveStarFeaturedPercent = NextFiveStarFeaturedPercent;
  }
  if (Availability === 'Available' && estimate.counter === undefined && estimate.guaranteed === undefined
      && estimate.nextFiveStarFeaturedPercent === undefined) return { availability: 'Unavailable' };
  return estimate;
}
