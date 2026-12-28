import { formatDateTime } from "../lib/format";
import { IncidentStatus, type IncidentReviewStepDto } from "../types/incident";

const stepLabels: Record<IncidentStatus, string> = {
  [IncidentStatus.Reported]: "Reported",
  [IncidentStatus.UnderInvestigation]: "Investigation started",
  [IncidentStatus.Closed]: "Closed",
};

/** Every step a reviewer has taken on an incident, oldest first, with whatever they wrote at the time. */
export function IncidentReviewHistory({ steps }: { steps: IncidentReviewStepDto[] }) {
  if (steps.length === 0) return null;

  return (
    <ol aria-label="Review history" className="mt-1.5 flex flex-col gap-1.5 border-l-2 border-slate-200 pl-3 text-xs text-slate-500">
      {steps.map((step) => (
        <li key={`${step.status}-${step.reviewedAtUtc}`}>
          <p>
            <span className="font-medium">
              {stepLabels[step.status]} by {step.reviewerName}
            </span>{" "}
            · {formatDateTime(step.reviewedAtUtc)}
          </p>
          {step.notes && <p className="text-slate-600">{step.notes}</p>}
        </li>
      ))}
    </ol>
  );
}
