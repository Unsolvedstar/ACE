import axios, { AxiosError, type InternalAxiosRequestConfig } from "axios";
import type { AuthResponse } from "../types/auth";

export const TOKEN_STORAGE_KEY = "acmehr.accessToken";
export const REFRESH_TOKEN_STORAGE_KEY = "acmehr.refreshToken";
export const SESSION_STORAGE_KEY = "acmehr.session";
export const SESSION_EXPIRED_EVENT = "auth:session-expired";
export const SESSION_CHANGED_EVENT = "auth:session-changed";

export type Session = Pick<AuthResponse, "employeeId" | "fullName" | "role" | "expiresAtUtc">;

export function readStoredSession(): Session | null {
  const raw = localStorage.getItem(SESSION_STORAGE_KEY);
  if (!raw) return null;
  try {
    return JSON.parse(raw) as Session;
  } catch {
    return null;
  }
}

// Tells a request that took too long from one that the page itself gave up on.
const transitional = { ...axios.defaults.transitional, clarifyTimeoutError: true };

// VITE_API_BASE_URL lets the built frontend point at an API hosted on a different
// origin (e.g. a separately deployed Render service). Falls back to the relative
// "/api" path used by the Vite dev server proxy and the docker-compose nginx setup,
// where the frontend and API share an origin.
export const apiClient = axios.create({
  baseURL: import.meta.env.VITE_API_BASE_URL || "/api",
  transitional,
});

type RequestConfig = InternalAxiosRequestConfig & { _session?: string | null; _retry?: boolean };

// Who is signed in, for all tabs of the browser alike. It is different for every sign-in, because it includes
// when that one expires. Their name and role aren't part of it: those can change while they are signed in.
function currentSession(): string | null {
  const session = readStoredSession();
  return session && `${session.employeeId} ${session.expiresAtUtc}`;
}

// HR may have given them another role since they signed in. The time that the first access token expires stays as
// it was, because it is what tells one sign-in from another.
function updateStoredSession({ fullName, role }: AuthResponse) {
  const session = readStoredSession();
  if (!session || (session.fullName === fullName && session.role === role)) return;
  localStorage.setItem(SESSION_STORAGE_KEY, JSON.stringify({ ...session, fullName, role }));
  window.dispatchEvent(new Event(SESSION_CHANGED_EVENT));
}

// Computers get shared, and an answer can still be on its way when the next person is already signed in. The
// stored tokens are theirs by then. To the caller this is the same as getting no answer: there was nothing
// wrong with the request itself.
function checkSameSession(session: string | null | undefined) {
  if (session !== currentSession()) throw new axios.CanceledError("Signed out before this was finished.");
}

// How long to wait for an answer. A connection can die without saying so, and then there never is one.
const LOADING_TIMEOUT_MS = 30_000;
// If this runs out, nobody knows whether it was saved, so it gets a while longer.
const SAVING_TIMEOUT_MS = 60_000;
// Enough for the largest file over a slow connection.
const FILE_TIMEOUT_MS = 5 * 60_000;

function defaultTimeout(config: InternalAxiosRequestConfig): number {
  if (config.data instanceof FormData || config.responseType === "blob") return FILE_TIMEOUT_MS;
  return config.method === "get" ? LOADING_TIMEOUT_MS : SAVING_TIMEOUT_MS;
}

apiClient.interceptors.request.use((config: RequestConfig) => {
  config.timeout ||= defaultTimeout(config);
  config._session = currentSession();
  const token = localStorage.getItem(TOKEN_STORAGE_KEY);
  if (token) {
    config.headers.Authorization = `Bearer ${token}`;
  }
  return config;
});

// The renewal that is under way, if any. Requests that find the access token expired at the same
// moment share it: a refresh token is for one renewal only. The server makes an exception for a few
// minutes, but that is for when its reply got lost.
let renewal: Promise<boolean> | null = null;

// Everything that needs the new tokens waits for the renewal, so it can't be left to wait for a
// connection that has died without saying so.
const RENEWAL_TIMEOUT_MS = 15_000;

function renewSession(): Promise<boolean> {
  renewal ??= requestNewTokens().finally(() => {
    renewal = null;
  });
  return renewal;
}

