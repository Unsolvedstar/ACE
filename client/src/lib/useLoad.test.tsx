import { act, render, renderHook, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { EmptyNote, LoadStatus } from "../components/LoadStatus";
import { noConnection } from "../test/pages";
import { useLoad } from "./useLoad";

function List({ load }: { load: () => Promise<unknown> }) {
  return (
    <LoadStatus state={useLoad(load)}>
      <EmptyNote>No tasks yet.</EmptyNote>
    </LoadStatus>
  );
}

describe("useLoad", () => {
  it("lets a list say that it's empty only once that is known", async () => {
    let finish = () => {};
    const load = vi.fn(() => new Promise<void>((resolve) => (finish = resolve)));
    render(<List load={load} />);
    expect(screen.getByText("Loading...")).toBeInTheDocument();

    await act(async () => finish());

    expect(screen.getByText("No tasks yet.")).toBeInTheDocument();
  });

  it("says why something couldn't be loaded, and tries again when asked to", async () => {
    const load = vi.fn(async () => {}).mockRejectedValueOnce(noConnection());
    render(<List load={load} />);

    expect(await screen.findByRole("alert")).toHaveTextContent("The server can't be reached.");
    expect(screen.queryByText("No tasks yet.")).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole("button", { name: "Try again" }));

    expect(await screen.findByText("No tasks yet.")).toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("keeps what is on the page if only loading it again fails", async () => {
    const load = vi.fn(async () => {}).mockResolvedValueOnce().mockRejectedValueOnce(noConnection());
    const { result } = renderHook(() => useLoad(load));
    await vi.waitFor(() => expect(result.current.status).toBe("loaded"));

    await act(() => result.current.reload());

    expect(result.current.status).toBe("loaded");
    expect(result.current.error).toMatch(/can't be reached/);
  });

  it("tells an answer to an earlier question from the one to the latest", async () => {
    const answers: Record<string, () => void> = {};
    const shown: string[] = [];
    const search = (term: string) => async (isCurrent: () => boolean) => {
      await new Promise<void>((resolve) => (answers[term] = resolve));
      if (isCurrent()) shown.push(term);
    };
    const { rerender, result } = renderHook(({ load }) => useLoad(load), { initialProps: { load: search("tha") } });
    rerender({ load: search("thabo") });

    await act(async () => answers.thabo());
    await act(async () => answers.tha());

    expect(shown).toEqual(["thabo"]);
    expect(result.current.isLoading).toBe(false);
  });

  it("waits until what it loads is needed", async () => {
    const load = vi.fn(async () => {});
    const { rerender } = renderHook(({ isOpen }) => useLoad(load, isOpen), { initialProps: { isOpen: false } });
    expect(load).not.toHaveBeenCalled();

    await act(async () => rerender({ isOpen: true }));

    expect(load).toHaveBeenCalledTimes(1);
  });
});
