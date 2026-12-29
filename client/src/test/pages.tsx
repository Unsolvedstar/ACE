import { render } from "@testing-library/react";
import { AxiosError, type InternalAxiosRequestConfig } from "axios";
import type { ReactElement } from "react";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import { apiClient, SESSION_STORAGE_KEY } from "../api/client";
import { AuthProvider } from "../auth/AuthContext";
import { ToastProvider } from "../components/ToastProvider";
import type { EmployeeRole } from "../types/auth";

/** Shows a page the way someone with this role sees it. `answers` has what the server answers for each address: data,
 * an error, or a function that makes one of these from the parameters. For everything else it has an empty list. */
export function openPage(page: ReactElement, role: EmployeeRole, answers: Record<string, unknown> = {}, address = "/") {
  const session = { employeeId: "me", fullName: "Me Myself", role, expiresAtUtc: "2027-01-01T08:00:00Z" };
  localStorage.setItem(SESSION_STORAGE_KEY, JSON.stringify(session));
  const get = vi.spyOn(apiClient, "get").mockImplementation(async (url, config) => {
    const found = answers[url] ?? [];
    const answer = typeof found === "function" ? found(config?.params) : found;
    if (answer instanceof Error) throw answer;
    return { data: answer };
  });
  render(
    <MemoryRouter initialEntries={[address]}>
      <ToastProvider>
        <AuthProvider>{page}</AuthProvider>
      </ToastProvider>
    </MemoryRouter>,
  );
  return get;
}

export function noConnection() {
  return new AxiosError("Network Error", AxiosError.ERR_NETWORK);
}

export function refusal(error: string) {
  const config = {} as InternalAxiosRequestConfig;
  const response = { status: 400, data: { error }, statusText: "", headers: {}, config };
  return new AxiosError("Request failed with status code 400", AxiosError.ERR_BAD_REQUEST, config, null, response);
}
