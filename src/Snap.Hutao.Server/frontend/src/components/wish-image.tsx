'use client';

import Image from 'next/image';
import { useState } from 'react';

export function WishImage({ src, banner = false, eager = false }: { src: string; banner?: boolean; eager?: boolean }) {
  const [failed, setFailed] = useState(false);
  if (failed) return null;
  return <Image src={src} alt="" width={banner ? 960 : 48} height={banner ? 320 : 48}
    className={banner ? 'wish-banner' : 'wish-icon-image'} loading={eager ? 'eager' : 'lazy'} referrerPolicy="no-referrer"
    unoptimized onError={() => setFailed(true)} />;
}
