import { useCallback, useState } from "react";
import { Link, useNavigate } from "react-router-dom";
import { getSites, register } from "../api/auth";
import { extractErrorMessage } from "../api/client";
import { useAuth } from "../auth/AuthContext";
import { LoadError } from "../components/LoadStatus";
import { StepForm, type WizardStep } from "../components/StepForm";
import { useLoad } from "../lib/useLoad";
import { EmployeeRole, EmployeeRoleLabels, type Site } from "../types/auth";
import { sanitizeEmployeeNumber, sanitizeLettersOnly } from "../utils/textInput";
import appLogo from "../assets/app-logo.png";

const initialForm = {
  firstName: "",
  lastName: "",
  email: "",
  password: "",
  employeeNumber: "",
  jobTitle: "",
  role: EmployeeRole.Employee,
  siteId: "",
  managerEmployeeNumber: "",
  requestedRole: EmployeeRole.Employee as EmployeeRole,
};

export function RegisterPage() {
  const { signIn } = useAuth();
  const navigate = useNavigate();
  const [form, setForm] = useState(initialForm);
  const [sites, setSites] = useState<Site[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);

  const loadSites = useCallback(async () => {
    const fetched = await getSites();
    setSites(fetched);
    setForm((prev) => ({ ...prev, siteId: prev.siteId || (fetched[0]?.id ?? "") }));
  }, []);
  const siteList = useLoad(loadSites);

  function updateField<K extends keyof typeof initialForm>(key: K, value: (typeof initialForm)[K]) {
    setForm((prev) => ({ ...prev, [key]: value }));
  }

  async function submitRegistration() {
    setError(null);
    setIsSubmitting(true);
    try {
      const auth = await register({
        ...form,
        managerEmployeeNumber: form.managerEmployeeNumber || undefined,
        requestedRole: form.requestedRole === EmployeeRole.Employee ? undefined : form.requestedRole,
      });
      signIn(auth);
      navigate("/", { replace: true });
    } catch (err) {
      setError(extractErrorMessage(err));
    } finally {
      setIsSubmitting(false);
    }
  }

  const steps: WizardStep[] = [
    {
      title: "Your details",
      validate: () => {
        if (!form.firstName || !form.lastName || !form.email || !form.password) {
          return "Please fill in all fields.";
        }
        if (form.password.length < 8) {
          return "Password must be at least 8 characters.";
        }
        return null;
      },
      content: (
        <>
          <div className="grid grid-cols-2 gap-3">
            <label className="flex flex-col gap-1 text-sm text-slate-700">
              First name
              <input
                required
                value={form.firstName}
                onChange={(e) => updateField("firstName", sanitizeLettersOnly(e.target.value))}
                className="rounded-md border border-slate-300 px-3 py-2 text-sm transition-shadow focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
              />
            </label>
            <label className="flex flex-col gap-1 text-sm text-slate-700">
              Last name
              <input
                required
                value={form.lastName}
                onChange={(e) => updateField("lastName", sanitizeLettersOnly(e.target.value))}
                className="rounded-md border border-slate-300 px-3 py-2 text-sm transition-shadow focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
              />
            </label>
          </div>

          <label className="flex flex-col gap-1 text-sm text-slate-700">
            Email
            <input
              type="email"
              required
              value={form.email}
              onChange={(e) => updateField("email", e.target.value)}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm transition-shadow focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>

          <label className="flex flex-col gap-1 text-sm text-slate-700">
            Password
            <input
              type="password"
              required
              minLength={8}
              value={form.password}
              onChange={(e) => updateField("password", e.target.value)}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm transition-shadow focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>
        </>
      ),
    },
    {
      title: "Employment",
      validate: () => {
        if (!form.employeeNumber || !form.jobTitle) {
          return "Please fill in all fields.";
        }
        if (!form.siteId) {
          return siteList.status === "loaded"
            ? "There are no sites to choose from yet. Please ask HR to add yours."
            : "The list of sites hasn't been loaded yet.";
        }
        return null;
      },
      content: (
        <>
          <div className="grid grid-cols-2 gap-3">
            <label className="flex flex-col gap-1 text-sm text-slate-700">
              Employee #
              <input
                required
                value={form.employeeNumber}
                onChange={(e) => updateField("employeeNumber", sanitizeEmployeeNumber(e.target.value))}
                className="rounded-md border border-slate-300 px-3 py-2 text-sm transition-shadow focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
              />
            </label>
            <label className="flex flex-col gap-1 text-sm text-slate-700">
              Job title
              <input
                required
                value={form.jobTitle}
                onChange={(e) => updateField("jobTitle", e.target.value)}
                className="rounded-md border border-slate-300 px-3 py-2 text-sm transition-shadow focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
              />
            </label>
          </div>

          <label className="flex flex-col gap-1 text-sm text-slate-700">
            Site
            <select
              required
              value={form.siteId}
              onChange={(e) => updateField("siteId", e.target.value)}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm transition-shadow focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            >
              {sites.map((site) => (
                <option key={site.id} value={site.id}>
                  {site.name}
                </option>
              ))}
            </select>
          </label>
        </>
      ),
    },
    {
      title: "Manager & role",
      content: (
        <>
          <label className="flex flex-col gap-1 text-sm text-slate-700">
            Manager&apos;s employee # (optional)
            <input
              value={form.managerEmployeeNumber}
              onChange={(e) => updateField("managerEmployeeNumber", sanitizeEmployeeNumber(e.target.value))}
              placeholder="e.g. LM-1024"
              className="rounded-md border border-slate-300 px-3 py-2 text-sm transition-shadow focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>

          <label className="flex flex-col gap-1 text-sm text-slate-700">
            Desired role (optional)
            <select
              value={form.requestedRole}
              onChange={(e) => updateField("requestedRole", Number(e.target.value) as EmployeeRole)}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm transition-shadow focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            >
              {Object.entries(EmployeeRoleLabels).map(([value, label]) => (
                <option key={value} value={value}>
                  {label}
                </option>
              ))}
            </select>
          </label>

          <p className="text-xs text-slate-500">
            New accounts always start with the Employee role. If you select a different role above, it's recorded as
            a request for HR to review and grant &mdash; it isn't applied automatically.
          </p>
        </>
      ),
    },
  ];

  return (
    <div className="bg-cream relative flex min-h-screen items-center justify-center overflow-hidden px-4 py-10">
      <div className="soft-blobs">
        <span className="blob-tr" />
        <span className="blob-bl" />
      </div>
      <div className="fade-in-up relative z-10 w-full max-w-md overflow-hidden rounded-2xl bg-white p-8 shadow-xl">
        <span className="absolute inset-x-0 top-0 h-1.5 bg-gradient-to-r from-gold-500 via-gold-600 to-ink-900" />
        <div className="mb-6 flex items-center gap-2">
          <img src={appLogo} alt="AcmeHR" className="h-9 w-auto" />
          <p className="text-xs text-slate-500">Engineering the Future of Work.</p>
        </div>

        <h2 className="mb-4 text-lg font-semibold text-slate-900">Create account</h2>

        {siteList.error && (
          <div className="mb-4">
            <LoadError state={siteList} />
          </div>
        )}

        <StepForm
          steps={steps}
          onSubmit={submitRegistration}
          submitLabel="Create account"
          submittingLabel="Creating account..."
          isSubmitting={isSubmitting}
          submitDisabled={!form.siteId}
          error={error}
        />

        <p className="mt-4 text-center text-sm text-slate-500">
          Already have an account?{" "}
          <Link to="/login" className="font-medium text-gold-600 hover:underline">
            Sign in
          </Link>
        </p>
      </div>
    </div>
  );
}
