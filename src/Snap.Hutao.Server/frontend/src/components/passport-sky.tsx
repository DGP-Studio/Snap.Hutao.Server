'use client';

import type { PointerEvent } from 'react';

export function PassportSky() {
  return <div className="passport-sky" aria-hidden="true">
    <svg viewBox="0 0 500 264" fill="none">
      <defs>
        <path id="sky-star" d="M0-12Q1-1 10 0Q1 1 0 12Q-1 1-10 0Q-1-1 0-12" />
      </defs>
      <g fill="var(--sky-stars)">
        <use href="#sky-star" transform="translate(62 73) scale(.65)" />
        <use href="#sky-star" transform="translate(136 39)" />
        <use href="#sky-star" transform="translate(337 29) scale(.75)" />
        <use href="#sky-star" transform="translate(380 115) scale(.6)" />
        <circle cx="118" cy="95" r="2.5" />
        <circle cx="358" cy="70" r="2" />
        <circle cx="460" cy="79" r="3" />
      </g>
      <path stroke="currentColor" opacity=".48" strokeWidth="1.6" strokeDasharray="3 6" strokeLinecap="round"
        d="M-12 91C37 98 102 177 133 144C165 110 96 104 114 151C138 212 358 146 413 52" />
      <g fill="var(--sky-gold)">
        <use href="#sky-star" transform="translate(420 42) scale(1.65)" />
        <use href="#sky-star" transform="translate(398 29) scale(.62)" />
        <use href="#sky-star" transform="translate(75 117)" />
        <circle cx="164" cy="70" r="3" />
      </g>
      <path fill="var(--sky-cloud)" opacity=".55"
        d="M0 138Q41 130 58 165Q92 152 113 182Q135 175 151 193Q253 174 350 181Q369 142 404 151Q412 106 466 115Q480 89 500 90V264H0Z" />
      <path fill="var(--sky-cloud)" opacity=".85"
        d="M0 171Q36 165 50 193Q95 184 111 226Q175 179 238 217Q293 192 331 208Q367 168 410 187Q420 161 451 167Q465 131 500 139V264H0Z" />
    </svg>
    <PassportMascot />
    <svg viewBox="0 0 500 264" fill="var(--sky-cloud)">
      <path d="M0 217Q28 197 66 227Q101 221 118 248Q139 221 168 225Q187 201 218 214Q244 188 279 209Q315 196 335 225Q369 217 388 242Q400 210 430 215Q449 181 500 191V264H0Z" />
    </svg>
  </div>;
}

function handleMascotPointer(event: PointerEvent<SVGPathElement>) {
  const mascot = event.currentTarget.ownerSVGElement;
  if (event.pointerType !== 'mouse' || !mascot) return;

  const animations = mascot.getAnimations({ subtree: true });
  const loop = animations.filter(animation => animation instanceof CSSAnimation);
  if (!loop.length) return;

  if (event.type !== 'pointerenter') {
    for (const animation of loop) animation.play();
    return;
  }

  // A quick re-entry can finish the current retreat without starting a second one.
  const retreating = animations.length > loop.length;
  const parts = retreating ? [] : mascot.querySelectorAll(
    '.mascot-kirara, .mascot-accents, .mascot-paw, .mascot-tail-tuck, .mascot-tail, .passport-ghost, .ghost-surprise',
  );
  const poses = Array.from(parts, part => {
    const { transform, visibility } = getComputedStyle(part);
    return { part, transform, visibility };
  });
  const gripping = mascot.querySelector('.mascot-grip');
  const onRim = gripping && getComputedStyle(gripping).visibility === 'visible';
  // Park the loop on its empty-box frame until the mouse leaves.
  for (const animation of loop) {
    animation.pause();
    animation.currentTime = 0;
  }

  // Interpolate to the paused CSS pose, even if the mouse entered mid-peek.
  for (const { part, transform, visibility } of poses) {
    if (visibility === 'hidden') continue;
    const body = part.classList.contains('mascot-kirara');
    const frames: Keyframe[] = [{ offset: 0, transform, visibility }];
    if (onRim && part.classList.contains('mascot-paw')) {
      // Lift the paws over the edge before the rear layer takes over.
      frames.push({ offset: 0.35, transform: 'translateY(-4px)', visibility: part.parentElement === gripping ? 'hidden' : 'visible' });
    }
    part.animate(frames, {
      delay: body ? 75 : 0,
      duration: body ? 320 : 150,
      easing: 'ease-in-out',
      fill: 'backwards',
    });
  }
}

