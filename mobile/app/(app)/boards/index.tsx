import { ActivityIndicator, FlatList, Pressable, RefreshControl, StyleSheet, Text, View } from 'react-native';
import { router, Stack } from 'expo-router';
import { useQuery } from '@tanstack/react-query';
import { getMyBoards } from '../../../src/api/boards';
import { useAuth } from '../../../src/auth/AuthContext';
import { LoadError } from '../../../src/components/LoadError';
import type { Board } from '../../../src/types/boards';
import { colors } from '../../../src/theme/colors';

export default function BoardListScreen() {
  const { signOut } = useAuth();
  const boards = useQuery({ queryKey: ['boards', 'mine'], queryFn: getMyBoards });

  return (
    <View style={styles.container}>
      <Stack.Screen
        options={{
          headerRight: () => (
            <View style={styles.headerActions}>
              <Pressable onPress={() => router.push('/incidents')} hitSlop={8}>
                <Text style={styles.headerLink}>Incidents</Text>
              </Pressable>
              <Pressable onPress={() => router.push('/team')} hitSlop={8}>
                <Text style={styles.headerLink}>Team</Text>
              </Pressable>
              <Pressable onPress={() => signOut()} hitSlop={8}>
                <Text style={styles.headerLink}>Sign Out</Text>
              </Pressable>
            </View>
          ),
        }}
      />
      <LoadError queries={[boards]} />
      <FlatList
        data={boards.data ?? []}
        keyExtractor={(item) => item.id}
        refreshControl={<RefreshControl refreshing={boards.isRefetching} onRefresh={boards.refetch} />}
        contentContainerStyle={boards.data?.length ? undefined : styles.emptyList}
        // Not a screen of its own: on a dead connection this can take a while, and the buttons have to work.
        ListEmptyComponent={
          boards.isLoading ? (
            <ActivityIndicator />
          ) : boards.data ? (
            <Text style={styles.emptyText}>No boards yet. Create one to get started.</Text>
          ) : null
        }
        renderItem={({ item }: { item: Board }) => (
          <Pressable style={styles.card} onPress={() => router.push(`/boards/${item.id}`)}>
            <Text style={styles.cardTitle}>{item.name}</Text>
            <Text style={styles.cardMeta}>
              {item.members.length} member{item.members.length === 1 ? '' : 's'} · Owner {item.ownerEmployeeName}
            </Text>
          </Pressable>
        )}
      />
      <Pressable style={styles.fab} onPress={() => router.push('/boards/create')}>
        <Text style={styles.fabText}>+ New Board</Text>
      </Pressable>
    </View>
  );
}

const styles = StyleSheet.create({
  container: { flex: 1, backgroundColor: colors.background },
  headerActions: { flexDirection: 'row', gap: 16 },
  headerLink: { color: colors.ink900, fontWeight: '600', fontSize: 14 },
  emptyList: { flexGrow: 1, alignItems: 'center', justifyContent: 'center' },
  emptyText: { color: '#888', fontSize: 15 },
  card: {
    backgroundColor: colors.card,
    marginHorizontal: 16,
    marginTop: 12,
    padding: 16,
    borderRadius: 10,
    shadowColor: '#000',
    shadowOpacity: 0.05,
    shadowRadius: 4,
    elevation: 1,
  },
  cardTitle: { fontSize: 17, fontWeight: '600' },
  cardMeta: { fontSize: 13, color: '#777', marginTop: 4 },
  fab: {
    position: 'absolute',
    right: 20,
    bottom: 28,
    backgroundColor: colors.ink900,
    paddingHorizontal: 20,
    paddingVertical: 14,
    borderRadius: 28,
  },
  fabText: { color: '#fff', fontWeight: '600' },
});
