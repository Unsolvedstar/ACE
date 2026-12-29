import { render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { IncidentReviewQueue } from "./IncidentReviewQueue";
import { IncidentSeverity, IncidentStatus, type IncidentReportDto } from "../types/incident";

vi.mock("./AttachmentsPanel", () => ({ AttachmentsPanel: () => null }));

const incident: IncidentReportDto = {
  id: "incident-1",
  employeeId: "employee-1",
  employeeName: "Sam Miner",
  title: "Loose handrail",
  description: "Handrail on level 2 is loose.",
  severity: IncidentSeverity.High,
  location: "Crusher house",
  occurredAtUtc: "2026-10-01T08:00:00Z",
  status: IncidentStatus.Closed,
  createdAtUtc: "2026-10-01T08:05:00Z",
  reviewedAtUtc: "2026-10-03T09:00:00Z",
  reviewNotes: "Bracket re-welded.",
  reviewHistory: [
    {
      status: IncidentStatus.UnderInvestigation,
      reviewerName: "Thabo Safety",
      reviewedAtUtc: "2026-10-02T09:00:00Z",
      notes: "Two bolts had sheared.",
    },
    { status: IncidentStatus.Closed, reviewerName: "Naledi HR", reviewedAtUtc: "2026-10-03T09:00:00Z", notes: "Bracket re-welded." },
  ],
};

function renderQueue(item: IncidentReportDto) {
  render(<IncidentReviewQueue items={[item]} isBusy={false} canManage onAdvance={async () => true} />);
}

describe("IncidentReviewQueue", () => {
  it("still shows the investigation notes after the incident has been closed with other notes", () => {
    renderQueue(incident);

    const steps = within(screen.getByRole("list", { name: "Review history" })).getAllByRole("listitem");
    expect(steps).toHaveLength(2);
    expect(steps[0]).toHaveTextContent("Investigation started by Thabo Safety");
    expect(steps[0]).toHaveTextContent("Two bolts had sheared.");
    expect(steps[1]).toHaveTextContent("Closed by Naledi HR");
    expect(steps[1]).toHaveTextContent("Bracket re-welded.");
  });

  it("shows no history for an incident nobody has reviewed yet", () => {
    renderQueue({ ...incident, status: IncidentStatus.Reported, reviewedAtUtc: null, reviewNotes: null, reviewHistory: [] });

    expect(screen.queryByRole("list", { name: "Review history" })).not.toBeInTheDocument();
  });
});
