import { Navigate, Route, Routes } from 'react-router';
import Shell from './components/Shell';
import CollectionDetailPage from './pages/CollectionDetailPage';
import CollectionsPage from './pages/CollectionsPage';
import CustomDeckPage from './pages/CustomDeckPage';
import DecksPage from './pages/DecksPage';
import NotFoundPage from './pages/NotFoundPage';
import SettingsPage from './pages/SettingsPage';

export default function App() {
  return (
    <Routes>
      <Route element={<Shell />}>
        <Route index element={<CollectionsPage />} />
        <Route path="collections/:id" element={<CollectionDetailPage />} />
        <Route path="decks" element={<DecksPage />} />
        {/* Decks of the theme engine had pages of their own; such links land on the Decks page. */}
        <Route path="decks/:id" element={<Navigate to="/decks" replace />} />
        <Route path="my-decks/:id" element={<CustomDeckPage />} />
        <Route path="settings" element={<SettingsPage />} />
        <Route path="*" element={<NotFoundPage />} />
      </Route>
    </Routes>
  );
}
