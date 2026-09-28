import { useEffect, useRef, useState } from 'react';
import { importCustomDeck, toast } from '../actions';
import { ApiError } from '../api';
import { useT } from '../i18n';
import type { ImportDeckResponse } from '../types';
import { CardList } from './CardPreview';
import { Icon } from './Icons';
import Sheet from './Sheet';
import { Alert, Progress } from './Ui';

const codes = ['empty', 'no-cards', 'too-long'];

/**
 * A deck as text: paste a list from MTG Arena, Moxfield or Archidekt to keep it as a deck of one's own, or, with
 * <paramref name="into"/>, to replace the cards of that deck — the same box copies the deck out again.
 */
export default function DeckImportSheet({
  open,
  name,
  into,
  text,
  onClose,
  onImported,
}: {
  open: boolean;
  name: string;
  /** The deck whose cards the text replaces; absent keeps the list as a new deck. */
  into?: string;
  /** The deck as text to start from, for editing and copying. */
  text?: string;
  onClose: () => void;
  onImported: (id: string) => void;
}) {
  const t = useT();
  const [pasted, setPasted] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [result, setResult] = useState<ImportDeckResponse | null>(null);

  // The text to start from is taken when the sheet opens: saving changes the deck, and that must not wipe what the sheet reports.
  const start = useRef(text);
  start.current = text;
  useEffect(() => {
    if (!open) return;
    setPasted(start.current ?? '');
    setBusy(false);
    setError(null);
    setResult(null);
  }, [open]);

  const copiesOf = (cards: { copies: number }[]) => cards.reduce((n, c) => n + c.copies, 0);

  async function run() {
    setBusy(true);
    setError(null);
    try {
      const imported = await importCustomDeck(pasted, name, into ?? null);
      toast(t(into ? 'build.text.saved' : 'build.import.done', imported.deck.name, t('count.cards', copiesOf(imported.deck.cards))), 'success');
      // Nothing to explain: back to the deck. Otherwise the sheet says what the list held that the deck does not.
      if (imported.unmatched.length === 0 && imported.sideboard.length === 0) onImported(imported.deck.id);
      else setResult(imported);
    } catch (e) {
      // The API names what it refused ('empty', 'no-cards', 'too-long'); anything else it says in words.
      const said = e instanceof ApiError ? e.message : '';
      setError(codes.includes(said) ? t('build.import.error.' + said) : e instanceof ApiError && e.status < 500 && said.length > 0 ? said : t('build.import.error.api'));
    } finally {
      setBusy(false);
    }
  }

  async function copy() {
    try {
      await navigator.clipboard.writeText(pasted);
      toast(t('deck.copied'), 'success');
    } catch {
      toast(t('build.text.copyfail'), 'warning');
    }
  }

  return (
    <Sheet open={open} onClose={onClose} title={t(into ? 'build.text' : 'build.import')}>
      {result ? (
        <>
          <p className="mb-2">{t(into ? 'build.text.saved' : 'build.import.done', result.deck.name, t('count.cards', copiesOf(result.deck.cards)))}</p>
          {result.unmatched.length > 0 && (
            <Alert severity="warning" className="mb-2">
              {t('build.import.unmatched')}
              <ul className="mt-1">
                {result.unmatched.map((u) => (
                  <li key={u.line}>
                    <span className="muted">
                      {t('collection.line')} {u.line}:
                    </span>{' '}
                    {u.quantity}× {u.name}
                    {u.suggestion ? ` — ${t('collection.suggestion')} ${u.suggestion}?` : ''}
                  </li>
                ))}
              </ul>
            </Alert>
          )}
          {result.sideboard.length > 0 && (
            <p className="muted small mb-2">
              {t('build.import.sideboard', t('count.cards', copiesOf(result.sideboard)))} <CardList cards={result.sideboard.map((c) => ({ name: c.name, copies: c.copies }))} />
            </p>
          )}
          {!into && <p className="muted small mb-2">{t('build.import.pins')}</p>}
          <div className="sheet-actions">
            <button type="button" className="btn btn-text" onClick={() => setResult(null)}>
              {t('build.text.back')}
            </button>
            <button type="button" className="btn btn-filled" onClick={() => (into ? onClose() : onImported(result.deck.id))}>
              {t(into ? 'import.done' : 'build.import.open')}
            </button>
          </div>
        </>
      ) : (
        <>
          <p className="muted small mb-2">{t(into ? 'build.text.help' : 'build.import.help')}</p>
          <textarea
            className="textarea deck-text"
            rows={12}
            data-autofocus
            placeholder={t('build.import.paste')}
            value={pasted}
            onChange={(e) => setPasted(e.target.value)}
            disabled={busy}
            spellCheck={false}
            aria-label={t(into ? 'build.text' : 'build.import')}
          />
          <div className="row gap-2 mt-2">
            {into && (
              <button type="button" className="btn btn-outlined" onClick={() => void copy()} disabled={pasted.trim().length === 0}>
                <Icon name="copy" size={18} />
                {t('build.text.copy')}
              </button>
            )}
            <div className="spacer" />
            <button type="button" className="btn btn-filled" onClick={() => void run()} disabled={busy || pasted.trim().length === 0}>
              {t(into ? 'build.text.save' : 'build.import.run')}
            </button>
          </div>
          {busy && <Progress className="mt-2" />}
          {error && (
            <Alert severity="warning" className="mt-2">
              {error}
            </Alert>
          )}
        </>
      )}
    </Sheet>
  );
}
