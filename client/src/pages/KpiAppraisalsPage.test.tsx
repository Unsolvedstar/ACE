import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { apiClient } from "../api/client";
import { openPage } from "../test/pages";
import { EmployeeRole } from "../types/auth";
import { KpiAppraisalStatus, type KpiAppraisalDetailDto, type KpiAppraisalItemDto } from "../types/kpi";
import { KpiAppraisalsPage } from "./KpiAppraisalsPage";

const item = (id: string, description: string, checkpoint1Score: number | null = null): KpiAppraisalItemDto => ({
  id,
  categoryName: "Safety",
  subGroupLabel: null,
  description,
  displayOrder: 1,
  inPlace: null,
  ability: null,
  checkpoint1Score,
  checkpoint1Comment: null,
  checkpoint2Score: null,
  checkpoint2Comment: null,
  checkpoint3Score: null,
  checkpoint3Comment: null,
  checkpoint4Score: null,
  checkpoint4Comment: null,
  evaluation: null,
});

const appraisal = (id: string, employeeName: string): KpiAppraisalDetailDto => ({
  id,
  employeeId: `${id}-employee`,
  employeeName,
  employeeNumber: "M-1",
  designation: "Driller",
  periodLabel: "2026",
  inductionNumber: null,
  status: KpiAppraisalStatus.InProgress,
  checkpoint1Date: null,
  checkpoint2Date: null,
  checkpoint3Date: null,
  checkpoint4Date: null,
  blastingOfficerEmployeeId: "officer",
  blastingOfficerName: "Officer",
  blastingOfficerSignedAtUtc: null,
  blastingOfficerSignedByName: null,
  blastingEngineerEmployeeId: "engineer",
  blastingEngineerName: "Engineer",
  blastingEngineerSignedAtUtc: null,
  blastingEngineerSignedByName: null,
  createdAtUtc: "2026-12-01T08:00:00Z",
  finalizedAtUtc: null,
  overallScorePercent: null,
  categories: [],
  items: [item(`${id}-helmet`, "Wears a helmet", 2), item(`${id}-report`, "Reports hazards")],
});

const sam = appraisal("sam", "Sam Miner");
const pat = appraisal("pat", "Pat Driller");

describe("scoring appraisals", () => {
  let sent: [string, unknown][];

  beforeEach(async () => {
    sent = [];
    vi.spyOn(apiClient, "post").mockImplementation(async (url, body) => {
      sent.push([url, body]);
      return { data: sam };
    });
    openPage(<KpiAppraisalsPage />, EmployeeRole.LineManager, {
      "/kpi/appraisals/managed": [sam, pat].map((detail) => ({ ...detail, lastReviewedAtUtc: null, signedOffBy: [] })),
      "/kpi/appraisals/sam": sam,
      "/kpi/appraisals/pat": pat,
      "/account/signature": { hasSignature: true },
    });
    await userEvent.click((await screen.findAllByRole("button", { name: "Score" }))[0]);
    await screen.findByText(/^Score Sam Miner/);
  });

  afterEach(() => {
    localStorage.clear();
    vi.restoreAllMocks();
  });

  const score = (description: string, value: number) =>
    within(screen.getByText(description).parentElement!).getByRole("button", { name: String(value) });
  const press = (name: string) => userEvent.click(screen.getByRole("button", { name }));

  it("keeps the scores of one review while someone looks at another, and only sends what they changed", async () => {
    await userEvent.click(score("Reports hazards", 3));
    await press("Review 2");
    await userEvent.click(score("Wears a helmet", 1));
    await press("Review 1");
    expect(score("Reports hazards", 3)).toHaveAttribute("aria-pressed", "true");

    await press("Save scores");

    expect(await screen.findByText("The scores of Sam Miner were saved.")).toBeInTheDocument();
    expect(sent).toEqual([
      ["/kpi/appraisals/sam/scores", { checkpointNumber: 1, items: [{ itemId: "sam-report", score: 3 }] }],
      ["/kpi/appraisals/sam/scores", { checkpointNumber: 2, items: [{ itemId: "sam-helmet", score: 1 }] }],
    ]);
  });

  it("can take a score back", async () => {
    await userEvent.click(score("Wears a helmet", 2));
    await press("Save scores");

    await screen.findByText("The scores of Sam Miner were saved.");
    expect(sent).toEqual([
      ["/kpi/appraisals/sam/scores", { checkpointNumber: 1, items: [{ itemId: "sam-helmet", score: null }] }],
    ]);
  });

  it("doesn't give what was filled in for one person to the next", async () => {
    await userEvent.click(score("Reports hazards", 3));

    await userEvent.click(screen.getAllByRole("button", { name: "Score" })[1]);
    await screen.findByText(/^Score Pat Driller/);

    expect(score("Reports hazards", 3)).toHaveAttribute("aria-pressed", "false");
  });
});
