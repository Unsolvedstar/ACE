import { useEffect, useMemo, useRef, useState } from "react";
import { setKpiItemFlags, submitKpiCheckpointScores } from "../api/kpi";
import { extractErrorMessage } from "../api/client";
import { StepForm, type WizardStep } from "./StepForm";
import { useToast } from "./ToastProvider";
import { formatDate } from "../lib/format";
import { KpiAppraisalStatus, type KpiAppraisalDetailDto, type KpiAppraisalItemDto } from "../types/kpi";

interface ScoreEntry {
  score: number | null;
  comment: string;
}

interface FlagEntry {
  inPlace: boolean | null;
  ability: boolean | null;
}

const CHECKPOINTS = [1, 2, 3, 4];

const scoreChipColor: Record<number, string> = {
  1: "bg-red-600 text-white border-red-600",
  2: "bg-amber-500 text-white border-amber-500",
  3: "bg-emerald-500 text-white border-emerald-500",
};

function checkpointField(item: KpiAppraisalItemDto, checkpoint: number): { score: number | null; comment: string | null } {
  switch (checkpoint) {
    case 1:
      return { score: item.checkpoint1Score, comment: item.checkpoint1Comment };
    case 2:
      return { score: item.checkpoint2Score, comment: item.checkpoint2Comment };
    case 3:
      return { score: item.checkpoint3Score, comment: item.checkpoint3Comment };
    default:
      return { score: item.checkpoint4Score, comment: item.checkpoint4Comment };
  }
}

function checkpointDate(appraisal: KpiAppraisalDetailDto, checkpoint: number): string | null {
  switch (checkpoint) {
    case 1:
      return appraisal.checkpoint1Date;
    case 2:
      return appraisal.checkpoint2Date;
    case 3:
      return appraisal.checkpoint3Date;
    default:
      return appraisal.checkpoint4Date;
  }
}

function buildScores(items: KpiAppraisalItemDto[], checkpoint: number): Record<string, ScoreEntry> {
  return Object.fromEntries(
    items.map((item) => {
      const { score, comment } = checkpointField(item, checkpoint);
      return [item.id, { score, comment: comment ?? "" }];
    }),
  );
}

function buildFlags(items: KpiAppraisalItemDto[]): Record<string, FlagEntry> {
  return Object.fromEntries(items.map((item) => [item.id, { inPlace: item.inPlace, ability: item.ability }]));
}

interface KpiScoreEntryPanelProps {
  appraisal: KpiAppraisalDetailDto;
  onSaved: (updated: KpiAppraisalDetailDto) => void;
  onCancel: () => void;
}

/** Give this the appraisal's id as its key: what has been filled in so far belongs to that appraisal only. */
export function KpiScoreEntryPanel({ appraisal, onSaved, onCancel }: KpiScoreEntryPanelProps) {
  const { showSuccess } = useToast();
  const [checkpoint, setCheckpoint] = useState(1);
  // Of all reviews, so that looking at another one doesn't throw away what hasn't been saved yet.
  const [scoresByCheckpoint, setScoresByCheckpoint] = useState(() =>
    Object.fromEntries(CHECKPOINTS.map((cp) => [cp, buildScores(appraisal.items, cp)])),
  );
  const [flags, setFlags] = useState(() => buildFlags(appraisal.items));
  const [error, setError] = useState<string | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const panelRef = useRef<HTMLDivElement>(null);

  // It opens above the list, which can be far away from the button that was clicked.
  useEffect(() => {
    panelRef.current?.scrollIntoView({ behavior: "smooth", block: "start" });
  }, []);

  const scores = scoresByCheckpoint[checkpoint];

  function changeScore(itemId: string, change: Partial<ScoreEntry>) {
    setScoresByCheckpoint((prev) => ({
      ...prev,
      [checkpoint]: { ...prev[checkpoint], [itemId]: { ...prev[checkpoint][itemId], ...change } },
    }));
  }

  const categories = useMemo(() => {
    const order: string[] = [];
    const byCategory = new Map<string, KpiAppraisalItemDto[]>();
    for (const item of appraisal.items) {
      if (!byCategory.has(item.categoryName)) {
        byCategory.set(item.categoryName, []);
        order.push(item.categoryName);
      }
      byCategory.get(item.categoryName)!.push(item);
    }
    return order.map((name) => ({ name, items: byCategory.get(name)! }));
  }, [appraisal.items]);

  async function handleSubmit() {
    setError(null);
    setIsSubmitting(true);
    try {
      // Only what was changed here: someone else may be filling in the rest.
      let updated = appraisal;
      for (const cp of CHECKPOINTS) {
        const saved = buildScores(appraisal.items, cp);
        const items = Object.entries(scoresByCheckpoint[cp])
          .filter(([id, entry]) => entry.score !== saved[id].score || entry.comment !== saved[id].comment)
          .map(([itemId, entry]) => ({ itemId, score: entry.score, comment: entry.comment || undefined }));
        if (items.length > 0) updated = await submitKpiCheckpointScores(appraisal.id, { checkpointNumber: cp, items });
      }

      const savedFlags = buildFlags(appraisal.items);
      const flagItems = Object.entries(flags)
        .filter(([id, entry]) => entry.inPlace !== savedFlags[id].inPlace || entry.ability !== savedFlags[id].ability)
        .map(([itemId, entry]) => ({ itemId, ...entry }));
      if (flagItems.length > 0) updated = await setKpiItemFlags(appraisal.id, { items: flagItems });

      showSuccess(`The scores of ${appraisal.employeeName} were saved.`);
      onSaved(updated);
    } catch (err) {
      setError(extractErrorMessage(err));
    } finally {
      setIsSubmitting(false);
    }
  }

  const date = checkpointDate(appraisal, checkpoint);

  const steps: WizardStep[] = categories.map((category) => ({
    title: category.name,
    content: <div className="flex flex-col gap-3">{renderItems(category.items, scores, changeScore, flags, setFlags)}</div>,
  }));

  return (
    <div
      ref={panelRef}
      className="scroll-my-4 rounded-2xl border border-slate-200 bg-white p-6 shadow-2xl backdrop-blur-md font-['Inter']"
    >
      <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
        <div>
          <h3 className="text-sm font-semibold text-slate-900">
            Score {appraisal.employeeName} — {appraisal.periodLabel}
          </h3>
          <p className="text-xs text-slate-500">{appraisal.designation}</p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <div className="flex overflow-hidden rounded-lg border border-slate-200">
            {CHECKPOINTS.map((cp) => (
              <button
                key={cp}
                type="button"
                aria-pressed={cp === checkpoint}
                onClick={() => setCheckpoint(cp)}
                className={`px-3 py-1.5 text-xs font-medium transition-colors ${
                  cp === checkpoint ? "bg-gold-600 text-white" : "bg-transparent text-slate-600 hover:bg-slate-50"
                }`}
              >
                Review {cp}
              </button>
            ))}
          </div>
          {date && <span className="text-xs text-slate-500">({formatDate(date)})</span>}
        </div>
      </div>

      {appraisal.status === KpiAppraisalStatus.PendingBlastingEngineerSignOff && (
        <p className="mb-4 rounded-lg bg-amber-50 px-3 py-2 text-xs text-amber-800">
          The Blasting Officer has already signed this. If you change anything, they will have to sign it again.
        </p>
      )}

      <StepForm
        theme="dark"
        steps={steps}
        onSubmit={handleSubmit}
        submitLabel="Save scores"
        submittingLabel="Saving..."
        isSubmitting={isSubmitting}
        error={error}
      />

      <button type="button" onClick={onCancel} className="mt-3 text-xs text-slate-500 hover:text-slate-600 hover:underline">
        Close
      </button>
    </div>
  );
}

