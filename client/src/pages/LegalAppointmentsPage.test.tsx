import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { SESSION_STORAGE_KEY, apiClient } from "../api/client";
import { AuthProvider } from "../auth/AuthContext";
import { ToastProvider } from "../components/ToastProvider";
import { AttachmentEntityType } from "../types/attachment";
import { EmployeeRole } from "../types/auth";
import { LegalAppointmentStatus, LegalAppointmentType, type LegalAppointmentDto } from "../types/legalAppointment";
import { LegalAppointmentsPage } from "./LegalAppointmentsPage";

const appointment = (id: string, employeeName: string, status: LegalAppointmentStatus): LegalAppointmentDto => ({
  id,
  employeeId: `${id}-employee`,
  employeeName,
  appointmentType: LegalAppointmentType.CompetentPerson,
  appointedBy: "J. Smith",
  description: "Excavation",
  validFrom: "2027-01-01",
  validTo: "2027-12-31",
  status,
  createdAtUtc: "2026-12-01T08:00:00Z",
  reviewedAtUtc: null,
  rejectionReason: null,
  revokedAtUtc: null,
  revokedNotes: null,
});

const file = (fileName: string) => ({
  id: fileName,
  fileName,
  sizeBytes: 1024,
  uploadedByName: "Sam Miner",
  uploadedAtUtc: "2026-12-01T08:00:00Z",
});

function openPage(role: EmployeeRole, answers: Record<string, unknown[]>) {
  const session = { employeeId: "me", fullName: "Me Myself", role, expiresAtUtc: "2027-01-01T08:00:00Z" };
  localStorage.setItem(SESSION_STORAGE_KEY, JSON.stringify(session));
  vi.spyOn(apiClient, "get").mockImplementation(async (url) => ({ data: answers[url] ?? [] }));
  render(
    <ToastProvider>
      <AuthProvider>
        <LegalAppointmentsPage />
      </AuthProvider>
    </ToastProvider>,
  );
}

afterEach(() => {
  localStorage.clear();
  vi.restoreAllMocks();
});

describe("files on legal appointments", () => {
  it("can be added by the people who made the request", async () => {
    const post = vi.spyOn(apiClient, "post").mockResolvedValue({ data: {} });
    openPage(EmployeeRole.Employee, {
      "/legalappointments/mine": [appointment("mine", "Me Myself", LegalAppointmentStatus.Pending)],
    });

    const letter = new File(["%PDF"], "letter.pdf", { type: "application/pdf" });
    await userEvent.upload(await screen.findByLabelText("Upload file"), letter);

    expect(await screen.findByText('"letter.pdf" uploaded.')).toBeInTheDocument();
    expect(post.mock.calls[0][0]).toBe(`/attachments/${AttachmentEntityType.LegalAppointment}/mine`);
  });

  it("are shown to the safety officer, with a request as well as with an active appointment", async () => {
    openPage(EmployeeRole.SafetyOfficer, {
      "/legalappointments/pending": [appointment("asked", "Sam Miner", LegalAppointmentStatus.Pending)],
      "/legalappointments/active": [appointment("active", "Pat Driller", LegalAppointmentStatus.Active)],
      [`/attachments/${AttachmentEntityType.LegalAppointment}/asked`]: [file("proposal.pdf")],
      [`/attachments/${AttachmentEntityType.LegalAppointment}/active`]: [file("signed.pdf")],
    });

    expect((await screen.findByText("proposal.pdf")).closest("ul")!.closest("li")).toHaveTextContent("Sam Miner");
    expect((await screen.findByText("signed.pdf")).closest("ul")!.closest("li")).toHaveTextContent("Pat Driller");
  });
});