// False means the session is over and the user has to sign in again. If the server couldn't be reached
// or was too busy, the session isn't over: this throws, and the request fails as it does when offline.
async function requestNewTokens(): Promise<boolean> {
  const session = currentSession();
  const refreshToken = localStorage.getItem(REFRESH_TOKEN_STORAGE_KEY);
  if (refreshToken) {
    try {
      const { data } = await axios.post<AuthResponse>(
        `${apiClient.defaults.baseURL}/auth/refresh`,
        { refreshToken },
        { timeout: RENEWAL_TIMEOUT_MS, transitional },
      );
      checkSameSession(session);
      localStorage.setItem(TOKEN_STORAGE_KEY, data.accessToken);
      localStorage.setItem(REFRESH_TOKEN_STORAGE_KEY, data.refreshToken);
      updateStoredSession(data);
      return true;
    } catch (error) {
      if (isTemporaryFailure(error)) throw error;
      // The server refused. Handled below, the same as having no refresh token at all.
    }
  }
  checkSameSession(session);
  window.dispatchEvent(new Event(SESSION_EXPIRED_EVENT));
  return false;
}

// True if there was no answer, or only word that the server is busy or down, so that the same request
// may well work later.
function isTemporaryFailure(error: unknown): boolean {
  if (!axios.isAxiosError(error)) return false;
  const status = error.response?.status;
  return status === undefined || status === 408 || status === 429 || status >= 500;
}

// True if the server looked at this and turned it down, so that asking again won't help. Being signed out (401)
// says nothing about what was asked.
export function isRefusal(error: unknown): boolean {
  return axios.isAxiosError(error) && !isTemporaryFailure(error) && error.response?.status !== 401;
}

apiClient.interceptors.response.use(
  (response) => {
    // If someone else has signed in since, the page that asked for this is gone. But it may still have more
    // to send, such as the file that goes with a new policy, and that would go out in their name.
    const { _session } = response.config as RequestConfig;
    if (_session && currentSession()) checkSameSession(_session);
    return response;
  },
  async (error) => {
    await readErrorFromFile(error);
    const originalRequest = error.config as RequestConfig | undefined;

    const isAuthEndpoint = originalRequest?.url?.startsWith("/auth/");
    if (!axios.isAxiosError(error) || error.response?.status !== 401 || !originalRequest || originalRequest._retry || isAuthEndpoint) {
      return Promise.reject(error);
    }

    // Otherwise it would be sent again in the name of the next person.
    checkSameSession(originalRequest._session);
    originalRequest._retry = true;

    if (!(await renewSession())) {
      return Promise.reject(error);
    }

    // Sends it again. The request interceptor above puts the new access token on it.
    return apiClient(originalRequest);
  },
);

// Whoever asks for a file also gets the reason why there is none as a file.
async function readErrorFromFile(error: unknown): Promise<void> {
  if (!axios.isAxiosError(error) || !(error.response?.data instanceof Blob)) return;
  try {
    error.response.data = JSON.parse(await error.response.data.text());
  } catch {
    // It doesn't say why.
  }
}

const STATUS_MESSAGES: Record<number, string> = {
  401: "Your session has expired. Please sign in again.",
  403: "You don't have permission to do that.",
  404: "That couldn't be found. It may have been removed.",
  413: "That file is too large. Files can be up to 10 MB.",
  429: "That was too many attempts. Please wait a minute and try again.",
};

function describeMissingAnswer(error: AxiosError): string | null {
  const isTimeout = error.code === AxiosError.ETIMEDOUT;
  if (!isTimeout && error.code !== AxiosError.ERR_NETWORK) return null;
  const { method, url } = error.config ?? {};
  // Only the answer may have been lost. Doing it again would then do it twice. If it was the session that couldn't
  // be renewed, the server had already turned down the request itself.
  const mayBeSaved = method !== "get" && !url?.includes("/auth/");
  const advice = mayBeSaved
    ? "It may have been saved all the same, so please check before you try again."
    : "Please check your connection and try again.";
  return `${isTimeout ? "The server is taking too long to answer." : "The server can't be reached."} ${advice}`;
}

export function extractErrorMessage(error: unknown): string {
  if (axios.isAxiosError(error)) {
    const errors = error.response?.data?.errors as string[] | Record<string, string[]> | undefined;
    if (Array.isArray(errors)) {
      if (errors.length) return errors.join(" ");
    } else if (errors && typeof errors === "object") {
      // ASP.NET Core's ValidationProblemDetails shape (from FluentValidation failures):
      // { errors: { [fieldName]: string[] } } rather than a flat array.
      const messages = Object.values(errors).flat();
      if (messages.length) return messages.join(" ");
    }
    const singleError = error.response?.data?.error as string | undefined;
    if (singleError) return singleError;
    if (error.response) {
      const { status } = error.response;
      if (status >= 500) return "Something went wrong on the server. Please try again in a minute.";
      return STATUS_MESSAGES[status] ?? "Something went wrong. Please try again.";
    }
    const missingAnswer = describeMissingAnswer(error);
    if (missingAnswer) return missingAnswer;
    // Written by this app itself, such as for a file that is too large to upload.
    if (error.message) return error.message;
  }
  return "Something went wrong. Please try again.";
}
