import axios, { AxiosError, type InternalAxiosRequestConfig } from "axios";
import * as SecureStore from "expo-secure-store";

export const TOKEN_STORAGE_KEY = "acmehr.accessToken";
export const REFRESH_TOKEN_STORAGE_KEY = "acmehr.refreshToken";
export const SESSION_STORAGE_KEY = "acmehr.session";

// Ported from client/src/api/client.ts in the Acme HR web portal, swapping
// localStorage for expo-secure-store and the window session-expired event for a
// small module-level listener set (there's no `window` in React Native).
const sessionExpiredListeners = new Set<() => void>();

export function onSessionExpired(listener: () => void): () => void {
  sessionExpiredListeners.add(listener);
  return () => sessionExpiredListeners.delete(listener);
}

function notifySessionExpired() {
  sessionExpiredListeners.forEach((listener) => listener());
}

// Tells a request that took too long from one that was given up on for another reason.
const transitional = { ...axios.defaults.transitional, clarifyTimeoutError: true };

export const apiClient = axios.create({
  baseURL: process.env.EXPO_PUBLIC_API_BASE_URL,
  transitional,
});

type RequestConfig = InternalAxiosRequestConfig & { _session?: number; _retry?: boolean };

// Goes up whenever someone signs in or out. Phones get shared, and an answer can still be on its way
// when the next person is already using this one. The tokens on the phone are theirs by then.
let currentSession = 0;

export function startNewSession() {
  currentSession += 1;
}

// To the caller this is the same as getting no answer: there was nothing wrong with the request itself.
function checkSameSession(session: number | undefined) {
  if (session !== currentSession) throw new axios.CanceledError("Signed out before this was finished.");
}

// How long to wait for an answer. A connection can die without saying so, and then there never is one: Android
// sets no limit of its own.
const LOADING_TIMEOUT_MS = 30_000;
// If this runs out, nobody knows whether it was saved, so it gets a while longer. A minute also lets a sleeping
// server wake up.
const SAVING_TIMEOUT_MS = 60_000;
// Enough for a large photo over a slow connection. Other photos may be waiting for this one to be sent.
const FILE_TIMEOUT_MS = 5 * 60_000;

function defaultTimeout(config: InternalAxiosRequestConfig): number {
  if (config.data instanceof FormData || config.responseType === "arraybuffer") return FILE_TIMEOUT_MS;
  return config.method === "get" ? LOADING_TIMEOUT_MS : SAVING_TIMEOUT_MS;
}

apiClient.interceptors.request.use(async (config: RequestConfig) => {
  config.timeout ||= defaultTimeout(config);
  config._session = currentSession;
  const token = await SecureStore.getItemAsync(TOKEN_STORAGE_KEY);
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
  const session = currentSession;
  const refreshToken = await SecureStore.getItemAsync(REFRESH_TOKEN_STORAGE_KEY);
  if (refreshToken) {
    try {
      const { data } = await axios.post(
        `${apiClient.defaults.baseURL}/auth/refresh`,
        { refreshToken },
        { timeout: RENEWAL_TIMEOUT_MS, transitional },
      );
      checkSameSession(session);
      await SecureStore.setItemAsync(TOKEN_STORAGE_KEY, data.accessToken);
      await SecureStore.setItemAsync(REFRESH_TOKEN_STORAGE_KEY, data.refreshToken);
      return true;
    } catch (error) {
      if (isTemporaryFailure(error)) throw error;
      // The server refused. Handled below, the same as having no refresh token at all.
    }
  }
  checkSameSession(session);
  notifySessionExpired();
  return false;
}

// True if there was no answer, or only word that the server is busy or down, so that the same request
// may well work later.
export function isTemporaryFailure(error: unknown): boolean {
  if (!axios.isAxiosError(error)) return false;
  const status = error.response?.status;
  return status === undefined || status === 408 || status === 429 || status >= 500;
}

// True if the server looked at this and turned it down, so that sending the same again won't help. Being
// signed out (401) says nothing about what was sent.
export function isRefusal(error: unknown): boolean {
  return axios.isAxiosError(error) && !isTemporaryFailure(error) && error.response?.status !== 401;
}

apiClient.interceptors.response.use(
  (response) => response,
  async (error) => {
    readErrorFromFile(error);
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
function readErrorFromFile(error: unknown): void {
  if (!axios.isAxiosError(error) || !(error.response?.data instanceof ArrayBuffer)) return;
  try {
    error.response.data = JSON.parse(new TextDecoder().decode(error.response.data));
  } catch {
    // It doesn't say why.
  }
}

// True when no answer came back at all (no connectivity, DNS failure, timeout, ...) - axios sets
// `error.response` whenever the server actually responded, even with an error status, so its
// absence is what actually distinguishes "offline" from "the server rejected this". The request
// may still have reached the server, if it was only the answer that got lost.
export function isNetworkError(error: unknown): boolean {
  return axios.isAxiosError(error) && !error.response;
}

// True if they have already waited for as long as this may take. Asking again right away would only double that.
export function isTimeout(error: unknown): boolean {
  return axios.isAxiosError(error) && error.code === AxiosError.ETIMEDOUT;
}

const STATUS_MESSAGES: Record<number, string> = {
  401: "Your session has expired. Please sign in again.",
  403: "You don't have permission to do that.",
  404: "That couldn't be found. It may have been removed.",
  413: "That file is too large. Files can be up to 10 MB.",
  429: "That was too many attempts. Please wait a minute and try again.",
};

function describeMissingAnswer(error: AxiosError): string | null {
  if (!isTimeout(error) && error.code !== AxiosError.ERR_NETWORK) return null;
  const { method, url } = error.config ?? {};
  // Only the answer may have been lost. Doing it again would then do it twice. If it was the session that couldn't
  // be renewed, the server had already turned down the request itself.
  const mayBeSaved = method !== "get" && !url?.includes("/auth/");
  const advice = mayBeSaved
    ? "It may have been saved all the same, so please check before you try again."
    : "Please check your connection and try again.";
  return `${isTimeout(error) ? "The server is taking too long to answer." : "The server can't be reached."} ${advice}`;
}

export function extractErrorMessage(error: unknown): string {
  if (axios.isAxiosError(error)) {
    const errors = error.response?.data?.errors as string[] | Record<string, string[]> | undefined;
    if (Array.isArray(errors)) {
      if (errors.length) return errors.join(" ");
    } else if (errors && typeof errors === "object") {
      // How the server describes what is wrong with a form: a list of messages for each field.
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
    if (error.message) return error.message;
  }
  return "Something went wrong. Please try again.";
}