function PassportMascot() {
  return <svg className="passport-mascot" viewBox="0 0 180 180" fill="none">
    <defs>
      {/* All the cutouts use the original icon's 180 × 180 coordinates. */}
      <image id="passport-artwork" href="/kirara.png" width="180" height="180" />
      <clipPath id="passport-opening">
        <path d="M0 0H180V78L126 105V112H28V102L0 78Z" />
      </clipPath>
      <clipPath id="passport-kirara">
        <path d="M0 0H180V58H130L129 73Q131 74.8 134.5 75Q136.6 75 135.3 78
          Q134 80.8 130.4 81.8L131.8 83Q132.8 84 129.6 86.3Q126.5 88.9 121.4 88
          L119.6 93.3Q122.8 96.3 126 94.7Q127.6 93.7 127.6 96.1Q127.6 102.6 121 103.4
          L122.4 105L93 108Q91 98 84 100.5Q80 101 78 108.5L59 108
          Q54 96 45.5 105.5L35 103.4L28 94V76L37 58L38 41H0Z" />
      </clipPath>
      <clipPath id="passport-accents">
        <path d="M12 46H32L36 57L27 75H12ZM10 82H26V101H10Z" />
      </clipPath>
      <clipPath id="passport-left-paw">
        <path d="M45.4 105.8C45 100.2 53.6 98.4 57.8 106.8L56.6 107.2Q55.8 110.4 52.7 109.3
          Q50.9 110 49.8 109Q48.6 109 47.8 108.6Q45.7 108.4 45.4 105.8Z" />
      </clipPath>
      <clipPath id="passport-right-paw">
        <path d="M78.5 108.4C79 103 83 98.9 88.5 100.6Q92 101.8 93 106.8L90.5 108.3
          Q89.3 111.3 86.9 110.6Q85.6 111.7 84.2 110.9Q82.6 111.7 81.2 110.5Q78.5 110.8 78.5 108.4Z" />
      </clipPath>
      <clipPath id="passport-carton">
        <path d="M12 100H28.3V102.2C58 109.3 85 110.3 126.4 105.2Q128 104.3 128.7 106.4L131.8 114.6
          Q132.5 116.4 130.3 116.7L125.8 117L125.8 124H140V180H12Z" />
      </clipPath>
      <linearGradient id="passport-cardboard">
        <stop stopColor="#fcd9ad" />
        <stop offset="1" stopColor="#f8c794" />
      </linearGradient>
      <linearGradient id="passport-interior" x2="0" y2="1">
        <stop stopColor="#a06446" />
        <stop offset="1" stopColor="#462323" />
      </linearGradient>
      <clipPath id="passport-tail">
        <path d="M130 110.8Q133.5 109.8 135.5 107
          C137.8 103.5 137.3 97.6 133.4 97.7C126.3 98.2 125.5 91.8 130.2 88.6
          C135.8 84.3 147.9 89.2 147.9 102L150 104Q146 121 125 122
          L125 116.8L131.8 116Z" />
      </clipPath>
      <clipPath id="passport-eyes">
        <path d="M46.7 81Q49.2 81.7 51.1 78.7L50.3 76.8Q52 77.5 54.5 76.7Q59.2 75.5 63.9 81.2
          Q65.4 90.1 58.3 90.2Q52.4 90.3 50.8 87.9Z
          M73.6 81Q76 74.6 80.6 73.6L81.4 72.6Q85 73 88.1 74.5L94.4 78.4L95.5 78.7
          L90.2 84.9Q88 88.8 82.2 88.4Q74.7 88.6 73.6 81Z" />
      </clipPath>
      <linearGradient id="passport-lid-shading">
        <stop stopColor="#f5c7b4" />
        <stop offset=".23" stopColor="#fcf0e6" />
        <stop offset=".72" stopColor="#fcf0e6" />
        <stop offset="1" stopColor="#f4bfaa" />
      </linearGradient>
      <linearGradient id="ghost-body" x2=".35" y2="1">
        <stop stopColor="#fff" />
        <stop offset="1" stopColor="#ffe3d8" />
      </linearGradient>
      <linearGradient id="ghost-outline" x2="0" y2="1">
        <stop offset=".55" stopColor="#9e4c34" />
        <stop offset="1" stopColor="#f1b4a8" />
      </linearGradient>
    </defs>
    <path fill="url(#passport-interior)" stroke="#532a1e" strokeWidth="1.6" strokeLinejoin="round"
      d="M28.5 102.8L49 94.6Q83 97.6 114.5 94.7L126.4 105.7L102 115H42Z" />
    <path fill="none" stroke="#613523" strokeWidth="1.2" d="M49 95V106M114.4 95L116 106" />
    <g className="passport-ghost">
      <path fill="url(#ghost-body)" stroke="url(#ghost-outline)" strokeWidth="1.8"
        d="M108 104C125 94 127 80 136 73C146 65 161 72 159.2 86C157.6 99 137 112 108 104Z" />
      <path d="M141 77Q143.6 75.6 145.8 77M152.8 80.3Q155 81.2 155.3 83.1"
        stroke="#dc543a" strokeWidth="1.65" strokeLinecap="round" />
      <path fill="#e6543b" d="M145.7 80Q148.6 80.5 151.2 82.2C148.4 88.5 143.4 87.1 145.7 80Z" />
      <path fill="#ff8364" d="M145.2 82.6Q148 82.4 149.8 84.5Q145 89.4 145.2 82.6Z" />
      <g className="ghost-surprise" fill="#ffe189" stroke="#9e4c34" strokeWidth="1.55" strokeLinejoin="round">
        <path d="M154 73.3L156.1 67.7L159.5 69.4L156 74.6Z" />
        <path d="M157.8 76.1L163 72.4L165 75.6L159 78Z" />
      </g>
    </g>
    <g className="mascot-tail-tuck">
      <g className="mascot-tail">
        <path fill="#473139" stroke="#301d20" strokeWidth="1.2" d="M120 112L134 111L132 119L121 121Z" />
        <use href="#passport-artwork" clipPath="url(#passport-tail)" />
      </g>
    </g>
    <g clipPath="url(#passport-opening)">
      <g className="mascot-kirara">
        <path d="M42 104Q66 92 100 102L108 114H42Z" fill="#422524" />
        <use href="#passport-artwork" clipPath="url(#passport-kirara)" />
        <Blink />
      </g>
    </g>
    <use className="mascot-accents" href="#passport-artwork" clipPath="url(#passport-accents)" />
    <Paws />
    <g className="mascot-box">
      <use href="#passport-artwork" clipPath="url(#passport-carton)" />
      {/* Restore the edge of the flap normally covered by the paws. */}
      <path fill="url(#passport-cardboard)" d="M36 104C56 108.5 78 109.2 100 107.7V111.8H78L75 110.7H36Z" />
      <path fill="none" stroke="#ffedc5" strokeWidth="1.1" d="M32 104.5Q65 111.8 103 108.7" />
      <path fill="none" stroke="#54281b" strokeWidth="1.65" strokeLinecap="round"
        d="M28.3 102.2C58 109.3 85 110.3 126.4 105.2" />
    </g>
    {/* The paws cross the rim at the top of their arc. */}
    <g className="mascot-grip">
      <Paws />
    </g>
    {/* The hit area stays put when the artwork retreats behind the flap. */}
    <path className="mascot-hover" fill="transparent" pointerEvents="all"
      d="M36 101Q26 91 36 63L38 45Q42 27 62 23L72 15L77 31L93 33L111 17Q123 34 119 58L135 76L124 98L113 105L77 111L46 108Z
        M126 96C126 83 145 83 150 98Q153 115 128 122L128 111Q145 98 126 96Z"
      onPointerEnter={handleMascotPointer} onPointerLeave={handleMascotPointer} onPointerCancel={handleMascotPointer} />
  </svg>;
}

