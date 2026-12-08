import { Sparkles, X } from 'lucide-react';
import { useFormatter, useTranslations } from 'next-intl';
import { Popover } from 'radix-ui';
import { useId } from 'react';
import type { CapturingRadianceEstimate } from '@/lib/capturing-radiance';

export function CapturingRadianceBadge({ estimate }: { estimate: CapturingRadianceEstimate }) {
  const t = useTranslations('wish.radiance');
  const format = useFormatter();
  const heading = useId();
  const { availability, counter, guaranteed, nextFiveStarFeaturedPercent } = estimate;
  const hasEstimate = counter !== undefined || guaranteed !== undefined || nextFiveStarFeaturedPercent !== undefined;
  const note = hasEstimate ? 'estimateNote'
    : availability === 'IncompleteHistory' ? 'incompleteWithoutEstimate'
      : availability === 'UnknownClassification' ? 'unclassified'
        : availability === 'NoCharacterHistory' ? 'empty'
          : availability === 'MetadataUnavailable' ? 'metadataUnavailable' : 'unavailable';
  return <Popover.Root>
    <Popover.Trigger asChild>
      <button type="button" className="wish-radiance-badge">
        <Sparkles aria-hidden="true" />
        <span>{t('title')}</span>
        {counter === undefined
          ? <><span aria-hidden="true">·</span><span>{t('pending')}</span></>
          : <strong>{t('counterCompact', { count: counter })}</strong>}
      </button>
    </Popover.Trigger>
    <Popover.Portal>
      <Popover.Content className="wish-radiance-popover" side="bottom" align="end" sideOffset={8} collisionPadding={12} aria-labelledby={heading}>
        <div className="wish-radiance-popover-head">
          <h3 id={heading}>{t('title')}</h3>
          <Popover.Close asChild>
            <button type="button" className="wish-radiance-close" aria-label={t('close')}><X aria-hidden="true" /></button>
          </Popover.Close>
        </div>
        {hasEstimate && <dl>
          <div><dt>{t('counter')}</dt><dd>{counter === undefined ? t('unknown') : t('counterValue', { count: counter })}</dd></div>
          <div><dt>{t('guarantee')}</dt><dd>{guaranteed === undefined ? t('unknown') : t(guaranteed ? 'guaranteed' : 'smallPity')}</dd></div>
          <div>
            <dt>
              <span className="wish-radiance-odds-label" aria-hidden="true">{t('nextFiveStar')}</span>
              <span className="sr-only">{t('nextFiveStarMeaning')}</span>
            </dt>
            <dd>{nextFiveStarFeaturedPercent === undefined
              ? t('unknown') : format.number(nextFiveStarFeaturedPercent / 100, { style: 'percent' })}</dd>
          </div>
        </dl>}
        <p>{t(note)}</p>
      </Popover.Content>
    </Popover.Portal>
  </Popover.Root>;
}
