import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import type { UseQueryResult } from '@tanstack/react-query';
import { extractErrorMessage } from '../api/client';
import { colors } from '../theme/colors';

/** Says why something on this screen couldn't be loaded, with a button to try again. Shows nothing if all is well.
 * Leave what had been loaded before on the screen: it is still the best there is. */
export function LoadError({ queries }: { queries: UseQueryResult<unknown>[] }) {
  const failed = queries.filter((query) => query.error);
  if (failed.length === 0) return null;

  return (
    <View style={styles.container} accessibilityRole="alert">
      <Text style={styles.message}>{extractErrorMessage(failed[0].error)}</Text>
      {failed.some((query) => query.isFetching) ? (
        <ActivityIndicator size="small" color={colors.error} />
      ) : (
        <Pressable onPress={() => failed.forEach((query) => void query.refetch())} hitSlop={12} accessibilityRole="button">
          <Text style={styles.button}>Try again</Text>
        </Pressable>
      )}
    </View>
  );
}

const styles = StyleSheet.create({
  container: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 12 },
  message: { color: colors.error, flexShrink: 1 },
  button: { color: colors.error, fontWeight: '700', textDecorationLine: 'underline' },
});
