import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { Alert, AppState } from "react-native";
import { useNetworkState } from "expo-network";
import { useQueryClient } from "@tanstack/react-query";
import { uploadIncidentPhoto } from "../api/attachments";
import { extractErrorMessage, isNetworkError, isRefusal } from "../api/client";
import { submitIncidentReport } from "../api/incidents";
import type { Session } from "../types/auth";
import type { SubmitIncidentReportRequest } from "../types/incidents";
import {
  enqueueIncident,
  getQueuedIncidents,
  getQueuedPhoto,
  markQueuedIncidentError,
  markQueuedPhotoError,
  markReportSent,
  removeQueuedIncident,
  type IncidentPhoto,
  type QueuedIncidentReport,
} from "./incidentQueue";

// On a weak signal the phone counts as connected even while nothing gets through, so there may be no
// moment of coming "back online" to wait for.
const RETRY_INTERVAL_MS = 30_000;

// What is being sent now. Photos have a turn of their own, so that one that takes minutes on a slow
// connection never holds up a report. This is for the whole app rather than one provider: signing out
// and in again starts a new provider while the old one may still be sending, and then both would send
// the same report.
const inProgress = new Set<"reports" | "photos">();

// What has been dealt with, by local id: reports that reached the server, with their id there, and photos
// that did or that never will. The queue is updated straight away, unless the phone can't do that (its
// storage may be full), and then they must not be sent again every time.
const sentReports = new Map<string, string>();
const finishedPhotos = new Set<string>();

interface IncidentSyncContextValue {
  // The signed-in person's own reports that haven't been sent yet, or that are only missing their photo.
  queue: QueuedIncidentReport[];
  // The same for others who filed reports on this phone. Theirs wait until that person signs in.
  othersQueue: QueuedIncidentReport[];
  isSyncing: boolean;
  flush: () => Promise<void>;
  // Pass the report's id if it has already reached the server and only its photo has to be sent.
  queueIncident: (request: SubmitIncidentReportRequest, photo: IncidentPhoto | null, incidentId?: string) => Promise<void>;
}

const IncidentSyncContext = createContext<IncidentSyncContextValue | undefined>(undefined);

function isFiledBy(employeeId: string, item: QueuedIncidentReport): boolean {
  return !item.reportedBy || item.reportedBy.employeeId === employeeId;
}

async function sendReport(item: QueuedIncidentReport): Promise<void> {
  const incidentId = sentReports.get(item.localId) ?? (await submitIncidentReport(item.request)).id;
  sentReports.set(item.localId, incidentId);
  await markReportSent(item.localId, incidentId);
}

// Returns the reason if the photo can never be sent. Throws if it may still work later.
async function sendPhoto(item: QueuedIncidentReport, incidentId: string): Promise<string | null> {
  const photo = getQueuedPhoto(item);
  if (!photo) return "The photo is no longer on this phone.";
  try {
    await uploadIncidentPhoto(incidentId, photo);
    return null;
  } catch (err) {
    if (isRefusal(err)) return extractErrorMessage(err);
    throw err;
  }
}

/**
 * Drains the locally-queued incident reports and their photos (see incidentQueue.ts) while someone is
 * signed in, whichever screen is open: when the device regains connectivity, when the app comes back to
 * the foreground, and every so often while something is waiting. A report filed with zero signal then
 * reaches the server without the worker having to do anything else.
 */
export function IncidentSyncProvider({ session, children }: { session: Session; children: ReactNode }) {
  const { employeeId, fullName } = session;
  const queryClient = useQueryClient();
  const network = useNetworkState();
  const [allQueued, setAllQueued] = useState<QueuedIncidentReport[]>([]);
  const [activeSyncs, setActiveSyncs] = useState(0);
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

  // Goes through this person's items one at a time, unless that is already happening. `send` returns
  // false if there is no connection: every later item would fail the same way right now.
  const sendEach = useCallback(
    async (kind: "reports" | "photos", send: (item: QueuedIncidentReport) => Promise<boolean>): Promise<boolean> => {
      if (inProgress.has(kind)) return true;
      inProgress.add(kind);
      setActiveSyncs((count) => count + 1);
      try {
        for (const item of (await getQueuedIncidents()).filter((queued) => isFiledBy(employeeId, queued))) {
          // Signed out: the rest would go out in the name of whoever signs in next.
          if (!isSignedInRef.current) break;
          if (!(await send(item))) return false;
        }
        return true;
      } finally {
        inProgress.delete(kind);
        setActiveSyncs((count) => count - 1);
        await refreshQueue();
      }
    },
    [employeeId, refreshQueue],
  );

  const flush = useCallback(async () => {
    const isOnline = await sendEach("reports", async (item) => {
      if (item.incidentId) return true;
      try {
        await sendReport(item);
        return true;
      } catch (err) {
        const message = err instanceof Error ? err.message : "Sync failed";
        // Neither a report that the server turned down nor being unable to save this is a reason to
        // hold back the others.
        await markQueuedIncidentError(item.localId, message, isRefusal(err)).catch(() => {});
        return !isNetworkError(err);
      }
    });
    if (!isOnline) return;
    void queryClient.invalidateQueries({ queryKey: ["incidents", "mine"] });

    await sendEach("photos", async (item) => {
      const incidentId = item.incidentId ?? sentReports.get(item.localId);
      // The report itself has to get there first.
      if (!incidentId || !item.photoUri) return true;
      try {
        if (!finishedPhotos.has(item.localId)) {
          const problem = await sendPhoto(item, incidentId);
          if (problem) {
            // Only the person who took it should hear this. It comes up again when they are back.
            if (!isSignedInRef.current) return true;
            Alert.alert(
              "Photo not attached",
              `Your report "${item.request.title}" was sent, but without its photo. ${problem} You can add one in the web portal.`,
            );
          }
          finishedPhotos.add(item.localId);
        }
        await removeQueuedIncident(item);
        await refreshQueue();
        return true;
      } catch (err) {
        await markQueuedPhotoError(item.localId, extractErrorMessage(err)).catch(() => {});
        return !isNetworkError(err);
      }
    });
  }, [queryClient, refreshQueue, sendEach]);

  const queueIncident = useCallback(
    async (request: SubmitIncidentReportRequest, photo: IncidentPhoto | null, incidentId?: string) => {
      await enqueueIncident(request, photo, { employeeId, fullName }, incidentId);
      await refreshQueue();
      // The report just got through, so there is a connection.
      if (incidentId) void flush();
    },
    [employeeId, fullName, flush, refreshQueue],
  );

  const value = useMemo<IncidentSyncContextValue>(
    () => ({
      queue: allQueued.filter((item) => isFiledBy(employeeId, item)),
      othersQueue: allQueued.filter((item) => !isFiledBy(employeeId, item)),
      isSyncing: activeSyncs > 0,
      flush,
      queueIncident,
    }),
    [allQueued, employeeId, activeSyncs, flush, queueIncident],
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
