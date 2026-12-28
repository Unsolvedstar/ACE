import { render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { describe, expect, it, vi } from "vitest";
import { AppShell } from "./AppShell";

// These all fetch on mount and aren't what is being tested here.
vi.mock("../NotificationBell", () => ({ NotificationBell: () => null }));
vi.mock("../MailDropdown", () => ({ MailDropdown: () => null }));
vi.mock("../ProfileDropdown", () => ({ ProfileDropdown: () => null }));
vi.mock("../PolicyAcknowledgmentPopup", () => ({ PolicyAcknowledgmentPopup: () => null }));
vi.mock("./Dock", () => ({ Dock: () => null }));
vi.mock("./Launcher", () => ({ Launcher: () => null }));

describe("AppShell", () => {
  it("doesn't offer an SOS button while there is no emergency screen behind it", () => {
    render(
      <MemoryRouter initialEntries={["/"]}>
        <Routes>
          <Route element={<AppShell />}>
            <Route index element={<p>Page content</p>} />
          </Route>
        </Routes>
      </MemoryRouter>,
    );

    expect(screen.getByText("Page content")).toBeInTheDocument();
    expect(screen.queryByText(/sos/i)).not.toBeInTheDocument();
    expect(screen.queryByLabelText(/sos|emergency/i)).not.toBeInTheDocument();
  });
});
