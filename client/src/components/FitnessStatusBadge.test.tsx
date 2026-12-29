import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { FitnessStatusBadge } from "./FitnessStatusBadge";
import { FitnessStatus } from "../types/medical";

describe("FitnessStatusBadge", () => {
  it.each([FitnessStatus.Fit, FitnessStatus.FitWithRestrictions])("shows a lapsed clearance (%s) as expired, in red", (status) => {
    render(<FitnessStatusBadge status={status} isExpired />);

    expect(screen.getByText("Expired")).toHaveClass("text-red-800");
    expect(screen.queryByText(/fit/i)).not.toBeInTheDocument();
  });

  it("shows a current medical as it was recorded", () => {
    render(<FitnessStatusBadge status={FitnessStatus.Fit} isExpired={false} />);

    expect(screen.getByText("Fit")).toHaveClass("text-emerald-800");
  });

  it("keeps saying Unfit after the date has passed, since that is the stronger warning", () => {
    render(<FitnessStatusBadge status={FitnessStatus.Unfit} isExpired />);

    expect(screen.getByText("Unfit")).toBeInTheDocument();
  });
});
