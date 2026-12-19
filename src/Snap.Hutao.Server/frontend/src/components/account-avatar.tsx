'use client';

import { UserRound } from 'lucide-react';
import Image from 'next/image';
import { useEffect, useState } from 'react';

export function AccountAvatar({ email }: { email: string }) {
  const [gravatar, setGravatar] = useState<string>();
  const [failed, setFailed] = useState(false);
  const normalizedEmail = email.trim().toLowerCase();
  const qqId = /^([1-9]\d{4,10})@qq\.com$/.exec(normalizedEmail)?.[1];
  const src = qqId ? `https://q1.qlogo.cn/g?b=qq&nk=${qqId}&s=640` : gravatar;

  useEffect(() => {
    if (qqId) return;
    let current = true;
    void Promise.resolve()
      .then(() => crypto.subtle.digest('SHA-256', new TextEncoder().encode(normalizedEmail)))
      .then((digest) => {
        if (!current) return;
        const hash = Array.from(new Uint8Array(digest), (byte) => byte.toString(16).padStart(2, '0')).join('');
        setGravatar(`https://www.gravatar.com/avatar/${hash}?d=identicon&s=128`);
      }).catch(() => { if (current) setFailed(true); });

    return () => { current = false; };
  }, [normalizedEmail, qqId]);

  return <div className="account-avatar" aria-hidden="true">
    {src && !failed ? <Image src={src} alt="" width={128} height={128} unoptimized onError={() => setFailed(true)} /> : <UserRound size={18} />}
  </div>;
}
