import { act, render, renderHook, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { apiClient, SESSION_CHANGED_EVENT, SESSION_STORAGE_KEY } from "../api/client";
import { ProtectedRoute } from "../components/ProtectedRoute";
import { ToastProvider } from "../components/ToastProvider";
import { AuthProvider, useAuth } from "./AuthContext";

function ReportForm() {
  const { session } = useAuth();
  return (
    <label>
      Report by {session?.fullName}
      <input />
    </label>
  );
}

// The browser tells every tab about a change to what is stored, except the one that made it.
function inAnotherTab(change: () => void, key: string | null = SESSION_STORAGE_KEY) {
  change();
  act(() => {
    window.dispatchEvent(new StorageEvent("storage", { key }));
  });
}

function storeSession(employeeId: string, fullName: string, expiresAtUtc = "2026-12-28T10:00:00Z") {
  localStorage.setItem(SESSION_STORAGE_KEY, JSON.stringify({ employeeId, fullName, role: 0, expiresAtUtc }));
}

afterEach(() => localStorage.clear());

// The API client goes by this to tell whether an answer is still meant for the person who is signed in.
it("stores something different for every sign-in, and nothing after signing out", () => {
  vi.spyOn(apiClient, "post").mockResolvedValue({});
  const { result } = renderHook(() => useAuth(), {
    wrapper: ({ children }) => (
      <ToastProvider>
        <AuthProvider>{children}</AuthProvider>
      </ToastProvider>
    ),
  });
  const thabo = { employeeId: "1", fullName: "Thabo Mokoena", role: 0, accessToken: "a", refreshToken: "r" } as const;

  act(() => result.current.signIn({ ...thabo, expiresAtUtc: "2026-12-28T10:00:00Z" }));
  const first = localStorage.getItem(SESSION_STORAGE_KEY);
  act(() => result.current.signOut());
  expect(localStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
  act(() => result.current.signIn({ ...thabo, expiresAtUtc: "2026-12-28T10:00:01Z" }));

  expect(first).not.toBeNull();
  expect(localStorage.getItem(SESSION_STORAGE_KEY)).not.toBe(first);
});

it("follows a change to who is signed in, such as another role", () => {
  storeSession("1", "Thabo Mokoena");
  const { result } = renderHook(() => useAuth(), {
    wrapper: ({ children }) => (
      <ToastProvider>
        <AuthProvider>{children}</AuthProvider>
      </ToastProvider>
    ),
  });

  act(() => {
    storeSession("1", "Thabo Mokoena-Dube");
    window.dispatchEvent(new Event(SESSION_CHANGED_EVENT));
  });

  expect(result.current.session?.fullName).toBe("Thabo Mokoena-Dube");
});

describe("a tab that is left open", () => {
  beforeEach(async () => {
    storeSession("1", "Thabo Mokoena");
    render(
      <MemoryRouter initialEntries={["/incidents"]}>
        <ToastProvider>
          <AuthProvider>
            <Routes>
              <Route path="/login" element={<p>Login page</p>} />
              <Route element={<ProtectedRoute />}>
                <Route path="/incidents" element={<ReportForm />} />
              </Route>
            </Routes>
          </AuthProvider>
        </ToastProvider>
      </MemoryRouter>,
    );
    await userEvent.type(screen.getByLabelText("Report by Thabo Mokoena"), "Loose rock");
  });

  it.each([
    ["they sign out", () => localStorage.removeItem(SESSION_STORAGE_KEY), SESSION_STORAGE_KEY],
    ["the browser's stored data is cleared", () => localStorage.clear(), null],
  ])("goes to the login page when %s in another tab", (_, change, key) => {
    inAnotherTab(change, key);

    expect(screen.getByText("Login page")).toBeInTheDocument();
  });

  it("belongs to the next person once they sign in from another tab, with nothing left of the previous one's", () => {
    inAnotherTab(() => storeSession("2", "Lerato Dube"));

    expect(screen.getByLabelText("Report by Lerato Dube")).toHaveValue("");
  });

  it("keeps what was typed if the same person signs in again from another tab", () => {
    inAnotherTab(() => storeSession("1", "Thabo Mokoena", "2026-12-28T11:00:00Z"));

    expect(screen.getByLabelText("Report by Thabo Mokoena")).toHaveValue("Loose rock");
  });
});
