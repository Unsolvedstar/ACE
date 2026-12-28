import { ActivityIndicator, FlatList, Pressable, RefreshControl, StyleSheet, Text, View } from 'react-native';
import { router, Stack } from 'expo-router';
import { useQuery } from '@tanstack/react-query';
import { getMyIncidentReports } from '../../../src/api/incidents';
import { extractErrorMessage } from '../../../src/api/client';
import { useIncidentSync } from '../../../src/offline/IncidentSyncContext';
import type { QueuedIncidentReport } from '../../../src/offline/incidentQueue';
import { IncidentSeverityLabels, IncidentStatusLabels, type IncidentReportDto } from '../../../src/types/incidents';
import { colors } from '../../../src/theme/colors';

type Row =
  | { kind: 'pending'; item: QueuedIncidentReport }
  // `waitingPhoto` is set if the report's photo still has to be sent.
  | { kind: 'synced'; report: IncidentReportDto; waitingPhoto?: QueuedIncidentReport };

function syncStatus(item: QueuedIncidentReport): string {
  if (item.incidentId) return item.lastError ? 'Photo sync failed — will retry' : 'Photo waiting to sync';
  return item.lastError ? 'Sync failed — will retry' : 'Waiting to sync';
}

function count(number: number, noun: string): string | null {
  return number > 0 ? `${number} ${noun}${number === 1 ? '' : 's'}` : null;
}

export default function IncidentListScreen() {
  const { data, isLoading, isRefetching, error, refetch } = useQuery({
    queryKey: ['incidents', 'mine'],
    queryFn: getMyIncidentReports,
  });
  const { queue, othersQueue, isSyncing, flush } = useIncidentSync();
  const otherReporters = [...new Set(othersQueue.map((q) => q.reportedBy?.fullName))];

  const reports = data ?? [];
  const waitingPhotos = queue.filter((item) => item.incidentId);
  const rows: Row[] = [
    // A report that is only missing its photo is one of the server's, so it isn't listed twice.
    ...queue
      .filter((item) => !reports.some((report) => report.id === item.incidentId))
      .map((item) => ({ kind: 'pending' as const, item })),
    ...reports.map((report) => ({
      kind: 'synced' as const,
      report,
      waitingPhoto: waitingPhotos.find((item) => item.incidentId === report.id),
    })),
  ];

  return (
    <View style={styles.container}>
      <Stack.Screen options={{ title: 'Incidents & Near Miss' }} />

      {queue.length > 0 && (
        <Pressable style={styles.syncBanner} onPress={() => void flush()} disabled={isSyncing}>
          {isSyncing ? (
            <ActivityIndicator size="small" color={colors.ink900} />
          ) : (
            <Text style={styles.syncBannerText}>
              {[count(queue.length - waitingPhotos.length, 'report'), count(waitingPhotos.length, 'photo')]
                .filter(Boolean)
                .join(' and ')}{' '}
              waiting to sync — tap to retry now
            </Text>
          )}
        </Pressable>
      )}

      {otherReporters.length > 0 && (
        <Text style={styles.othersNote}>
          This phone also holds unsent reports or photos by {otherReporters.join(', ')}. They will be sent when that
          person signs in here.
        </Text>
      )}

      {error ? <Text style={styles.error}>{extractErrorMessage(error)}</Text> : null}

      <FlatList
        data={rows}
        keyExtractor={(row) => (row.kind === 'synced' ? row.report.id : row.item.localId)}
        refreshControl={
          <RefreshControl
            refreshing={isRefetching}
            onRefresh={() => {
              void refetch();
              void flush();
            }}
          />
        }
        contentContainerStyle={rows.length ? undefined : styles.emptyList}
        // Not a screen of its own: on a dead connection this can take forever, and reporting has to work.
        ListEmptyComponent={
          isLoading ? <ActivityIndicator /> : <Text style={styles.emptyText}>No incidents reported yet.</Text>
        }
        renderItem={({ item: row }) =>
          row.kind === 'pending' ? (
            <View style={[styles.card, styles.pendingCard]}>
              <Text style={styles.cardTitle}>{row.item.request.title}</Text>
              <Text style={styles.cardMeta}>
                {row.item.request.location} · {IncidentSeverityLabels[row.item.request.severity]}
              </Text>
              <Text style={styles.pendingBadge}>{syncStatus(row.item)}</Text>
            </View>
          ) : (
            <View style={styles.card}>
              <Text style={styles.cardTitle}>{row.report.title}</Text>
              <Text style={styles.cardMeta}>
                {row.report.location} · {IncidentSeverityLabels[row.report.severity]}
              </Text>
              <Text style={styles.statusBadge}>{IncidentStatusLabels[row.report.status]}</Text>
              {row.waitingPhoto && <Text style={styles.pendingBadge}>{syncStatus(row.waitingPhoto)}</Text>}
            </View>
          )
        }
      />

      <Pressable style={styles.fab} onPress={() => router.push('/incidents/create')}>
        <Text style={styles.fabText}>+ Report Incident</Text>
      </Pressable>
    </View>
  );
}

const styles = StyleSheet.create({
  container: { flex: 1, backgroundColor: colors.background },
  error: { color: colors.error, padding: 12 },
  emptyList: { flexGrow: 1, alignItems: 'center', justifyContent: 'center' },
  emptyText: { color: '#888', fontSize: 15 },
  syncBanner: {
    backgroundColor: colors.gold300,
    paddingVertical: 10,
    paddingHorizontal: 16,
    alignItems: 'center',
  },
  syncBannerText: { color: colors.ink900, fontWeight: '600', fontSize: 13 },
  othersNote: { color: '#777', fontSize: 13, paddingHorizontal: 16, paddingTop: 12 },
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
  pendingCard: { borderWidth: 1, borderColor: colors.gold500, borderStyle: 'dashed' },
  cardTitle: { fontSize: 17, fontWeight: '600' },
  cardMeta: { fontSize: 13, color: '#777', marginTop: 4 },
  statusBadge: { marginTop: 8, alignSelf: 'flex-start', fontSize: 12, fontWeight: '600', color: colors.ink900 },
  pendingBadge: { marginTop: 8, alignSelf: 'flex-start', fontSize: 12, fontWeight: '600', color: colors.gold700 },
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
