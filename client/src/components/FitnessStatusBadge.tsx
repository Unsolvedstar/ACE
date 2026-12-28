import { Badge, type BadgeTone } from "./Badge";
import { FitnessStatus, FitnessStatusLabels } from "../types/medical";

const toneByStatus: Record<FitnessStatus, BadgeTone> = {
  [FitnessStatus.Fit]: "emerald",
  [FitnessStatus.FitWithRestrictions]: "amber",
  [FitnessStatus.Unfit]: "red",
  [FitnessStatus.Pending]: "amber",
};

export function FitnessStatusBadge({ status, isExpired }: { status: FitnessStatus; isExpired: boolean }) {
  // Once a medical runs out the person is no longer cleared, whatever the result was at the time.
  // "Unfit" and "Pending" never cleared them, so those still say more than "Expired" would.
  const wasCleared = status === FitnessStatus.Fit || status === FitnessStatus.FitWithRestrictions;
  if (isExpired && wasCleared) return <Badge label="Expired" tone="red" />;

  return <Badge label={FitnessStatusLabels[status]} tone={toneByStatus[status]} />;
}
