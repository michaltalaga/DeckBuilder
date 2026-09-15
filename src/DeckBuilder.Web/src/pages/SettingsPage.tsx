import { clearEverything, setFormat, setLang, setTheme, signIn, signOut } from '../actions';
import { Icon } from '../components/Icons';
import { Paper } from '../components/Ui';
import { useT } from '../i18n';
import { useAppState, type Lang } from '../store';
import type { Theme } from '../theme';

const formats: [string, string][] = [
  ['standard', 'Standard'],
  ['pioneer', 'Pioneer'],
  ['modern', 'Modern'],
  ['legacy', 'Legacy'],
  ['vintage', 'Vintage'],
  ['pauper', 'Pauper'],
];

export default function SettingsPage() {
  const s = useAppState();
  const t = useT();
  return (
    <>
      <h1 className="title">{t('settings.title')}</h1>

      {s.authAvailable && (
        <Paper>
          <h2 className="subtitle mb-1">{t('account.title')}</h2>
          {s.user ? (
            <>
              <p className="mb-2">
                {t('account.signedin')} <b>{s.user.name}</b> {s.user.email && <span className="muted">({s.user.email})</span>}
              </p>
              <button type="button" className="btn btn-outlined" onClick={() => void signOut()}>
                <Icon name="logout" size={18} />
                {t('account.signout')}
              </button>
            </>
          ) : (
            <>
              <p className="muted small mb-2">{t('account.anonymous')}</p>
              <button type="button" className="btn btn-filled" onClick={() => void signIn('/settings')}>
                <span className="google-g">G</span>
                {t('account.signin.google')}
              </button>
            </>
          )}
        </Paper>
      )}

      <Paper>
        <label className="field">
          <span>{t('settings.language')}</span>
          <select className="select" value={s.lang} onChange={(e) => void setLang(e.target.value as Lang)}>
            <option value="en">English</option>
            <option value="pl">Polski</option>
          </select>
        </label>
        <label className="field">
          <span>{t('settings.format')}</span>
          <select className="select" value={s.format ?? 'any'} onChange={(e) => void setFormat(e.target.value === 'any' ? null : e.target.value)}>
            <option value="any">{t('settings.format.any')}</option>
            {formats.map(([key, name]) => (
              <option key={key} value={key}>
                {name}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('settings.theme')}</span>
          <select className="select" value={s.theme} onChange={(e) => setTheme(e.target.value as Theme)}>
            <option value="system">{t('settings.theme.system')}</option>
            <option value="light">{t('settings.theme.light')}</option>
            <option value="dark">{t('settings.theme.dark')}</option>
          </select>
        </label>
      </Paper>

      <Paper>
        <h2 className="subtitle mb-1">{t('settings.data')}</h2>
        {s.status && (
          <>
            <p className="small">
              {t('settings.data.version')}: <span className="mono">{s.status.indexVersion}</span>
            </p>
            <p className="small">
              {t('settings.data.updated')}: {s.status.scryfallUpdatedAt}
            </p>
            <p className="small">
              {s.status.cardCount} {t('settings.data.cards')}
            </p>
          </>
        )}
        <button type="button" className="btn btn-outlined mt-2" onClick={() => window.location.reload()}>
          <Icon name="refresh" size={18} />
          {t('settings.data.reload')}
        </button>
      </Paper>

      <Paper>
        <h2 className="subtitle mb-1">{t('settings.storage')}</h2>
        <button type="button" className="btn btn-outlined btn-error" onClick={() => void clearEverything()}>
          <Icon name="trash" size={18} />
          {t('settings.storage.clear')}
        </button>
      </Paper>

      <Paper flat>
        <h2 className="subtitle mb-1">{t('settings.about')}</h2>
        <p className="muted small">{t('settings.about.text')}</p>
      </Paper>
    </>
  );
}
