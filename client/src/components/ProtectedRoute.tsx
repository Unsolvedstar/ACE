import { Navigate, Outlet } from "react-router-dom";
import { useAuth } from "../auth/AuthContext";

export function ProtectedRoute() {
  const { session, isAuthenticated } = useAuth();
  // Someone else may sign in from another tab. The key makes the pages start afresh then, because what they
  // hold was loaded for the previous person or typed by them.
  return isAuthenticated ? <Outlet key={session?.employeeId} /> : <Navigate to="/login" replace />;
}
