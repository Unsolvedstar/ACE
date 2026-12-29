import { fireEvent, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { StepForm } from "./StepForm";

interface FormProps {
  onSubmit: () => Promise<boolean>;
  problem?: () => string | null;
  isSubmitting?: boolean;
  error?: string;
}

function renderForm({ onSubmit, problem = () => null, isSubmitting = false, error }: FormProps) {
  return render(
    <StepForm
      steps={[
        { title: "Dates", content: <p>When?</p> },
        { title: "Reason", content: <input aria-label="Why?" />, validate: problem },
      ]}
      onSubmit={onSubmit}
      submitLabel="Send"
      submittingLabel="Sending..."
      isSubmitting={isSubmitting}
      error={error}
    />,
  );
}

const press = (name: string) => userEvent.click(screen.getByRole("button", { name }));

describe("StepForm", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("checks the last step too before it sends anything", async () => {
    const onSubmit = vi.fn(async () => true);
    const problem = vi.fn<() => string | null>(() => "Please give a reason.");
    renderForm({ onSubmit, problem });
    await press("Next");

    await press("Send");
    expect(screen.getByRole("alert")).toHaveTextContent("Please give a reason.");
    expect(onSubmit).not.toHaveBeenCalled();

    problem.mockReturnValue(null);
    await press("Send");
    expect(onSubmit).toHaveBeenCalledTimes(1);
  });

  it("isn't sent again by the Enter key while it is being sent", async () => {
    const onSubmit = vi.fn(async () => true);
    const { container } = renderForm({ onSubmit, isSubmitting: true });
    await press("Next");

    fireEvent.submit(container.querySelector("form")!);

    expect(onSubmit).not.toHaveBeenCalled();
  });

  it("starts again at its first step once it has been saved, but not if that didn't work", async () => {
    const onSubmit = vi.fn(async () => true).mockResolvedValueOnce(false);
    renderForm({ onSubmit });
    await press("Next");

    await press("Send");
    expect(screen.getByLabelText("Why?")).toBeInTheDocument();

    await press("Send");
    expect(await screen.findByText("When?")).toBeInTheDocument();
  });

  it("shows its message even if going back to the first step has moved it off the screen", async () => {
    const shown: Element[] = [];
    vi.spyOn(Element.prototype, "scrollIntoView").mockImplementation(function (this: Element) {
      shown.push(this);
    });
    renderForm({ onSubmit: async () => true, error: "Saved, but without its file." });
    await press("Next");
    shown.length = 0;

    await press("Send");

    expect(await screen.findByText("When?")).toBeInTheDocument();
    expect(shown).toEqual([screen.getByRole("alert")]);
  });
});
