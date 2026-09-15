import { Route, Routes } from 'react-router';
import Shell from './components/Shell';
import CollectionPage from './pages/CollectionPage';
import DeckDetailPage from './pages/DeckDetailPage';
import DecksPage from './pages/DecksPage';
import NotFoundPage from './pages/NotFoundPage';
import SettingsPage from './pages/SettingsPage';

export default function App() {
  return (
    <Routes>
      <Route element={<Shell />}>
        <Route index element={<CollectionPage />} />
        <Route path="decks" element={<DecksPage />} />
        <Route path="decks/:id" element={<DeckDetailPage />} />
        <Route path="settings" element={<SettingsPage />} />
        <Route path="*" element={<NotFoundPage />} />
      </Route>
    </Routes>
  );
}
