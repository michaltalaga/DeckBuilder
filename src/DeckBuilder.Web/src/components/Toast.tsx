import { useEffect, useRef } from 'react';
import { useAppState } from '../store';

/** The message at the bottom. It is a popover so it shows above an open sheet (both live in the top layer). */
export default function Toast() {
  const { toast } = useAppState();
  const ref = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const element = ref.current;
    if (!element || !('showPopover' in element)) return;
    // Shown again for every message, so it lands above a sheet opened in the meantime.
    if (element.matches(':popover-open')) element.hidePopover();
    element.showPopover();
  }, [toast]);

  if (!toast) return null;
  return (
    <div ref={ref} popover="manual" className={`toast toast-${toast.kind}`} role="status">
      <span>{toast.text}</span>
      {toast.action && (
        <button type="button" className="toast-action" onClick={toast.action.run}>
          {toast.action.label}
        </button>
      )}
    </div>
  );
}
