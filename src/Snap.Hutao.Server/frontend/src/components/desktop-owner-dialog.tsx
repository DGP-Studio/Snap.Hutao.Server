'use client';

import { ChevronRight } from 'lucide-react';
import { useTranslations } from 'next-intl';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { errorKey, portalJson, web } from '@/lib/portal';
import { ActionProgress, PortalErrorNotice } from './portal-feedback';

type Developer = { id: number; userName: string };
type Matches = { items: Developer[]; total: number };

export function DesktopOwnerDialog({ app, ownerRevision, close, finish, restoreFocus }: {
  app: { name: string; clientId: string };
  ownerRevision: string;
  close: () => void;
  finish: (conflict?: string) => void;
  restoreFocus: () => void;
}) {
  const t = useTranslations('desktopApps');
  const common = useTranslations('common');
  const users = useTranslations('users');
  const [query, setQuery] = useState('');
  const [matches, setMatches] = useState<Matches>();
  const [selected, setSelected] = useState<Developer>();
  const [error, setError] = useState<string>();
  const [searching, setSearching] = useState(false);
  const [saving, setSaving] = useState(false);
  const active = useRef<AbortController>(null);
  const confirm = useRef<HTMLHeadingElement>(null);
  const input = useRef<HTMLInputElement>(null);

  useEffect(() => () => active.current?.abort(), []);
  useEffect(() => {
    if (selected) confirm.current?.focus();
    else input.current?.focus();
  }, [selected]);

  async function search(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const value = query.trim();
    if (!value || searching) return;
    const controller = new AbortController();
    active.current = controller;
    setSearching(true);
    setError(undefined);
    setMatches(undefined);
    try {
      const filter = /^\d+$/.test(value) ? { userId: Number(value) } : { email: value };
      const result = await portalJson<Matches>(web + '/maintenance/users/search', 'POST',
        { ...filter, developer: true, page: 1 }, controller.signal);
      if (!controller.signal.aborted) setMatches(result);
    } catch (failure) {
      if (!controller.signal.aborted) setError(errorKey(failure));
    } finally {
      if (!controller.signal.aborted) setSearching(false);
    }
  }

  async function assign() {
    if (!selected || saving) return;
    setSaving(true);
    setError(undefined);
    try {
      await portalJson(web + '/maintenance/desktop-applications/' + app.clientId + '/owner', 'PUT',
        { UserId: selected.id, UserName: selected.userName, OwnerRevision: ownerRevision });
      finish();
    } catch (failure) {
      const code = errorKey(failure);
      if (code === 'desktopOwnerConflict' || code === 'notFound') finish(code);
      else {
        setError(code);
        setSaving(false);
      }
    }
  }

  return <Dialog open onOpenChange={(open) => { if (!open && !saving) close(); }}>
    <DialogContent showCloseButton={!saving} onCloseAutoFocus={(event) => { event.preventDefault(); restoreFocus(); }}>
      <DialogHeader className="min-w-0">
        <DialogTitle ref={confirm} tabIndex={-1} className="break-words px-6 sm:pl-0">{t(selected ? 'confirmOwner' : 'assignOwner')}</DialogTitle>
        <DialogDescription className="break-all">
          <span className="block font-medium text-foreground">{app.name}</span>
          Client ID <code className="block text-xs sm:inline">{app.clientId}</code>
        </DialogDescription>
      </DialogHeader>
      {!selected ? <>
        <form onSubmit={search} className="min-w-0 space-y-2">
          <Label htmlFor="desktop-owner">{t('findDeveloper')}</Label>
          <div className="flex gap-2">
            <Input ref={input} id="desktop-owner" autoComplete="off" maxLength={256} required disabled={searching}
              value={query} onChange={(event) => { setQuery(event.target.value); setMatches(undefined); setError(undefined); }} />
            <Button type="submit" disabled={!query.trim() || searching}>{searching && <ActionProgress />}{users('search')}</Button>
          </div>
        </form>
        {matches && <div className="min-w-0 space-y-2">
          {matches.items.length === 0 && <p role="status" className="text-sm text-muted-foreground">{t('noDevelopers')}</p>}
          {matches.total > matches.items.length && <p role="status" className="text-sm text-muted-foreground">{t('refineSearch')}</p>}
          <ul className="max-h-64 space-y-1 overflow-y-auto">
            {matches.items.map((person) => <li key={person.id}>
              <Button variant="outline" className="h-auto w-full justify-between whitespace-normal py-2 text-left" onClick={() => setSelected(person)}>
                <span className="break-all">{person.userName} <span className="text-muted-foreground">#{person.id}</span></span>
                <ChevronRight aria-hidden="true" />
              </Button>
            </li>)}
          </ul>
        </div>}
      </> : <div className="min-w-0 space-y-3 text-sm">
        <p className="break-all rounded-md bg-muted p-3 font-medium">{selected.userName} · {users('id')} {selected.id}</p>
        <p>{t('ownerConsequences')}</p>
      </div>}
      <PortalErrorNotice code={error} persistent toast={false} />
      <DialogFooter>
        <Button variant="outline" disabled={saving} onClick={close}>{common('cancel')}</Button>
        {selected && <>
          <Button variant="outline" disabled={saving} onClick={() => { setSelected(undefined); setError(undefined); }}>{t('chooseAnother')}</Button>
          <Button disabled={saving} onClick={() => void assign()}>{saving && <ActionProgress />}{t('assignOwner')}</Button>
        </>}
      </DialogFooter>
    </DialogContent>
  </Dialog>;
}
