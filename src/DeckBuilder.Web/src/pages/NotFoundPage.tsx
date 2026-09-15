import { useNavigate } from 'react-router';
import { Paper } from '../components/Ui';
import { useT } from '../i18n';

export default function NotFoundPage() {
  const t = useT();
  const navigate = useNavigate();
  return (
    <Paper flat>
      <p className="mb-2">{t('notfound')}</p>
      <button type="button" className="btn btn-filled" onClick={() => navigate('/')}>
        {t('nav.collection')}
      </button>
    </Paper>
  );
}
