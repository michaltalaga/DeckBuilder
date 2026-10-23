import { Fragment } from 'react';
import { useT } from '../i18n';
import type { DeckDto, DeckPlanDto } from '../types';
import { CardName } from './CardPreview';
import { Icon } from './Icons';
import { Chip, Paper } from './Ui';

/** Names of cards as a list where each one previews: "Opt, Stab and Murder". */
function Names({ names }: { names: string[] }) {
  return (
    <>
      {names.map((n, i) => (
        <Fragment key={n}>
          {i > 0 && (i === names.length - 1 ? ' & ' : ', ')}
          <CardName name={n} />
        </Fragment>
      ))}
    </>
  );
}

/**
 * The deck's plan as Claude wrote it: how it wins, and its engine, package by package (the cards that make something happen, the
 * cards that pay it off, and how), with the role counts the checks use.
 */
export default function PlanPanel({ plan, deck }: { plan: DeckPlanDto; deck: DeckDto | null }) {
  const t = useT();
  return (
    <Paper className="plan">
      <h2 className="subtitle">
        <Icon name="sparkle" size={16} /> {t('plan.title')} {plan.pace && <Chip outlined>{t('guide.pace.' + plan.pace)}</Chip>}
      </h2>
      {plan.plan && <p className="mb-2">{plan.plan}</p>}
      {plan.engine.length > 0 && (
        <>
          <div className="overline mt-2">{t('plan.engine')}</div>
          <ul className="engine">
            {plan.engine.map((p, i) => (
              <li key={i} className="engine-package">
                <span className="engine-name">{p.name}</span>
                {p.enablers.length > 0 && (
                  <span className="engine-cards">
                    <span className="muted small">{t('plan.enablers')}</span> <Names names={p.enablers} />
                  </span>
                )}
                {p.payoffs.length > 0 && (
                  <span className="engine-cards">
                    <span className="muted small">{t('plan.payoffs')}</span> <Names names={p.payoffs} />
                  </span>
                )}
                {p.how && <span className="small">{p.how}</span>}
              </li>
            ))}
          </ul>
        </>
      )}
      {deck && (
        <p className="muted small mt-2">
          {t('plan.counts', deck.interaction, deck.early)}
        </p>
      )}
    </Paper>
  );
}
