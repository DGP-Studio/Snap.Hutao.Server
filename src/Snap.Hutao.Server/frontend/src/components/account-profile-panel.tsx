'use client';

import { BadgeCheck, KeyRound, Mail, ShieldCheck } from 'lucide-react';
import { ProviderIcon, providerLabels, providers, useProviders, type Provider } from './oauth-providers';
import { useLocale, useTranslations } from 'next-intl';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { AlertDialog, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle, AlertDialogTrigger } from '@/components/ui/alert-dialog';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { accountPaths, loginPath, localPath } from '@/i18n/routing';
import { useAccountCode } from '@/lib/account-code';
import { errorKey, portalJson, web } from '@/lib/portal';
import { CodeInput, PasswordInputs, SendCodeButton } from './account-code-field';
import { PageHeading } from './account-frame';
import { DesktopGrantPanel } from './desktop-applications';
import { ActionProgress, PortalErrorNotice, SuccessNotice } from './portal-feedback';

const endpoint = web + '/account/profile';

type Profile = {
  email: string;
  emailVerified: boolean;
  hasPassword: boolean;
  discordLinked: boolean;
  discordAccount?: { bindingId: string; username: string };
  githubLinked: boolean;
  githubAccount?: { bindingId: string; username: string };
};

export function AccountProfilePanel() {
  const t = useTranslations('credentials');
  const common = useTranslations('common');
  const [profile, setProfile] = useState<Profile>();
  const [error, setError] = useState<string>();
  const [attempt, setAttempt] = useState(0);
  const [verified, setVerified] = useState(false);
  const available = useProviders();
  useEffect(() => {
    let current = true;
    void portalJson<Profile>(endpoint).then(
      (data) => {
        if (!current) return;
        setProfile(data);
      },
      (failure) => { if (current) setError(errorKey(failure)); },
    );
    return () => { current = false; };
  }, [attempt]);

  return <>
    <PageHeading title={t('profile')} />
    <PortalErrorNotice code={error} persistent />
    {error && <Button variant="outline" className="self-start" onClick={() => { setError(undefined); setAttempt(attempt + 1); }}>{common('retry')}</Button>}
    {!error && !profile && <p role="status">{common('loading')}</p>}
    {verified && <SuccessNotice>{t('emailVerified')}</SuccessNotice>}
    {profile && <>
      <Card>
        <CardHeader><CardTitle><h2 className="flex items-center gap-2"><ShieldCheck size={19} />{t('security')}</h2></CardTitle></CardHeader>
        <CardContent className="stack">
          <dl className="service-list">
            <div><dt>{t('loginEmail')}</dt><dd className="flex min-w-0 flex-wrap items-center justify-end gap-2">
              <span className="break-all">{profile.email}</span>
              <Badge variant={profile.emailVerified ? 'secondary' : 'outline'}>
                {profile.emailVerified && <BadgeCheck />}{t(profile.emailVerified ? 'verified' : 'unverified')}
              </Badge>
            </dd></div>
            <div><dt>{t('password')}</dt><dd>{t(profile.hasPassword ? 'passwordSet' : 'passwordUnset')}</dd></div>
            {providers.map(provider => (available[provider] || profile[provider === 'github' ? 'githubLinked' : 'discordLinked']) && (
              <BindingRow key={provider} provider={provider} profile={profile} setProfile={setProfile} />
            ))}
          </dl>
          {!profile.emailVerified && <VerifyEmailForm onVerified={() => {
            setProfile((current) => current && { ...current, emailVerified: true });
            setVerified(true);
          }} />}
        </CardContent>
      </Card>
      <div className="profile-forms">
        <EmailChangeForm />
        <PasswordChangeForm hasPassword={profile.hasPassword} />
      </div>
      <DesktopGrantPanel />
    </>}
  </>;
}

