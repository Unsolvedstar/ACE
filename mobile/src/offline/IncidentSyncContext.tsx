import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { AppState } from "react-native";
import { useNetworkState } from "expo-network";
import { useQueryClient } from "@tanstack/react-query";
import { uploadIncidentPhoto } from "../api/attachments";
import { isNetworkError, isTemporaryFailure } from "../api/client";
import { submitIncidentReport } from "../api/incidents";
import type { Session } from "../types/auth";
import type { SubmitIncidentReportRequest } from "../types/incidents";
import {
  enqueueIncident,
  getQueuedIncidents,
  markQueuedIncidentError,
  removeQueuedIncident,
  type IncidentPhoto,
  type QueuedIncidentReport,
} from "./incidentQueue";

// On a weak signal the phone counts as connected even while nothing gets through, so there may be no
// moment of coming "back online" to wait for.
const RETRY_INTERVAL_MS = 30_000;

// For the whole app rather than one provider: signing out and in again starts a new provider while the
// old one may still be sending, and then both would send the same report.
let isFlushing = false;

// Reports that reached the server. They leave the queue straight away, unless the phone can't update
// it (its storage may be full), and then they must not be sent again every time.
const sentReports = new Set<string>();

interface IncidentSyncContextValue {
  // The signed-in person's own reports that haven't been sent yet.
  queue: QueuedIncidentReport[];
  // Reports that others filed on this phone. They wait until that person signs in.
  othersQueue: QueuedIncidentReport[];
  isSyncing: boolean;
  flush: () => Promise<void>;
  queueIncident: (request: SubmitIncidentReportRequest, photo: IncidentPhoto | null) => Promise<void>;
}

const IncidentSyncContext = createContext<IncidentSyncContextValue | undefined>(undefined);

function isFiledBy(employeeId: string, item: QueuedIncidentReport): boolean {
  return !item.reportedBy || item.reportedBy.employeeId === employeeId;
}

async function sendReport(item: QueuedIncidentReport): Promise<void> {
  const created = await submitIncidentReport(item.request);
  sentReports.add(item.localId);
  if (item.photoUri) {
    try {
      await uploadIncidentPhoto(created.id, {
        uri: item.photoUri,
        name: item.photoName ?? "photo.jpg",
        type: item.photoType ?? "image/jpeg",
      });
    } catch {
      // The report itself made it to the server - a failed photo upload just means no
      // photo, which isn't worth re-queuing (and re-submitting) the whole report over.
    }
  }
}

/**
 * Drains the locally-queued incident reports (see incidentQueue.ts) while someone is signed in,
 * whichever screen is open: when the device regains connectivity, when the app comes back to the
 * foreground, and every so often while a report is waiting. A report filed with zero signal then
 * reaches the server without the worker having to do anything else.
 */
export function IncidentSyncProvider({ session, children }: { session: Session; children: ReactNode }) {
  const { employeeId, fullName } = session;
  const queryClient = useQueryClient();
  const network = useNetworkState();
  const [allQueued, setAllQueued] = useState<QueuedIncidentReport[]>([]);
  const [isSyncing, setIsSyncing] = useState(false);
  const isSignedInRef = useRef(false);

  useEffect(() => {
    isSignedInRef.current = true;
    return () => {
      isSignedInRef.current = false;
    };
  }, []);

  const refreshQueue = useCallback(async () => {
    setAllQueued(await getQueuedIncidents());
  }, []);

  const flush = useCallback(async () => {
    if (isFlushing) return;
    isFlushing = true;
    setIsSyncing(true);
    let isOffline = false;
    try {
      const pending = (await getQueuedIncidents()).filter((item) => isFiledBy(employeeId, item));
      for (const item of pending) {
        // Signed out: the rest would go out in the name of whoever signs in next.
        if (!isSignedInRef.current) break;
        try {
          if (!sentReports.has(item.localId)) await sendReport(item);
          await removeQueuedIncident(item.localId);
        } catch (err) {
          const message = err instanceof Error ? err.message : "Sync failed";
          // Not being able to save this is no reason to hold back the other reports.
          await markQueuedIncidentError(item.localId, message, !isTemporaryFailure(err)).catch(() => {});
          // Offline, every later item would fail the same way right now. But one that the
          // server turned down must not hold up the rest.
          isOffline = isNetworkError(err);
          if (isOffline) break;
        }
      }
      await refreshQueue();
    } finally {
      isFlushing = false;
      setIsSyncing(false);
    }
    if (!isOffline) {
      void queryClient.invalidateQueries({ queryKey: ["incidents", "mine"] });
    }
  }, [employeeId, queryClient, refreshQueue]);

  const queueIncident = useCallback(
    async (request: SubmitIncidentReportRequest, photo: IncidentPhoto | null) => {
      await enqueueIncident(request, photo, { employeeId, fullName });
      await refreshQueue();
    },
    [employeeId, fullName, refreshQueue],
  );

  const value = useMemo<IncidentSyncContextValue>(
    () => ({
      queue: allQueued.filter((item) => isFiledBy(employeeId, item)),
      othersQueue: allQueued.filter((item) => !isFiledBy(employeeId, item)),
      isSyncing,
      flush,
      queueIncident,
    }),
    [allQueued, employeeId, isSyncing, flush, queueIncident],
  );

  useEffect(() => {
    void refreshQueue();
  }, [refreshQueue]);

  useEffect(() => {
    if (network.isConnected) {
      void flush();
    }
    // Only re-run when connectivity itself changes, not on every `flush` identity change.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [network.isConnected]);

  useEffect(() => {
    const subscription = AppState.addEventListener("change", (state) => {
      if (state === "active") void flush();
    });
    return () => subscription.remove();
  }, [flush]);

  const isWorthRetrying = value.queue.some((item) => !item.wasRefused);
  useEffect(() => {
    if (!isWorthRetrying) return;
    const timer = setInterval(() => void flush(), RETRY_INTERVAL_MS);
    return () => clearInterval(timer);
  }, [isWorthRetrying, flush]);

  return <IncidentSyncContext.Provider value={value}>{children}</IncidentSyncContext.Provider>;
}

export function useIncidentSync(): IncidentSyncContextValue {
  const context = useContext(IncidentSyncContext);
  if (!context) {
    throw new Error("useIncidentSync must be used within an IncidentSyncProvider.");
  }
  return context;
}
