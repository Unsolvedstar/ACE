import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";
import {
  apiClient,
  readStoredSession,
  REFRESH_TOKEN_STORAGE_KEY,
  SESSION_CHANGED_EVENT,
  SESSION_EXPIRED_EVENT,
  SESSION_STORAGE_KEY,
  TOKEN_STORAGE_KEY,
  type Session,
} from "../api/client";
import { useToast } from "../components/ToastProvider";
import type { AuthResponse } from "../types/auth";

interface AuthContextValue {
  session: Session | null;
  isAuthenticated: boolean;
  signIn: (auth: AuthResponse) => void;
  signOut: () => void;
}

const AuthContext = createContext<AuthContextValue | undefined>(undefined);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<Session | null>(() => readStoredSession());
  const { showError } = useToast();

  const signIn = useCallback((auth: AuthResponse) => {
    const nextSession: Session = {
      employeeId: auth.employeeId,
      fullName: auth.fullName,
      role: auth.role,
      expiresAtUtc: auth.expiresAtUtc,
    };
    localStorage.setItem(TOKEN_STORAGE_KEY, auth.accessToken);
    localStorage.setItem(REFRESH_TOKEN_STORAGE_KEY, auth.refreshToken);
    localStorage.setItem(SESSION_STORAGE_KEY, JSON.stringify(nextSession));
    setSession(nextSession);
  }, []);

  const signOut = useCallback(() => {
    const refreshToken = localStorage.getItem(REFRESH_TOKEN_STORAGE_KEY);
    if (refreshToken) {
      apiClient.post("/auth/logout", { refreshToken }).catch(() => {
        // Best-effort server-side revocation; local session is cleared regardless.
      });
    }
    localStorage.removeItem(TOKEN_STORAGE_KEY);
    localStorage.removeItem(REFRESH_TOKEN_STORAGE_KEY);
    localStorage.removeItem(SESSION_STORAGE_KEY);
    setSession(null);
  }, []);

  useEffect(() => {
    function handleSessionExpired() {
      const wasSignedIn = session !== null;
      signOut();
      if (wasSignedIn) {
        showError("Your session has expired. Please sign in again.");
      }
    }
    window.addEventListener(SESSION_EXPIRED_EVENT, handleSessionExpired);
    return () => window.removeEventListener(SESSION_EXPIRED_EVENT, handleSessionExpired);
  }, [signOut, session, showError]);

  // All tabs of the browser share one sign-in. A tab that was left open has to follow it, or it goes on showing
  // the previous person while everything done there is recorded in the name of the next one.
  useEffect(() => {
    function handleStorage(event: StorageEvent) {
      // The key is null if everything was cleared at once.
      if (event.key === SESSION_STORAGE_KEY || event.key === null) setSession(readStoredSession());
    }
    const handleChange = () => setSession(readStoredSession());
    window.addEventListener("storage", handleStorage);
    window.addEventListener(SESSION_CHANGED_EVENT, handleChange);
    return () => {
      window.removeEventListener("storage", handleStorage);
      window.removeEventListener(SESSION_CHANGED_EVENT, handleChange);
    };
  }, []);

  const value = useMemo<AuthContextValue>(
    () => ({ session, isAuthenticated: session !== null, signIn, signOut }),
    [session, signIn, signOut],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext);
  if (!context) {
    throw new Error("useAuth must be used within an AuthProvider");
  }
  return context;
}