function BindingRow({ provider, profile, setProfile }: { provider: Provider; profile: Profile; setProfile: (next: Profile) => void }) {
  const t = useTranslations('credentials');
  const common = useTranslations('common');
  const name = providerLabels[provider];
  const linkedKey = provider === 'github' ? 'githubLinked' : 'discordLinked';
  const linked = profile[linkedKey];
  const account = provider === 'github' ? profile.githubAccount : profile.discordAccount;
  const githubProfileUrl = provider === 'github' && account && /^[A-Za-z0-9_-]{1,39}$/.test(account.username)
    ? `https://github.com/${encodeURIComponent(account.username)}` : undefined;
  const [result, setResult] = useState(() => new URL(window.location.href).searchParams.get(provider));

  useEffect(() => {
    const url = new URL(window.location.href);
    if (url.searchParams.has(provider)) {
      url.searchParams.delete(provider);
      window.history.replaceState(window.history.state, '', url);
    }
  }, [provider]);

  const [error, setError] = useState<string>();
  const [pending, setPending] = useState(false);
  const [unlinkOpen, setUnlinkOpen] = useState(false);
  const busy = useRef(false);
  const linkButton = useRef<HTMLButtonElement>(null);

  async function linkProvider() {
    if (busy.current) return;
    busy.current = true;
    setPending(true);
    setError(undefined);
    setResult(null);
    try {
      const { url } = await portalJson<{ url: string }>(web + '/auth/' + provider + '/bind', 'POST');
      window.location.assign(url);
    } catch (failure) {
      setError(errorKey(failure));
      setPending(false);
      busy.current = false;
    }
  }

  async function unlinkProvider() {
    if (!account || busy.current) return;
    busy.current = true;
    setPending(true);
    setError(undefined);
    setResult(null);
    try {
      const data = await portalJson<Profile>(`${endpoint}/${provider}/${encodeURIComponent(account.bindingId)}`, 'DELETE');
      setProfile(data);
      setUnlinkOpen(false);
      if (data[linkedKey]) setError('conflict');
      else setResult('unlinked');
    } catch (failure) {
      setError(errorKey(failure));
    } finally {
      setPending(false);
      busy.current = false;
    }
  }

  return (
    <div><dt>{name}</dt><dd className="flex min-w-0 flex-wrap items-center justify-end gap-2">
      {githubProfileUrl && account ? (
        <a className="inline-flex items-center gap-2 hover:underline" href={githubProfileUrl} target="_blank" rel="noopener noreferrer"
          aria-label={t('githubProfile', { username: account.username })}>
          <ProviderIcon provider={provider} />
          @{account.username}
        </a>
      ) : provider === 'discord' && account ? (
        <span className="inline-flex min-w-0 items-center gap-2 break-all"><ProviderIcon provider={provider} />@{account.username}</span>
      ) : <span>{t(linked ? 'linked' : 'unlinked')}</span>}
      {linked && account && <>
        <AlertDialog open={unlinkOpen} onOpenChange={(open) => {
          if (pending) return;
          setError(undefined);
          setUnlinkOpen(open);
        }}>
          <AlertDialogTrigger asChild>
            <Button type="button" variant="outline" size="sm" disabled={!profile.hasPassword || pending}>{t('unlinkProvider', { provider: name })}</Button>
          </AlertDialogTrigger>
          <AlertDialogContent onCloseAutoFocus={(event) => {
            if (!linkButton.current) return;
            event.preventDefault();
            linkButton.current.focus();
          }}>
            <AlertDialogHeader>
              <AlertDialogTitle>{t('unlinkProvider', { provider: name })}</AlertDialogTitle>
              <AlertDialogDescription>{t('unlinkConfirm', { provider: name })}</AlertDialogDescription>
            </AlertDialogHeader>
            <PortalErrorNotice code={error} persistent toast={false} />
            <AlertDialogFooter>
              <AlertDialogCancel disabled={pending}>{common('cancel')}</AlertDialogCancel>
              <Button type="button" variant="destructive" disabled={pending} onClick={() => void unlinkProvider()}>
                {pending && <ActionProgress />}{t('unlinkProvider', { provider: name })}
              </Button>
            </AlertDialogFooter>
          </AlertDialogContent>
        </AlertDialog>
        {!profile.hasPassword && <span className="form-help basis-full">{t('unlinkPasswordHelp', { provider: name })}</span>}
      </>}
      {!linked && <Button ref={linkButton} type="button" variant="outline" size="sm" disabled={pending} onClick={() => void linkProvider()}>
        {pending ? <ActionProgress /> : <ProviderIcon provider={provider} />}
        {t('linkProvider', { provider: name })}
      </Button>}
      {result === 'linked' && linked && <SuccessNotice>{t('linkSuccess', { provider: name })}</SuccessNotice>}
      {result === 'unlinked' && !linked && <SuccessNotice>{t('unlinkSuccess', { provider: name })}</SuccessNotice>}
      {result === 'cancelled' && <p role="status" className="form-help">{t('linkCancelled', { provider: name })}</p>}
      {(result === 'failed' || result === 'expired') && <p role="alert" className="persistent-error">
        {t(result === 'expired' ? 'linkExpired' : 'linkFailed', { provider: name })}
      </p>}
      {!unlinkOpen && <PortalErrorNotice code={error} persistent />}
      {result === 'emailRequired' && <PortalErrorNotice code="discordEmailRequired" persistent />}
      {result === 'conflict' && <PortalErrorNotice code="discordConflict" persistent />}
    </dd></div>
  );
}

