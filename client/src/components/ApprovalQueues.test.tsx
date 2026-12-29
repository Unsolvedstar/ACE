import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { ReactElement } from "react";
import { describe, expect, it, vi } from "vitest";
import { LeaveApprovalQueue } from "./LeaveApprovalQueue";
import { LegalAppointmentApprovalQueue } from "./LegalAppointmentApprovalQueue";
import { PpeApprovalQueue } from "./PpeApprovalQueue";
import { ShiftApprovalQueue } from "./ShiftApprovalQueue";
import { LeaveRequestStatus, LeaveType, type LeaveRequestDto } from "../types/leave";
import { LegalAppointmentStatus, LegalAppointmentType, type LegalAppointmentDto } from "../types/legalAppointment";
import { PpeItemType, PpeRequestStatus, type PpeRequestDto } from "../types/ppe";
import { ShiftRequestStatus, ShiftType, type ShiftChangeRequestDto } from "../types/workShift";

vi.mock("./AttachmentsPanel", () => ({ AttachmentsPanel: () => null }));
vi.mock("./AcknowledgmentPanel", () => ({ AcknowledgmentPanel: () => null }));

const ME = "reviewer-1";
const people = [
  { id: "mine", employeeId: ME, employeeName: "Me Myself" },
  { id: "theirs", employeeId: "employee-2", employeeName: "Sam Miner" },
];
const noop = async () => true;

const leave: LeaveRequestDto[] = people.map((person) => ({
  ...person,
  leaveType: LeaveType.Annual,
  startDate: "2027-01-04",
  endDate: "2027-01-08",
  daysRequested: 5,
  reason: "Holiday",
  contactNumber: "0820000000",
  status: LeaveRequestStatus.PendingLineManagerApproval,
  createdAtUtc: "2026-12-01T08:00:00Z",
  lineManagerReviewedAtUtc: null,
  hrReviewedAtUtc: null,
  rejectionReason: null,
  isDirectReport: false,
}));

const shifts: ShiftChangeRequestDto[] = people.map((person) => ({
  ...person,
  requestedShiftDate: "2027-01-04",
  requestedShiftType: ShiftType.Night,
  reason: "Family",
  comments: null,
  status: ShiftRequestStatus.PendingLineManagerApproval,
  createdAtUtc: "2026-12-01T08:00:00Z",
  lineManagerReviewedAtUtc: null,
  hrReviewedAtUtc: null,
  rejectionReason: null,
  isDirectReport: false,
}));

const ppe: PpeRequestDto[] = people.map((person) => ({
  ...person,
  itemType: PpeItemType.Gloves,
  size: "L",
  quantity: 1,
  reason: "Torn",
  status: PpeRequestStatus.Pending,
  createdAtUtc: "2026-12-01T08:00:00Z",
  reviewedAtUtc: null,
  rejectionReason: null,
  issuedAtUtc: null,
}));

const appointments: LegalAppointmentDto[] = people.map((person) => ({
  ...person,
  appointmentType: LegalAppointmentType.SiteManager,
  appointedBy: "J. Smith",
  description: "Overall control",
  validFrom: "2027-01-01",
  validTo: "2027-12-31",
  status: LegalAppointmentStatus.Pending,
  createdAtUtc: "2026-12-01T08:00:00Z",
  reviewedAtUtc: null,
  rejectionReason: null,
  revokedAtUtc: null,
  revokedNotes: null,
}));

type OnReject = (id: string, reason: string) => Promise<boolean>;

const queues: { name: string; queue: (onReject?: OnReject) => ReactElement }[] = [
  {
    name: "leave",
    queue: (onReject = noop) => (
      <LeaveApprovalQueue
        title="Leave"
        items={leave}
        isBusy={false}
        hasSavedSignature
        currentEmployeeId={ME}
        onApprove={noop}
        onReject={onReject}
      />
    ),
  },
  {
    name: "shift",
    queue: (onReject = noop) => (
      <ShiftApprovalQueue
        title="Shifts"
        items={shifts}
        isBusy={false}
        currentEmployeeId={ME}
        onApprove={noop}
        onReject={onReject}
      />
    ),
  },
  {
    name: "PPE",
    queue: (onReject = noop) => (
      <PpeApprovalQueue items={ppe} isBusy={false} canManage currentEmployeeId={ME} onApprove={noop} onReject={onReject} />
    ),
  },
  {
    name: "legal appointment",
    queue: (onReject = noop) => (
      <LegalAppointmentApprovalQueue
        items={appointments}
        isBusy={false}
        canManage
        currentEmployeeId={ME}
        onApprove={noop}
        onReject={onReject}
      />
    ),
  },
];

describe("approval queues", () => {
  it.each(queues)("the $name queue lets you review everyone's requests except your own", ({ queue }) => {
    render(queue());
    const [mine, theirs] = screen.getAllByRole("listitem");

    expect(within(mine).queryByRole("button", { name: /approve|reject/i })).not.toBeInTheDocument();
    expect(within(mine).getByText(/someone else has to review it/i)).toBeInTheDocument();

    expect(within(theirs).getByRole("button", { name: "Approve" })).toBeEnabled();
    expect(within(theirs).getByRole("button", { name: "Reject" })).toBeEnabled();
    expect(within(theirs).queryByText(/someone else has to review it/i)).not.toBeInTheDocument();
  });

  it.each(queues)("the $name queue keeps the reason that was typed until the rejection has been saved", async ({ queue }) => {
    const onReject = vi.fn<OnReject>(async () => true).mockResolvedValueOnce(false);
    render(queue(onReject));
    await userEvent.click(screen.getByRole("button", { name: "Reject" }));
    await userEvent.type(screen.getByPlaceholderText(/^Reason/), "Too late");

    await userEvent.click(screen.getByRole("button", { name: "Confirm reject" }));
    expect(screen.getByPlaceholderText(/^Reason/)).toHaveValue("Too late");

    await userEvent.click(screen.getByRole("button", { name: "Confirm reject" }));
    expect(screen.queryByPlaceholderText(/^Reason/)).not.toBeInTheDocument();
    expect(onReject).toHaveBeenLastCalledWith("theirs", "Too late");
  });

  it("shows nothing to act on for someone who can only look at the queue", () => {
    render(<PpeApprovalQueue items={ppe} isBusy={false} canManage={false} currentEmployeeId={ME} onApprove={noop} onReject={noop} />);

    expect(screen.queryByRole("button")).not.toBeInTheDocument();
    expect(screen.queryByText(/someone else has to review it/i)).not.toBeInTheDocument();
  });
});
