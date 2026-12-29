import { useEffect, useRef, useState, type FormEvent, type ReactNode } from "react";
import { Check } from "lucide-react";

export interface WizardStep {
  title: string;
  content: ReactNode;
  /** Return an error message to block advancing past this step, or null if valid. */
  validate?: () => string | null;
}

interface StepFormProps {
  steps: WizardStep[];
  /** Return true once everything has been saved and cleared: the form then goes back to its first step. */
  onSubmit: () => void | Promise<boolean | void>;
  submitLabel: string;
  submittingLabel: string;
  isSubmitting: boolean;
  submitDisabled?: boolean;
  error?: string | null;
  /** "dark" opts a single caller into the Collabrio-styled palette (KPI page only) without affecting any other caller, which all default to "light". */
  theme?: "light" | "dark";
}

const themeClasses = {
  light: {
    stepDone: "bg-gold-600 text-white",
    stepCurrent: "bg-gold-600 text-white ring-4 ring-gold-500/20",
    stepFuture: "bg-stone-100 text-stone-400",
    stepLabelDone: "text-slate-700",
    stepLabelFuture: "text-stone-400",
    connectorDone: "bg-gold-600",
    connectorFuture: "bg-stone-200",
    error: "text-red-600",
    backButton: "border border-slate-300 text-slate-700 hover:bg-slate-50",
    primaryButton: "bg-gold-600 text-white hover:bg-gold-500",
  },
  dark: {
    stepDone: "bg-gold-600 text-white",
    stepCurrent: "bg-gold-600 text-white ring-4 ring-gold-500/25",
    stepFuture: "bg-slate-100 text-slate-500",
    stepLabelDone: "text-slate-800",
    stepLabelFuture: "text-slate-500",
    connectorDone: "bg-gold-600",
    connectorFuture: "bg-slate-100",
    error: "text-red-600",
    backButton: "border border-slate-300 text-slate-700 hover:bg-slate-50",
    primaryButton: "bg-gold-600 text-white hover:bg-gold-500",
  },
} as const;

/**
 * Multi-step form shell used for every "create/submit a request" form with
 * enough fields to benefit from being split up.
 *
 * The primary action button stays type="button" at every step (never
 * type="submit") so its DOM node never changes shape between steps —
 * flipping a button's type while its own click is still being handled is a
 * known trap: Chromium can end up honoring the new type and submit the form
 * anyway. A separate, permanently type="submit" hidden button preserves
 * Enter-key submission without exposing that risk.
 */
export function StepForm({
  steps,
  onSubmit,
  submitLabel,
  submittingLabel,
  isSubmitting,
  submitDisabled,
  error,
  theme = "light",
}: StepFormProps) {
  const t = themeClasses[theme];
  const [step, setStep] = useState(0);
  const [stepError, setStepError] = useState<string | null>(null);
  const isLastStep = step === steps.length - 1;
  // On every step, because it can also be about what was saved just before the form was cleared.
  const message = stepError ?? error;
  const messageRef = useRef<HTMLParagraphElement>(null);

  // The first step can be much shorter than the last one, which may move the message off the screen.
  useEffect(() => {
    if (message) messageRef.current?.scrollIntoView({ block: "nearest" });
  }, [message, step]);

  // Goes to the first of these steps that isn't filled in properly, if there is one.
  function areValid(from: number, to: number): boolean {
    for (let i = from; i <= to; i += 1) {
      const validationError = steps[i].validate?.() ?? null;
      if (validationError) {
        setStep(i);
        setStepError(validationError);
        return false;
      }
    }
    setStepError(null);
    return true;
  }

  function goBack() {
    setStepError(null);
    setStep((s) => Math.max(s - 1, 0));
  }

  async function handlePrimaryAction() {
    if (!isLastStep) {
      if (areValid(step, step)) setStep(step + 1);
      return;
    }
    // The Enter key gets here even while the button is disabled.
    if (isSubmitting || submitDisabled) return;
    if (areValid(0, step) && (await onSubmit())) setStep(0);
  }

  function handleFormSubmit(event: FormEvent) {
    event.preventDefault();
    void handlePrimaryAction();
  }

  return (
    <form onSubmit={handleFormSubmit} className="flex flex-col gap-3">
      {steps.length > 1 && (
        <div className="mb-2 flex items-center">
          {steps.map((s, i) => (
            <div key={s.title} className="flex flex-1 items-center last:flex-initial">
              <div className="flex flex-col items-center gap-1.5">
                <div
                  className={`flex h-7 w-7 shrink-0 items-center justify-center rounded-full text-xs font-semibold transition-colors ${
                    i < step ? t.stepDone : i === step ? t.stepCurrent : t.stepFuture
                  }`}
                >
                  {i < step ? <Check className="h-3.5 w-3.5" /> : i + 1}
                </div>
                <span className={`whitespace-nowrap text-[10px] font-medium ${i <= step ? t.stepLabelDone : t.stepLabelFuture}`}>
                  {s.title}
                </span>
              </div>
              {i < steps.length - 1 && (
                <div className={`mx-2 h-0.5 flex-1 rounded-full ${i < step ? t.connectorDone : t.connectorFuture}`} />
              )}
            </div>
          ))}
        </div>
      )}

      {/* Always type="submit" (never toggled) so Enter-key presses in any
          field trigger form submission without exposing the button-type-
          flip bug the visible primary button avoids above. */}
      <button type="submit" className="hidden" aria-hidden="true" tabIndex={-1} />

      {steps[step].content}

      {message && (
        <p ref={messageRef} role="alert" className={`scroll-mb-28 scroll-mt-4 text-sm ${t.error}`}>
          {message}
        </p>
      )}

      <div className="mt-1 flex items-center gap-2">
        {step > 0 && (
          <button type="button" onClick={goBack} className={`rounded-md px-3 py-2 text-sm font-medium ${t.backButton}`}>
            Back
          </button>
        )}
        <button
          type="button"
          onClick={() => void handlePrimaryAction()}
          disabled={isLastStep && (isSubmitting || submitDisabled)}
          className={`w-fit rounded-md px-4 py-2 text-sm font-medium disabled:opacity-50 ${t.primaryButton}`}
        >
          {isLastStep ? (isSubmitting ? submittingLabel : submitLabel) : "Next"}
        </button>
      </div>
    </form>
  );
}