function VerifyEmailForm({ onVerified }: { onVerified: () => void }) {
  const t = useTranslations('credentials');
  const locale = useLocale();
  const code = useAccountCode(endpoint + '/code');
  const action = useProfileAction('/verify-email', onVerified);

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const proof = code.proof(new FormData(event.currentTarget), 'verify-email-code');
    if (proof) void action.submit(proof);
  }

  return <form method="post" className="stack max-w-md" onSubmit={submit}>
    {code.requestId && <CodeInput key={code.requestId} id="verify-email-code" label={t('verificationCode')} />}
    <div className="flex flex-wrap items-start gap-2">
      <SendCodeButton code={code} send={() => void code.send({ Purpose: 'verifyEmail', Locale: locale })} disabled={action.busy} />
      {code.requestId && <Button disabled={action.busy || code.sending}>{action.busy && <ActionProgress />}{t('verifyEmail')}</Button>}
    </div>
    <PortalErrorNotice code={action.error} persistent />
  </form>;
}

function EmailChangeForm() {
  const t = useTranslations('credentials');
  const locale = useLocale();
  const current = useAccountCode(endpoint + '/code');
  const next = useAccountCode(endpoint + '/code');
  const [email, setEmail] = useState('');
  const newAddress = useRef<HTMLInputElement>(null);
  const action = useProfileAction('/change-email', () => returnToLogin('email'));

  function sendNewCode() {
    if (!newAddress.current?.reportValidity()) return;
    void next.send({ Purpose: 'changeEmailNew', Email: email.trim(), Locale: locale });
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const CurrentEmail = current.proof(form, 'current-email-code');
    const NewEmail = next.proof(form, 'new-email-code');
    if (CurrentEmail && NewEmail) void action.submit({ Email: email.trim(), CurrentEmail, NewEmail });
  }

  return <Card className="min-w-0">
    <CardHeader><CardTitle><h2 className="flex items-center gap-2"><Mail size={19} />{t('changeEmail')}</h2></CardTitle></CardHeader>
    <CardContent className="flex flex-1 flex-col">
      <form method="post" className="stack flex-1" onSubmit={submit} aria-busy={action.busy}>
        <div className="stack rounded-lg border border-border bg-muted/30 p-4">
          <h3 className="text-sm font-semibold">{t('verifyCurrentAddress')}</h3>
          {current.requestId && <CodeInput key={current.requestId} id="current-email-code" label={t('currentEmailCode')} />}
          <SendCodeButton code={current} send={() => void current.send({ Purpose: 'changeEmailCurrent', Locale: locale })} disabled={action.busy} />
        </div>
        <div className="stack rounded-lg border border-border bg-muted/30 p-4">
          <div className="field">
            <Label htmlFor="new-email">{t('newEmail')}</Label>
            <Input id="new-email" ref={newAddress} type="email" maxLength={254} autoComplete="email" required value={email}
              disabled={action.busy || next.sending} onChange={(event) => { setEmail(event.target.value); next.clear(); }} />
          </div>
          {next.requestId && <CodeInput key={next.requestId} id="new-email-code" label={t('newEmailCode')} />}
          <SendCodeButton code={next} send={sendNewCode} disabled={action.busy || !email.trim()} />
        </div>
        <p className="form-help">{t('oldEmailHelp')}</p>
        <PortalErrorNotice code={action.error} persistent />
        <Button className="mt-auto self-start" disabled={action.busy || current.sending || next.sending || !current.requestId || !next.requestId}>
          {action.busy && <ActionProgress />}{t('changeEmail')}
        </Button>
      </form>
    </CardContent>
  </Card>;
}

