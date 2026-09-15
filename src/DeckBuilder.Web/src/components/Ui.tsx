import type { ReactNode } from 'react';

export function Paper({ children, className, flat }: { children: ReactNode; className?: string; flat?: boolean }) {
  return <section className={`paper${flat ? ' paper-flat' : ''}${className ? ` ${className}` : ''}`}>{children}</section>;
}

export type Severity = 'info' | 'success' | 'warning' | 'error';

export function Alert({ severity, children, className }: { severity: Severity; children: ReactNode; className?: string }) {
  return (
    <div role={severity === 'error' ? 'alert' : 'status'} className={`alert alert-${severity}${className ? ` ${className}` : ''}`}>
      {children}
    </div>
  );
}

/** Indeterminate when no value is given; value is 0..1. */
export function Progress({ value, className }: { value?: number; className?: string }) {
  return (
    <div className={`progress${value === undefined ? ' progress-indeterminate' : ''}${className ? ` ${className}` : ''}`} role="progressbar">
      <div className="progress-fill" style={value === undefined ? undefined : { width: `${Math.round(Math.max(0, Math.min(1, value)) * 100)}%` }} />
    </div>
  );
}

export function Chip({
  children,
  color = 'default',
  outlined,
  onClick,
  className,
}: {
  children: ReactNode;
  color?: 'default' | 'primary' | 'secondary' | 'success' | 'warning' | 'error';
  outlined?: boolean;
  onClick?: () => void;
  className?: string;
}) {
  const classes = `chip chip-${color}${outlined ? ' chip-outlined' : ''}${onClick ? ' chip-click' : ''}${className ? ` ${className}` : ''}`;
  return onClick ? (
    <button type="button" className={classes} onClick={onClick}>
      {children}
    </button>
  ) : (
    <span className={classes}>{children}</span>
  );
}
