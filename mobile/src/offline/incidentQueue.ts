import AsyncStorage from "@react-native-async-storage/async-storage";
import { File, Paths } from "expo-file-system";
import type { SubmitIncidentReportRequest } from "../types/incidents";

const QUEUE_STORAGE_KEY = "acmehr.incidentQueue";

export interface IncidentPhoto {
  uri: string;
  name: string;
  type: string;
}

export interface IncidentReporter {
  employeeId: string;
  fullName: string;
}

export interface QueuedIncidentReport {
  localId: string;
  request: SubmitIncidentReportRequest;
  // The server files a report under whoever is signed in when it arrives, and phones get shared, so
  // it may only be sent for this person. Missing on reports queued before this was recorded.
  reportedBy?: IncidentReporter;
  // A persistent copy under the app's own document directory, not the picker's original
  // (transient) uri - see enqueueIncident for why.
  photoUri: string | null;
  photoName: string | null;
  photoType: string | null;
  queuedAtUtc: string;
  lastError: string | null;
  // The server answered and turned the report down, so sending it again soon won't help.
  wasRefused?: boolean;
}

async function readQueue(): Promise<QueuedIncidentReport[]> {
  const raw = await AsyncStorage.getItem(QUEUE_STORAGE_KEY);
  return raw ? (JSON.parse(raw) as QueuedIncidentReport[]) : [];
}

async function writeQueue(queue: QueuedIncidentReport[]): Promise<void> {
  await AsyncStorage.setItem(QUEUE_STORAGE_KEY, JSON.stringify(queue));
}

// Every change rewrites the whole queue, so they are made one at a time. Two at once would undo each
// other, and a report that was only just saved could be lost.
let lastChange: Promise<void> = Promise.resolve();

function changeQueue(change: (queue: QueuedIncidentReport[]) => QueuedIncidentReport[]): Promise<void> {
  const result = lastChange.then(async () => writeQueue(change(await readQueue())));
  // The caller hears about a failure; the next change goes ahead regardless.
  lastChange = result.catch(() => {});
  return result;
}

export async function getQueuedIncidents(): Promise<QueuedIncidentReport[]> {
  return readQueue();
}

export async function enqueueIncident(
  request: SubmitIncidentReportRequest,
  photo: IncidentPhoto | null,
  reportedBy: IncidentReporter,
): Promise<QueuedIncidentReport> {
  const localId = `local-${Date.now()}-${Math.random().toString(36).slice(2)}`;
  let persistedPhoto: IncidentPhoto | null = null;

  if (photo) {
    try {
      // The image picker's uri lives in a transient cache location that isn't guaranteed to
      // survive until connectivity returns (could be minutes, could be a shift change) - copy
      // it into the app's own document directory so a queued report's photo isn't lost if the
      // OS reclaims that cache in the meantime.
      const dest = new File(Paths.document, `incident-${localId}.jpg`);
      await new File(photo.uri).copy(dest);
      persistedPhoto = { uri: dest.uri, name: photo.name, type: photo.type };
    } catch {
      // Preserving the report itself matters far more than the photo - queue without it
      // rather than losing the whole report over a copy failure.
      persistedPhoto = null;
    }
  }

  const item: QueuedIncidentReport = {
    localId,
    request,
    reportedBy,
    photoUri: persistedPhoto?.uri ?? null,
    photoName: persistedPhoto?.name ?? null,
    photoType: persistedPhoto?.type ?? null,
    queuedAtUtc: new Date().toISOString(),
    lastError: null,
  };

  await changeQueue((queue) => [...queue, item]);
  return item;
}

export async function removeQueuedIncident(localId: string): Promise<void> {
  await changeQueue((queue) => {
    const item = queue.find((q) => q.localId === localId);
    if (item?.photoUri) {
      try {
        const file = new File(item.photoUri);
        if (file.exists) file.delete();
      } catch {
        // Best-effort cleanup only - a leftover cached photo file isn't worth failing over.
      }
    }
    return queue.filter((q) => q.localId !== localId);
  });
}

export async function markQueuedIncidentError(localId: string, message: string, wasRefused: boolean): Promise<void> {
  await changeQueue((queue) =>
    queue.map((q) => (q.localId === localId ? { ...q, lastError: message, wasRefused } : q)),
  );
}
