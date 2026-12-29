import { HttpTransportType, HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import * as SecureStore from 'expo-secure-store';
import { TOKEN_STORAGE_KEY, apiClient } from '../api/client';

const MAX_RETRY_DELAY_MS = 30_000;

/** Connects to one of the server's hubs and joins a group there, for the updates on, say, a single board.
 * Returns a function that ends it. Ported from client/src/lib/hubGroup.ts in the Acme HR web portal.
 *
 * SignalR's own reconnecting isn't enough for this: it gives up after about 40 seconds, it doesn't try again if
 * the first attempt fails, and a new connection doesn't belong to any group. So this starts over whenever there is
 * no connection, for as long as it takes. It then calls every handler, since updates may have been missed. */
export function joinHubGroup(
  hubPath: string,
  joinMethod: string,
  groupId: string,
  handlers: Record<string, () => void>,
): () => void {
  const apiBaseUrl = process.env.EXPO_PUBLIC_API_BASE_URL ?? '';
  const connection = new HubConnectionBuilder()
    .withUrl(`${apiBaseUrl.replace(/\/api\/?$/, '')}${hubPath}`, {
      accessTokenFactory: async () => (await SecureStore.getItemAsync(TOKEN_STORAGE_KEY)) ?? '',
      transport: HttpTransportType.WebSockets,
      skipNegotiation: true,
    })
    .configureLogging(LogLevel.Warning)
    .build();
  Object.entries(handlers).forEach(([update, handler]) => connection.on(update, handler));

  let hasEnded = false;
  let failures = 0;
  let retry: ReturnType<typeof setTimeout> | undefined;

  async function connect(isRetry: boolean) {
    try {
      // A small request goes first. It renews the access token if that has expired, which the connection can't do.
      // It also has a time limit: if the network died without saying so, requests can be left waiting for an answer
      // that never comes, and so would the ones that load again what was missed.
      if (isRetry) await apiClient.get('/notifications/unread-count', { timeout: 15_000 });
      if (hasEnded) return;
      await connection.start();
      await connection.invoke(joinMethod, groupId);
    } catch (error) {
      // Nobody needs to know: the screen still works, it just doesn't follow what others do for a while.
      failures += 1;
      // This is how the server refuses someone, such as a person who isn't a member of the board. Asking again
      // won't change that.
      if (String(error).includes('HubException')) hasEnded = true;
      await connection.stop();
      retryLater();
      return;
    }
    failures = 0;
    if (isRetry) new Set(Object.values(handlers)).forEach((handler) => handler());
  }

  function retryLater() {
    clearTimeout(retry);
    if (!hasEnded) retry = setTimeout(() => connect(true), Math.min(1000 * 2 ** failures, MAX_RETRY_DELAY_MS));
  }

  connection.onclose(retryLater);
  connect(false);

  return () => {
    hasEnded = true;
    clearTimeout(retry);
    connection.stop();
  };
}
