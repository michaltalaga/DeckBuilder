import { useState } from 'react';
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router';
import { signIn, signOut } from '../actions';
import { useT } from '../i18n';
import { useAppState } from '../store';
import CardPreview from './CardPreview';
import { Icon } from './Icons';
import StartupGate from './StartupGate';
import Toast from './Toast';

function NavButtons() {
  const t = useT();
  const { pathname } = useLocation();
  const cls = ({ isActive }: { isActive: boolean }) => `navbtn${isActive ? ' active' : ''}`;
  // A collection's page lives under /collections, the list itself at /.
  const collectionsCls = ({ isActive }: { isActive: boolean }) => cls({ isActive: isActive || pathname.startsWith('/collections/') });
  return (
    <>
      <NavLink to="/" end className={collectionsCls}>
        <Icon name="collection" />
        <span>{t('nav.collection')}</span>
      </NavLink>
      <NavLink to="/decks" className={cls}>
        <Icon name="decks" />
        <span>{t('nav.decks')}</span>
      </NavLink>
      <NavLink to="/settings" className={cls}>
        <Icon name="settings" />
        <span>{t('nav.settings')}</span>
      </NavLink>
    </>
  );
}

function AccountMenu() {
  const s = useAppState();
  const t = useT();
  const [open, setOpen] = useState(false);
  if (!s.authAvailable) return null;
  if (!s.user) {
    return (
      <button type="button" className="btn btn-text btn-small" onClick={() => void signIn(window.location.pathname)}>
        <span className="google-g">G</span>
        {t('account.signin')}
      </button>
    );
  }
  const initial = s.user.name ? s.user.name[0].toUpperCase() : '?';
  return (
    <div className="account">
      <button type="button" className="avatar" onClick={() => setOpen((o) => !o)} aria-haspopup="menu" aria-expanded={open}>
        {s.user.avatarUrl ? <img src={s.user.avatarUrl} alt={s.user.name} referrerPolicy="no-referrer" /> : initial}
      </button>
      {open && (
        <>
          <div className="backdrop" onClick={() => setOpen(false)} />
          <div className="menu" role="menu">
            <div className="menu-head">
              <div className="menu-name">{s.user.name}</div>
              <div className="muted small">{s.user.email}</div>
            </div>
            <button
              type="button"
              className="menu-item"
              role="menuitem"
              onClick={() => {
                setOpen(false);
                void signOut();
              }}
            >
              <Icon name="logout" size={18} />
              {t('account.signout')}
            </button>
          </div>
        </>
      )}
    </div>
  );
}

export default function Shell() {
  const s = useAppState();
  const t = useT();
  const navigate = useNavigate();
  return (
    <>
      <header className="appbar">
        <button type="button" className="brand" onClick={() => navigate('/')}>
          {t('app.title')}
        </button>
        {s.offline && <span className="chip chip-warning chip-outlined">{t('offline')}</span>}
        <div className="spacer" />
        <nav className="topnav">
          <NavButtons />
        </nav>
        <AccountMenu />
      </header>
      <main className="main">
        <div className="container">{s.ready ? <Outlet /> : <StartupGate />}</div>
      </main>
      <nav className="bottomnav">
        <NavButtons />
      </nav>
      <Toast />
      <CardPreview />
    </>
  );
}
