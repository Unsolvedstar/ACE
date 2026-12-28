import { AxiosError } from "axios";
import { apiClient } from "./client";
import type { AttachmentDto, AttachmentEntityType } from "../types/attachment";

// The server's limit of 10 MB is for the request as a whole, which is a little larger than the file. It breaks
// off a larger request, which looks like a network error.
const MAX_FILE_BYTES = 10 * 1024 * 1024 - 4096;

/** Says why a file is too large to upload, or returns null if it isn't. */
export function getFileSizeError(file: File): string | null {
  return file.size > MAX_FILE_BYTES ? `"${file.name}" is too large. Files can be up to 10 MB.` : null;
}

export async function uploadAttachment(
  entityType: AttachmentEntityType,
  entityId: string,
  file: File,
): Promise<AttachmentDto> {
  const sizeError = getFileSizeError(file);
  // An AxiosError, because extractErrorMessage only shows the messages of those.
  if (sizeError) throw new AxiosError(sizeError);

  const formData = new FormData();
  formData.append("file", file);
  const { data } = await apiClient.post<AttachmentDto>(`/attachments/${entityType}/${entityId}`, formData, {
    headers: { "Content-Type": "multipart/form-data" },
  });
  return data;
}

export async function getAttachmentsForEntity(
  entityType: AttachmentEntityType,
  entityId: string,
): Promise<AttachmentDto[]> {
  const { data } = await apiClient.get<AttachmentDto[]>(`/attachments/${entityType}/${entityId}`);
  return data;
}

export async function downloadAttachment(id: string, fileName: string): Promise<void> {
  const response = await apiClient.get(`/attachments/${id}/download`, { responseType: "blob" });
  const url = URL.createObjectURL(response.data as Blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}
