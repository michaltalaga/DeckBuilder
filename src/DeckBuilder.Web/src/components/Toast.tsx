import { useAppState } from '../store';

export default function Toast() {
  const { toast } = useAppState();
  if (!toast) return null;
  return (
    <div className={`toast toast-${toast.kind}`} role="status">
      {toast.text}
    </div>
  );
}