function renderItems(
  items: KpiAppraisalItemDto[],
  scores: Record<string, ScoreEntry>,
  changeScore: (itemId: string, change: Partial<ScoreEntry>) => void,
  flags: Record<string, FlagEntry>,
  setFlags: React.Dispatch<React.SetStateAction<Record<string, FlagEntry>>>,
) {
  let previousSubGroup: string | null | undefined = undefined;
  const rows: React.ReactNode[] = [];

  for (const item of items) {
    if (item.subGroupLabel !== previousSubGroup) {
      previousSubGroup = item.subGroupLabel;
      if (item.subGroupLabel) {
        rows.push(
          <p key={`${item.id}-group`} className="mt-2 text-[10px] font-semibold uppercase tracking-wide text-slate-500">
            {item.subGroupLabel}
          </p>,
        );
      }
    }

    const scoreEntry = scores[item.id] ?? { score: null, comment: "" };
    const flagEntry = flags[item.id] ?? { inPlace: null, ability: null };

    rows.push(
      <div
        key={item.id}
        className="rounded-lg border border-slate-100 bg-slate-100 p-3 transition-colors hover:border-gold-500/40"
      >
        <p className="text-sm text-slate-800">{item.description}</p>
        <div className="mt-2 flex flex-wrap items-center gap-3">
          <div className="flex items-center gap-1">
            {[1, 2, 3].map((value) => (
              <button
                key={value}
                type="button"
                aria-pressed={scoreEntry.score === value}
                onClick={() => changeScore(item.id, { score: scoreEntry.score === value ? null : value })}
                className={`flex h-6 w-6 items-center justify-center rounded-full border text-[11px] font-semibold transition-colors ${
                  scoreEntry.score === value ? scoreChipColor[value] : "border-slate-300 bg-slate-50 text-slate-500 hover:border-gold-500/40"
                }`}
              >
                {value}
              </button>
            ))}
          </div>
          <input
            type="text"
            placeholder="Comment (optional)"
            value={scoreEntry.comment}
            onChange={(e) => changeScore(item.id, { comment: e.target.value })}
            className="min-w-[180px] flex-1 rounded-lg border border-slate-200 bg-slate-50 px-2 py-1 text-xs text-slate-900 placeholder:text-slate-400 focus:border-gold-500 focus:outline-none"
          />
          <button
            type="button"
            onClick={() => setFlags((prev) => ({ ...prev, [item.id]: { ...flagEntry, inPlace: !flagEntry.inPlace } }))}
            className={`rounded-full border px-2 py-0.5 text-[10px] font-medium transition-colors ${
              flagEntry.inPlace
                ? "border-gold-600 bg-gold-500/10 text-gold-700"
                : "border-slate-300 bg-slate-50 text-slate-500 hover:border-slate-400"
            }`}
          >
            In place
          </button>
          <button
            type="button"
            onClick={() => setFlags((prev) => ({ ...prev, [item.id]: { ...flagEntry, ability: !flagEntry.ability } }))}
            className={`rounded-full border px-2 py-0.5 text-[10px] font-medium transition-colors ${
              flagEntry.ability
                ? "border-gold-600 bg-gold-500/10 text-gold-700"
                : "border-slate-300 bg-slate-50 text-slate-500 hover:border-slate-400"
            }`}
          >
            Ability
          </button>
        </div>
      </div>,
    );
  }

  return rows;
}
