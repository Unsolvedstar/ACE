import { render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ErrorBoundary } from "./ErrorBoundary";

function BrokenPage(): never {
  throw new Error("Deliberate test error.");
}

describe("ErrorBoundary", () => {
  // React writes every error that it catches to the console.
  beforeEach(() => void vi.spyOn(console, "error").mockImplementation(() => {}));
  afterEach(() => vi.restoreAllMocks());

  it("says that a page broke, and leaves the rest of the screen as it is", () => {
    render(
      <>
        <nav>Menu</nav>
        <ErrorBoundary>
          <BrokenPage />
        </ErrorBoundary>
      </>,
    );

    expect(screen.getByRole("alert")).toHaveTextContent("this page can't be shown");
    expect(screen.getByText("Menu")).toBeInTheDocument();
  });

  it("shows the next page, whether that one works or not", () => {
    const open = (address: string, page: React.ReactNode) => <ErrorBoundary resetKey={address}>{page}</ErrorBoundary>;
    const { rerender } = render(open("/leave", <BrokenPage />));

    rerender(open("/incidents", <p>Incidents</p>));
    expect(screen.getByText("Incidents")).toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();

    rerender(open("/medical", <BrokenPage />));
    expect(screen.getByRole("alert")).toBeInTheDocument();
  });
});
