import { start } from '../actions';
import { useT } from '../i18n';
import { useAppState } from '../store';
import { Alert, Progress } from './Ui';

export default function StartupGate() {
  const s = useAppState();
  const t = useT();
  const message = s.startupError === 'unreachable' ? t('index.error') : s.startupError === 'index' ? t('index.missing') : s.startupError;
  return (
    <div className="gate">
      <h1 className="gate-title">{t('app.title')}</h1>
      <p className="muted">{t('app.tagline')}</p>
      {s.startupError ? (
        <>
          <Alert severity="error">{message}</Alert>
          <button type="button" className="btn btn-filled" onClick={() => void start()}>
            {t('index.retry')}
          </button>
        </>
      ) : (
        <>
          <Progress className="gate-progress" />
          <span className="muted small">{t('index.loading')}</span>
        </>
      )}
    </div>
  );
}
