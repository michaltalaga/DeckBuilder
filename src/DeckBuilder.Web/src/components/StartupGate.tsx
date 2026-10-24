import { retryStart } from '../actions';
import { useT } from '../i18n';
import { useAppState } from '../store';
import type { IndexBuildDto } from '../types';
import { Alert, Progress } from './Ui';

export default function StartupGate() {
  const s = useAppState();
  const t = useT();
  const build = s.status?.build;
  const message = build?.error
    ? t('setup.failed', build.error)
    : s.startupError === 'unreachable'
      ? t('index.error')
      : s.startupError === 'index'
        ? t('index.missing')
        : s.startupError;
  return (
    <div className="gate">
      <h1 className="gate-title">{t('app.title')}</h1>
      <p className="muted">{t('app.tagline')}</p>
      {s.startupError ? (
        <>
          <Alert severity="error">{message}</Alert>
          <button type="button" className="btn btn-filled" onClick={() => void retryStart()}>
            {t('index.retry')}
          </button>
        </>
      ) : build ? (
        <SetupProgress build={build} />
      ) : (
        <>
          <Progress className="gate-progress" />
          <span className="muted small">{t('index.loading')}</span>
        </>
      )}
    </div>
  );
}

/** First start: the server downloads Scryfall's card data, then builds the card index from it. */
function SetupProgress({ build }: { build: IndexBuildDto }) {
  const t = useT();
  const downloading = build.step === 'download';
  const mb = (bytes: number) => Math.round(bytes / (1024 * 1024));
  return (
    <div className="setup">
      <h2 className="setup-title">{t('setup.title')}</h2>
      <p className="muted small">{t('setup.intro')}</p>
      <ol className="setup-steps">
        <li className={downloading ? 'setup-step-current' : 'setup-step-done'}>
          <span className="setup-label">{t('setup.download')}</span>
          {downloading && build.totalBytes > 0 && <span className="small">{t('setup.mb', mb(build.bytes), mb(build.totalBytes))}</span>}
        </li>
        <li className={downloading ? undefined : 'setup-step-current'}>
          <span className="setup-label">{t('setup.build')}</span>
        </li>
      </ol>
      <Progress className="gate-progress" value={downloading && build.totalBytes > 0 ? build.bytes / build.totalBytes : undefined} />
    </div>
  );
}
