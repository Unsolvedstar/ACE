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
      {/* Without a title here, a screen shows its internal name, such as "boards/create". */}
      <Stack screenOptions={{ headerShown: true }}>
        <Stack.Screen name="boards/index" options={{ title: 'Boards' }} />
        <Stack.Screen name="boards/create" options={{ title: 'New Board' }} />
        <Stack.Screen name="boards/[boardId]/index" options={{ title: 'Board' }} />
        <Stack.Screen name="boards/[boardId]/create-task" options={{ title: 'New Task' }} />
        <Stack.Screen name="boards/[boardId]/tasks/[taskId]" options={{ title: 'Task' }} />
        <Stack.Screen name="incidents/index" options={{ title: 'Incidents & Near Miss' }} />
        <Stack.Screen name="incidents/create" options={{ title: 'Report Incident' }} />
        <Stack.Screen name="team/index" options={{ title: 'Team Performance' }} />
      </Stack>
    </IncidentSyncProvider>
  );
}
