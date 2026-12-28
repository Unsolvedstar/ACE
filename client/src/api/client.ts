import axios, { type InternalAxiosRequestConfig } from "axios";

export const TOKEN_STORAGE_KEY = "acmehr.accessToken";
export const REFRESH_TOKEN_STORAGE_KEY = "acmehr.refreshToken";
export const SESSION_STORAGE_KEY = "acmehr.session";
export const SESSION_EXPIRED_EVENT = "auth:session-expired";

// VITE_API_BASE_URL lets the built frontend point at an API hosted on a different
// origin (e.g. a separately deployed Render service). Falls back to the relative
// "/api" path used by the Vite dev server proxy and the docker-compose nginx setup,
// where the frontend and API share an origin.
export const apiClient = axios.create({
  baseURL: import.meta.env.VITE_API_BASE_URL || "/api",
});

type RequestConfig = InternalAxiosRequestConfig & { _session?: string | null; _retry?: boolean };

// Who is signed in, for all tabs of the browser alike. It is different for every sign-in, because it includes
// when that one expires.
function currentSession(): string | null {
  return localStorage.getItem(SESSION_STORAGE_KEY);
}

// Computers get shared, and an answer can still be on its way when the next person is already signed in. The
// stored tokens are theirs by then. To the caller this is the same as getting no answer: there was nothing
// wrong with the request itself.
function checkSameSession(session: string | null | undefined) {
  if (session !== currentSession()) throw new axios.CanceledError("Signed out before this was finished.");
}

apiClient.interceptors.request.use((config: RequestConfig) => {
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
      const { data } = await axios.post(
        `${apiClient.defaults.baseURL}/auth/refresh`,
        { refreshToken },
        { timeout: RENEWAL_TIMEOUT_MS },
      );
      checkSameSession(session);
      localStorage.setItem(TOKEN_STORAGE_KEY, data.accessToken);
      localStorage.setItem(REFRESH_TOKEN_STORAGE_KEY, data.refreshToken);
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

apiClient.interceptors.response.use(
  (response) => {
    // If someone else has signed in since, the page that asked for this is gone. But it may still have more
    // to send, such as the file that goes with a new policy, and that would go out in their name.
    const { _session } = response.config as RequestConfig;
    if (_session && currentSession()) checkSameSession(_session);
    return response;
  },
  async (error) => {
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