function PasswordChangeForm({ hasPassword }: { hasPassword: boolean }) {
  const t = useTranslations('credentials');
  const locale = useLocale();
  const code = useAccountCode(endpoint + '/code');
  const action = useProfileAction('/password', () => returnToLogin('password'));
  const title = t(hasPassword ? 'changePassword' : 'setPassword');

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const password = form.get('new-password');
    if (password !== form.get('confirm-password')) {
      action.setError('passwordMismatch');
      return;
    }
    void action.submit({
      Password: password, CurrentPassword: hasPassword ? form.get('current-password') : undefined,
      Verification: hasPassword ? undefined : code.proof(form, 'set-password-code'),
    });
  }

  return <Card className="min-w-0">
    <CardHeader><CardTitle><h2 className="flex items-center gap-2"><KeyRound size={19} />{title}</h2></CardTitle></CardHeader>
    <CardContent className="flex flex-1 flex-col">
      <form method="post" className="stack flex-1" onSubmit={submit} aria-busy={action.busy}>
        {hasPassword ? <div className="field">
          <Label htmlFor="current-password">{t('currentPassword')}</Label>
          <Input id="current-password" name="current-password" type="password" autoComplete="current-password" maxLength={1024} required />
        </div> : <>
          <p className="form-help">{t('setPasswordHelp')}</p>
          <SendCodeButton code={code} send={() => void code.send({ Purpose: 'setPassword', Locale: locale })} disabled={action.busy} />
          {code.requestId && <CodeInput key={code.requestId} id="set-password-code" label={t('verificationCode')} />}
        </>}
        <PasswordInputs />
        <p className="form-help">{t('signInAgain')}</p>
        <PortalErrorNotice code={action.error} persistent />
        <Button className="mt-auto self-start" disabled={action.busy || code.sending || (!hasPassword && !code.requestId)}>
          {action.busy && <ActionProgress />}{title}
        </Button>
      </form>
    </CardContent>
  </Card>;
}

function useProfileAction(path: string, onSuccess: () => void) {
  const busyRef = useRef(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  async function submit(payload: object) {
    if (busyRef.current) return;
    busyRef.current = true;
    setBusy(true);
    setError(undefined);
    try {
      await portalJson(endpoint + path, 'POST', payload);
      onSuccess();
    } catch (failure) {
      setError(errorKey(failure));
    } finally {
      setBusy(false);
      busyRef.current = false;
    }
  }

  return { busy, error, setError, submit };
}

function returnToLogin(updated: 'email' | 'password') {
  window.location.replace(loginPath(localPath(accountPaths.profile)) + '&updated=' + updated);
}
