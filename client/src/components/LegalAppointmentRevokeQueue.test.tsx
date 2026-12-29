import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { LegalAppointmentRevokeQueue } from "./LegalAppointmentRevokeQueue";
import { LegalAppointmentStatus, LegalAppointmentType, type LegalAppointmentDto } from "../types/legalAppointment";

vi.mock("./AttachmentsPanel", () => ({ AttachmentsPanel: () => null }));
vi.mock("./AcknowledgmentPanel", () => ({ AcknowledgmentPanel: () => null }));

const appointment: LegalAppointmentDto = {
  id: "appointment-1",
  employeeId: "employee-1",
  employeeName: "Sam Miner",
  appointmentType: LegalAppointmentType.SiteManager,
  appointedBy: "J. Smith",
  description: "Overall control of the mine",
  validFrom: "2024-01-01",
  validTo: "2024-12-31",
  status: LegalAppointmentStatus.Expired,
  createdAtUtc: "2024-01-01T08:00:00Z",
  reviewedAtUtc: "2024-01-02T08:00:00Z",
  rejectionReason: null,
  revokedAtUtc: null,
  revokedNotes: null,
};

describe("LegalAppointmentRevokeQueue", () => {
  it("marks an appointment past its end date as expired instead of active", () => {
    render(<LegalAppointmentRevokeQueue items={[appointment]} isBusy={false} canManage onRevoke={async () => true} />);

    expect(screen.getByText("Expired")).toHaveClass("text-red-800");
    expect(screen.queryByText("Active")).not.toBeInTheDocument();
  });

  it("asks before it revokes an appointment, because that can't be undone", async () => {
    const onRevoke = vi.fn(async () => true);
    render(<LegalAppointmentRevokeQueue items={[appointment]} isBusy={false} canManage onRevoke={onRevoke} />);

    await userEvent.click(screen.getByRole("button", { name: "Revoke" }));
    await userEvent.click(screen.getByRole("button", { name: "Cancel" }));
    expect(onRevoke).not.toHaveBeenCalled();

    await userEvent.click(screen.getByRole("button", { name: "Revoke" }));
    await userEvent.click(screen.getAllByRole("button", { name: "Revoke" }).at(-1)!);
    expect(onRevoke).toHaveBeenCalledWith("appointment-1");
  });
});
