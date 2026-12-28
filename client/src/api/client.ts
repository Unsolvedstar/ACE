import axios from "axios";

export const TOKEN_STORAGE_KEY = "acmehr.accessToken";
export const REFRESH_TOKEN_STORAGE_KEY = "acmehr.refreshToken";
export const SESSION_EXPIRED_EVENT = "auth:session-expired";

// VITE_API_BASE_URL lets the built frontend point at an API hosted on a different
// origin (e.g. a separately deployed Render service). Falls back to the relative
// "/api" path used by the Vite dev server proxy and the docker-compose nginx setup,
// where the frontend and API share an origin.
export const apiClient = axios.create({
  baseURL: import.meta.env.VITE_API_BASE_URL || "/api",
});

apiClient.interceptors.request.use((config) => {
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
  const refreshToken = localStorage.getItem(REFRESH_TOKEN_STORAGE_KEY);
  if (refreshToken) {
    try {
      const { data } = await axios.post(
        `${apiClient.defaults.baseURL}/auth/refresh`,
        { refreshToken },
        { timeout: RENEWAL_TIMEOUT_MS },
      );
      localStorage.setItem(TOKEN_STORAGE_KEY, data.accessToken);
      localStorage.setItem(REFRESH_TOKEN_STORAGE_KEY, data.refreshToken);
      return true;
    } catch (error) {
      if (isTemporaryFailure(error)) throw error;
      // The server refused. Handled below, the same as having no refresh token at all.
    }
  }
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

apiClient.interceptors.response.use(
  (response) => response,
  async (error) => {
    const originalRequest = error.config as (typeof error.config & { _retry?: boolean }) | undefined;

    const isAuthEndpoint = originalRequest?.url?.startsWith("/auth/");
    if (!axios.isAxiosError(error) || error.response?.status !== 401 || !originalRequest || originalRequest._retry || isAuthEndpoint) {
      return Promise.reject(error);
    }

    originalRequest._retry = true;

    if (!(await renewSession())) {
      return Promise.reject(error);
    }

    // Sends it again. The request interceptor above puts the new access token on it.
    return apiClient(originalRequest);
  },
);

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
    if (error.message) return error.message;
  }
  return "Something went wrong. Please try again.";
}
