import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { ConfirmDialog } from "./ConfirmDialog";
import { Dialog } from "./Dialog";

describe("windows over the page", () => {
  const title = "Remove it?";

  // A card moves a little while the mouse is over it. A window inside it would be placed in the card, not on the screen.
  it.each([
    ["a question", () => <ConfirmDialog title={title} message="For good." onConfirm={() => {}} onCancel={() => {}} />],
    ["a form", () => <Dialog title={title}>Why?</Dialog>],
  ])("aren't placed inside the card that opens them: %s", (_, Window) => {
    render(
      <div data-testid="card">
        <Window />
      </div>,
    );

    expect(screen.getByRole("heading", { name: title })).toBeInTheDocument();
    expect(screen.getByTestId("card")).toBeEmptyDOMElement();
  });
});
