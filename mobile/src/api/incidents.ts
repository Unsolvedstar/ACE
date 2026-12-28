import { apiClient } from "./client";
import type { IncidentReportDto, SubmitIncidentReportRequest } from "../types/incidents";

// Android sets no limit of its own, so a report sent over a connection that has died without saying so
// would neither be saved offline nor sent again. A minute still lets a sleeping server wake up.
const SUBMIT_TIMEOUT_MS = 60_000;

export async function submitIncidentReport(request: SubmitIncidentReportRequest): Promise<IncidentReportDto> {
  const { data } = await apiClient.post<IncidentReportDto>("/incidents", request, { timeout: SUBMIT_TIMEOUT_MS });
  return data;
}

export async function getMyIncidentReports(): Promise<IncidentReportDto[]> {
  const { data } = await apiClient.get<IncidentReportDto[]>("/incidents/mine");
  return data;
}
