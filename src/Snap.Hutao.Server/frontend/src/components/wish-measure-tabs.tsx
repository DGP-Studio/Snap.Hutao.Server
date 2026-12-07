'use client';

import { ChartNoAxesColumn, ChartPie } from 'lucide-react';
import { useCallback, useEffect, useLayoutEffect, useRef } from 'react';

export type WishMeasure = 'statistics' | 'proportion';

export function WishMeasureTabs({ value, onChange, labels }: {
  value: WishMeasure;
  onChange: (value: WishMeasure) => void;
  labels: { statistics: string; proportion: string; ariaLabel: string };
}) {
  const rootRef = useRef<HTMLDivElement>(null);
  const indicatorRef = useRef<HTMLSpanElement>(null);
  const surfaceRef = useRef<HTMLSpanElement>(null);
  const currentValueRef = useRef(value);
  const positionedValueRef = useRef<WishMeasure | null>(null);
  const movementRef = useRef<Animation | null>(null);
  const deformationRef = useRef<Animation | null>(null);
  const frameRef = useRef(0);

  const positionIndicator = useCallback((selected: WishMeasure, animate: boolean) => {
    const root = rootRef.current;
    const indicator = indicatorRef.current;
    const surface = surfaceRef.current;
    if (!root || !indicator || !surface) return;

    const target = Array.from(root.querySelectorAll<HTMLElement>('[data-segment]'))
      .find((element) => element.dataset.segment === selected);
    if (!target || !target.offsetWidth) return;

    const rootBox = root.getBoundingClientRect();
    const targetBox = target.getBoundingClientRect();
    const rootStyle = getComputedStyle(root);
    const x = targetBox.left - rootBox.left - Number.parseFloat(rootStyle.borderLeftWidth);
    const y = targetBox.top - rootBox.top - Number.parseFloat(rootStyle.borderTopWidth);
    const shouldAnimate = animate && positionedValueRef.current !== null && positionedValueRef.current !== selected;
    const fromTransform = getComputedStyle(indicator).transform;
    const fromWidth = getComputedStyle(indicator).width;
    const fromHeight = getComputedStyle(indicator).height;
    const fromDeformation = getComputedStyle(surface).transform;

    movementRef.current?.cancel();
    deformationRef.current?.cancel();

    const transform = `translate3d(${x}px, ${y}px, 0)`;
    const width = `${targetBox.width}px`;
    const height = `${targetBox.height}px`;
    indicator.style.transform = transform;
    indicator.style.width = width;
    indicator.style.height = height;
    indicator.style.opacity = target.matches(':disabled') ? '0.5' : '1';
    indicator.style.visibility = 'visible';

    if (shouldAnimate && !window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
      movementRef.current = indicator.animate([
        { transform: fromTransform, width: fromWidth, height: fromHeight },
        { transform, width, height },
      ], { duration: 420, easing: 'cubic-bezier(0.22, 0.75, 0.25, 1)' });
      deformationRef.current = surface.animate([
        { transform: fromDeformation, offset: 0 },
        { transform: 'scale(1.08, 0.72)', offset: 0.24 },
        { transform: 'scale(1.04, 0.88)', offset: 0.58 },
        { transform: 'scale(0.99, 1.025)', offset: 0.82 },
        { transform: 'scale(1, 1)', offset: 1 },
      ], { duration: 420, easing: 'ease-in-out' });
    }

    positionedValueRef.current = selected;
  }, []);

  useLayoutEffect(() => {
    currentValueRef.current = value;
    positionIndicator(value, true);
  }, [positionIndicator, value]);

  useEffect(() => {
    const root = rootRef.current;
    if (!root) return;

    const schedulePosition = () => {
      cancelAnimationFrame(frameRef.current);
      frameRef.current = requestAnimationFrame(() => positionIndicator(currentValueRef.current, false));
    };
    const resizeObserver = new ResizeObserver(schedulePosition);
    resizeObserver.observe(root);
    root.querySelectorAll<HTMLElement>('[data-segment]').forEach((element) => resizeObserver.observe(element));
    schedulePosition();

    return () => {
      cancelAnimationFrame(frameRef.current);
      movementRef.current?.cancel();
      deformationRef.current?.cancel();
      resizeObserver.disconnect();
    };
  }, [positionIndicator]);

  return <div ref={rootRef} className="wish-measure-tabs" role="group" aria-label={labels.ariaLabel}>
    <span ref={indicatorRef} className="wish-measure-indicator" aria-hidden="true">
      <span ref={surfaceRef} className="wish-measure-surface" />
    </span>
    <button type="button" data-segment="statistics" aria-pressed={value === 'statistics'} onClick={() => onChange('statistics')}>
      <ChartNoAxesColumn />{labels.statistics}
    </button>
    <button type="button" data-segment="proportion" aria-pressed={value === 'proportion'} onClick={() => onChange('proportion')}>
      <ChartPie />{labels.proportion}
    </button>
  </div>;
}
