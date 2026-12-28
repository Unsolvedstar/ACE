import { Redirect, Stack } from 'expo-router';
import { useAuth } from '../../src/auth/AuthContext';
import { IncidentSyncProvider } from '../../src/offline/IncidentSyncContext';

export default function AppLayout() {
  const { session, isLoading } = useAuth();

  if (isLoading) {
    return null;
  }

  if (!session) {
    return <Redirect href="/login" />;
  }

  return (
    <IncidentSyncProvider session={session}>
      <Stack screenOptions={{ headerShown: true }} />
    </IncidentSyncProvider>
  );
}
