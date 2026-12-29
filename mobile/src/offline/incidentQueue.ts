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
  // The report's id on the server, once it got there. All that is left to send then is its photo.
  incidentId?: string;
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
  incidentId?: string,
): Promise<QueuedIncidentReport> {
  const localId = `local-${Date.now()}-${Math.random().toString(36).slice(2)}`;
  let photoUri = photo?.uri ?? null;

  if (photo) {
    // The image picker's uri lives in a transient cache location that isn't guaranteed to
    // survive until connectivity returns (could be minutes, could be a shift change) - copy
    // it into the app's own document directory so a queued report's photo isn't lost if the
    // OS reclaims that cache in the meantime.
    const dest = new File(Paths.document, `incident-${localId}.jpg`);
    try {
      await new File(photo.uri).copy(dest);
      photoUri = dest.uri;
    } catch {
      // Probably no space left. Preserving the report itself matters far more, so it is queued with
      // the picker's own file, which usually lasts long enough.
      deleteFile(dest);
    }
  }

  const item: QueuedIncidentReport = {
    localId,
    request,
    reportedBy,
    incidentId,
    photoUri,
    photoName: photo?.name ?? null,
    photoType: photo?.type ?? null,
    queuedAtUtc: new Date().toISOString(),
    lastError: null,
  };

  await changeQueue((queue) => [...queue, item]);
  return item;
}

function deleteFile(file: File): void {
  try {
    if (file.exists) file.delete();
  } catch {
    // Best-effort cleanup only - a leftover cached photo file isn't worth failing over.
  }
}

// iOS can give the app's own directory another path when the app is updated, so the copy is looked up
// by its name.
function copiedPhoto(photoUri: string): File {
  return new File(Paths.document, photoUri.slice(photoUri.lastIndexOf("/") + 1));
}

// The photo that goes with a queued report, or null if it is no longer on the phone.
export function getQueuedPhoto(item: QueuedIncidentReport): IncidentPhoto | null {
  if (!item.photoUri) return null;
  const file = [copiedPhoto(item.photoUri), new File(item.photoUri)].find((candidate) => candidate.exists);
  return file ? { uri: file.uri, name: item.photoName ?? "photo.jpg", type: item.photoType ?? "image/jpeg" } : null;
}

export async function removeQueuedIncident(item: QueuedIncidentReport): Promise<void> {
  await changeQueue((queue) => queue.filter((q) => q.localId !== item.localId));
  // Last, because an item that is still in the queue without its photo would look as if that got lost.
  if (item.photoUri) deleteFile(copiedPhoto(item.photoUri));
}

// Notes that the report itself reached the server. It only stays in the queue if its photo has to follow.
export async function markReportSent(localId: string, incidentId: string): Promise<void> {
  await changeQueue((queue) =>
    queue
      .filter((q) => q.localId !== localId || q.photoUri)
      .map((q) => (q.localId === localId ? { ...q, incidentId, lastError: null, wasRefused: false } : q)),
  );
}

// Also puts the photo last, so that one which keeps failing doesn't hold up the others.
export async function markQueuedPhotoError(localId: string, message: string): Promise<void> {
  await changeQueue((queue) => {
    const item = queue.find((q) => q.localId === localId);
    return item ? [...queue.filter((q) => q !== item), { ...item, lastError: message }] : queue;
  });
}

export async function markQueuedIncidentError(localId: string, message: string, wasRefused: boolean): Promise<void> {
  await changeQueue((queue) =>
    queue.map((q) => (q.localId === localId ? { ...q, lastError: message, wasRefused } : q)),
  );
}