function Paws() {
  return <>
    <use className="mascot-paw" href="#passport-artwork" clipPath="url(#passport-left-paw)" />
    <use className="mascot-paw right-paw" href="#passport-artwork" clipPath="url(#passport-right-paw)" />
  </>;
}

function Blink() {
  return (
    <g clipPath="url(#passport-eyes)" fill="url(#passport-lid-shading)">
      <path className="mascot-eyelid lower-lid" d="M46 89Q55 77.5 65 86L75 84Q83 76 96 85V94H46Z" />
      <g className="mascot-eyelid upper-lid">
        <path d="M46 90Q55 80 65 88L75 86Q83 78 96 87V70H46Z" />
        <path fill="#401e19" d="M49.5 84.4L52 85Q58 79.7 63.2 86Q57.8 82.6 52 87Z
          M75.6 84Q82.8 76.7 89.8 82L92.5 80.8L90 84.3Q83 79.8 75.6 84Z" />
      </g>
      {/* The open lashes in the icon overlap these two locks of hair. */}
      <path className="mascot-eyelid" fill="#f8d8bc" stroke="#99553a" strokeWidth=".9"
        d="M52.2 76C50.1 81 49.7 84 51.3 89L43 83V75ZM89.3 73Q94.2 78 89.9 86L98 82V72Z" />
    </g>
  );
}
