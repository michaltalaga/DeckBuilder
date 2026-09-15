import { useT } from '../i18n';
import type { ParsedInfo, ReportDto } from '../types';
import { Alert, Chip } from './Ui';

export default function MatchReportView({ report, parsed }: { report: ReportDto; parsed: ParsedInfo }) {
  const t = useT();
  const arena = parsed.arena;
  const providerName = parsed.providerId === 'collections' ? t('collections.provider') : parsed.providerName;
  return (
    <>
      <p className="muted small">
        {t('collection.provider')} <b>{providerName}</b> · {report.totalRows} {t('collection.rows')} · {report.matchedCards} {t('collection.cards')} ·{' '}
        {report.matchedCopies} {t('collection.copies')}
      </p>
      <div className="wrap gap-1 mb-3">
        <Chip color="success">
          {t('collection.matched')}: {report.matchedRows}
        </Chip>
        {report.fuzzy.length > 0 && (
          <Chip color="warning">
            {t('collection.fuzzy')}: {report.fuzzy.length}
          </Chip>
        )}
        {report.unmatched.length > 0 && (
          <Chip color="error">
            {t('collection.unmatched')}: {report.unmatched.length}
          </Chip>
        )}
        {report.excluded.length > 0 && (
          <Chip>
            {t('collection.excluded')}: {report.excluded.length}
          </Chip>
        )}
      </div>

      {arena && (
        <Alert severity={arena.snapshot ? 'info' : 'warning'} className="mb-3">
          {arena.snapshot ? t('collection.arena.snapshot', arena.snapshotCards) : t('collection.arena.partial', arena.decks, arena.cardPools)}
          {!arena.snapshot && arena.deckNames.length > 0 && (
            <span className="muted">
              {' '}
              ({arena.deckNames.slice(0, 12).join(', ')}
              {arena.deckNames.length > 12 ? ', …' : ''})
            </span>
          )}
        </Alert>
      )}

      {report.fuzzy.length > 0 && (
        <details className="details">
          <summary>
            {t('collection.fuzzy')} ({report.fuzzy.length})
          </summary>
          <p className="muted small">{t('collection.fuzzy.help')}</p>
          <ul>
            {report.fuzzy.map((f) => (
              <li key={f.line}>
                <span className="muted">
                  {t('collection.line')} {f.line}:
                </span>{' '}
                {f.rawName} → <b>{f.cardName}</b>
              </li>
            ))}
          </ul>
        </details>
      )}
      {report.unmatched.length > 0 && (
        <details className="details">
          <summary>
            {t('collection.unmatched')} ({report.unmatched.length})
          </summary>
          <p className="muted small">{t(arena ? 'collection.arena.unmatched.help' : 'collection.unmatched.help')}</p>
          <ul>
            {report.unmatched.map((u) => (
              <li key={u.line}>
                <span className="muted">
                  {t('collection.line')} {u.line}:
                </span>{' '}
                {u.name} ×{u.quantity}
                {u.suggestion && (
                  <span className="muted">
                    {' '}
                    ({t('collection.suggestion')} <b>{u.suggestion}</b>?)
                  </span>
                )}
              </li>
            ))}
          </ul>
        </details>
      )}
      {report.excluded.length > 0 && (
        <details className="details">
          <summary>
            {t('collection.excluded')} ({report.excluded.length})
          </summary>
          <p className="muted small">{t('collection.excluded.help')}</p>
          <ul>
            {report.excluded.map((e) => (
              <li key={e.line}>
                <span className="muted">
                  {t('collection.line')} {e.line}:
                </span>{' '}
                {e.name} ×{e.quantity} <span className="muted">({e.reason})</span>
              </li>
            ))}
          </ul>
        </details>
      )}
    </>
  );
}
