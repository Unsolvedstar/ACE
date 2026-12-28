# AcmeHR — Workforce & Safety Management System

Enterprise HR & safety management system — role-based web portal (Employee, Line Manager, HR, Safety Officer, Medical, Security, Executive) with a companion mobile app.

Reference design: [docs/mockup.jpeg](docs/mockup.jpeg)

## Stack

- **Backend**: ASP.NET Core (.NET 9) Web API, EF Core, PostgreSQL
- **Frontend**: React + TypeScript (Vite)
- **Auth**: ASP.NET Core Identity + JWT

## Project structure

```
server/                        ASP.NET Core solution (Api / Application / Domain / Infrastructure)
client/                        React + TypeScript web portal
mobile/                        Expo / React Native companion app
docs/                          Reference materials
```

## Local development setup

### Prerequisites

- .NET 9 SDK
- Node.js 20+
- PostgreSQL 16+ (running locally, database `acme_hr_dev`)

### Backend

```
cd server
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=acme_hr_dev;Username=acme_app;Password=<your-password>" --project src/AcmeHR.Api
dotnet user-secrets set "Jwt:Key" "<a-long-random-signing-secret>" --project src/AcmeHR.Api
dotnet ef database update --project src/AcmeHR.Infrastructure --startup-project src/AcmeHR.Api
dotnet run --project src/AcmeHR.Api
```

`Jwt:Issuer`/`Jwt:Audience`/`Jwt:ExpiryMinutes` have defaults in `appsettings.json`; `Jwt:Key` and `ConnectionStrings:Default` are dev secrets and must be set via `dotnet user-secrets` (never committed).

On startup the API auto-applies migrations and seeds the `EmployeeRole` Identity roles, a default site ("Head Office"), and two bootstrap admin accounts so the app is usable from a fresh database:

| Email | Role |
| --- | --- |
| `hr.admin@acmehr.local` | HR |
| `exec.admin@acmehr.local` | Executive |

Both accounts get the password you configure in `Seed:BootstrapPassword` — it is deliberately **not** hard-coded anywhere. Set it before the first run (it must satisfy the Identity password policy: upper, lower, digit, symbol):

```
dotnet user-secrets set "Seed:BootstrapPassword" "<choose-a-password>" --project src/AcmeHR.Api
```

If it isn't set, the API logs a warning and skips creating these accounts. It only applies to accounts that don't exist yet — an already-seeded database keeps its existing passwords. `POST /api/auth/register` (public self-registration) only ever creates `Employee`-role accounts; the HR bootstrap account (or any account HR promotes) can assign a different role to an existing employee via `PATCH /api/employees/{id}/role`.

API available at `http://localhost:5167` (Swagger UI at `/swagger` in Development).

Logging is structured via Serilog: requests and application events are written to the console and to rolling daily files under `server/src/AcmeHR.Api/logs/` (gitignored, 14-day retention). Configure levels/sinks under the `Serilog` section in `appsettings.json`.

Production hardening baked in:
- **CORS** — only origins listed under `Cors:AllowedOrigins` in `appsettings.json` (default `http://localhost:5173`) may call the API from a browser.
- **Rate limiting** — all `/api/auth/*` endpoints are limited to 10 requests/minute, partitioned per client IP (one caller exhausting their limit doesn't affect anyone else); excess requests get `429 Too Many Requests`.
- **Account lockout** — 5 failed login attempts locks an account for 15 minutes (`UserManager` lockout tracking), independent of and in addition to the IP-based rate limit.
- **Global exception handling** — unhandled exceptions return a generic `ProblemDetails` 500 response (never a stack trace) and are logged via Serilog.
- **Health check** — `GET /healthz` reports API + database connectivity as JSON, unauthenticated, for load balancers/orchestrators.
- **HSTS** — enabled for all non-Development environments.
- **Security response headers** — `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy` on every API response (and on the nginx-served frontend in Docker).
- **Input validation** — FluentValidation covers every write request DTO across all modules; malformed input returns `400` with per-field messages before it reaches a service.
- **Single-use refresh tokens** — every renewal replaces the refresh token, so a stolen one is soon worthless. A used token is still accepted for up to five minutes, as long as its replacement hasn't been used or signed out, so that losing the reply on a bad connection doesn't sign anyone out.
- **One person per browser** — all tabs of the web portal share one sign-in. If someone signs out, or someone else signs in, every open tab follows, so that work isn't recorded under the wrong name.
- **Refresh-token cleanup** — a background service sweeps expired refresh tokens out of the database every 24 hours.

### Backend tests

```
cd server
dotnet test
```

Runs both backend test projects:
- **`AcmeHR.Infrastructure.Tests`** — unit tests for the Application/Infrastructure service layer against an EF Core in-memory database, covering workflow state machines and validation rules (Auth, Policies, Incidents, Performance, PPE, Legal Appointments, Medical, Certificates, Sites, Notifications, Attachments, Timesheet, Employees).
- **`AcmeHR.Api.Tests`** — integration tests hosting the real API pipeline via `WebApplicationFactory` (EF InMemory swapped in for Postgres), covering CORS, rate limiting, the FluentValidation action filter, and the global exception handler end-to-end through actual HTTP requests — regression coverage for the middleware pipeline itself, not just the service layer.

### AI agent provider (boards)

The AI assistant on a board (chat, task creation/updates, summaries, task-field suggestions) sits behind `IAiProvider` (`AcmeHR.Application.Agents`), configured via the `AiProvider` section and `AiProvider:Provider`:

- **`Mock`** (default) — `RuleBasedAiProvider`, deterministic logic reading real board data straight from the database. No setup, no external calls, no cost. Good enough to demo/test the whole feature.
- **`Ollama`** — `OllamaAiProvider`, calls a free, locally-running [Ollama](https://ollama.com) server. No API key, no per-token billing — inference runs on your own machine.
  ```
  winget install Ollama.Ollama   # or download from ollama.com
  ollama pull llama3.2           # or any tool-calling-capable model
  ```
  Then set (e.g. in `appsettings.Development.json`, which is gitignored):
  ```json
  "AiProvider": { "Provider": "Ollama", "BaseUrl": "http://localhost:11434", "Model": "llama3.2" }
  ```
- **`AnthropicClaude`** — not implemented yet; see `AgentToolDispatcher`/`IAiProvider` for the seam it would plug into.

Switching providers is a config change only — no code changes needed anywhere that calls `IAgentService`.

### Attachment storage

Uploaded attachments (PPE certs, medical docs, policy PDFs, incident evidence, ...) sit behind `IFileStorage` (`AcmeHR.Application.Attachments`), configured via the `Storage` section and `Storage:Provider`:

- **`Local`** (default) — `LocalFileStorage`, writes to disk under `App_Data/uploads`. Fine for local dev, but the files live on the container's own filesystem — **never use this for a real deployment**, since that disk is wiped on every redeploy/restart.
- **`S3`** — `S3FileStorage`, any S3-compatible bucket (Cloudflare R2, AWS S3, MinIO, ...). Set `S3BucketName`, `S3AccessKeyId`, `S3SecretAccessKey`, and (for R2 or another non-AWS endpoint) `S3ServiceUrl`. This is what `render.yaml` configures for `acme-hr-api` — see "Deploying to Render" above.

Attachments are never made publicly readable in the bucket — access control stays entirely in `AttachmentService`, which fetches bytes server-side and streams them back through the authenticated `/api/attachments` endpoints, same as the `Local` provider. Switching providers is a config change only — no code changes needed anywhere that calls `IAttachmentService`.

### Frontend

```
cd client
npm install
npm run dev
```

Web portal available at `http://localhost:5173`.

### Frontend tests

```
cd client
npm test
```

Vitest + React Testing Library, covering pure utilities (`lib/format.ts`, `lib/csv.ts`) and interactive components (`Badge`, `ConfirmDialog`, `ToastProvider`). This is a foundational suite, not exhaustive page-level coverage.

### End-to-end tests (local only)

```
cd client
npx playwright install chromium   # first time only
npm run test:e2e
```

Set `E2E_BOOTSTRAP_PASSWORD` to the same value as the API's `Seed:BootstrapPassword` first (the specs sign in as the seeded HR account and refuse to run without it). Playwright specs under `client/e2e/` cover login (valid/invalid credentials, logout), the dashboard, Employee Directory search/pagination, and building/running a workflow, run against a real running backend + frontend (start both first, per above). Also wired into CI (see the `e2e` job in `.github/workflows/ci.yml`), which brings up a throwaway Postgres, lets the API auto-migrate/seed against it, starts the Vite dev server, then runs this suite headless against both.

### Docker (local only)

```
cp .env.example .env     # then fill in POSTGRES_PASSWORD, JWT_KEY and SEED_BOOTSTRAP_PASSWORD
docker compose up --build
```

`.env` is git-ignored, and compose refuses to start if `POSTGRES_PASSWORD` or `JWT_KEY` is missing. This starts Postgres, the API (`http://localhost:5167`), and the web portal behind nginx (`http://localhost:5173`) as three containers. The API auto-applies EF Core migrations and seeds roles/site/bootstrap accounts on startup (same seeded accounts as above, using `SEED_BOOTSTRAP_PASSWORD`), so a fresh `docker compose up` needs no manual migration step.

This compose file is for local use only, not a production deployment: it runs the API in the `Development` environment (Swagger enabled, verbose EF logging), takes its `Jwt__Key` and Postgres password from your local `.env`, and serves everything over plain HTTP. Replace those before deploying anywhere real.

### Deploying to Render (shared testing URL)

`render.yaml` at the repo root is a [Render Blueprint](https://render.com/docs/blueprint-spec) that provisions the whole stack — Postgres, the API, and the frontend — from this repo in one go, so people other than you can reach the app over the internet instead of just `localhost`.

1. Push this repo to GitHub (Render deploys from a Git remote, not a local working copy).
2. In the [Render dashboard](https://dashboard.render.com), click **New +** -> **Blueprint** and point it at the repo. Render reads `render.yaml` and shows a preview of the 3 resources it's about to create (`acme-hr-db`, `acme-hr-api`, `acme-hr-client`) — click **Apply**.
3. Set up attachment storage: `render.yaml` points `acme-hr-api` at an S3-compatible bucket (`Storage__Provider=S3`) instead of the container's own disk, since that disk is wiped on every redeploy/restart — anything uploaded (PPE certs, medical docs, policy PDFs, ...) would otherwise vanish the next time you ship a change. Create a bucket in [Cloudflare R2](https://dash.cloudflare.com) (has a generous free tier) and an API token scoped to it, then in `acme-hr-api`'s **Environment** tab fill in the four secret values `render.yaml` left blank (`sync: false`): `Storage__S3ServiceUrl` (your R2 account's S3 endpoint, `https://<account_id>.r2.cloudflarestorage.com`), `Storage__S3BucketName`, `Storage__S3AccessKeyId`, `Storage__S3SecretAccessKey`. In the same tab, also fill in `Seed__BootstrapPassword` (also `sync: false`) — the password for the bootstrap HR/Executive accounts. Use a strong value that satisfies the Identity password policy; without it the API still deploys but creates no accounts, so you couldn't sign in.
4. First deploy takes a few minutes (Postgres provisioning + Docker/npm builds). Once the API service is live, open its **Logs** tab and confirm you see `Applying migration...` and no seeding errors — that means the bootstrap accounts below now exist on the live database.
5. Open the client service's URL (shown on its dashboard page, `https://acme-hr-client.onrender.com` unless the name was suffixed — see step 6) and sign in with the same bootstrap credentials as local dev:

   `hr.admin@acmehr.local` (HR) or `exec.admin@acmehr.local` (Executive), with the password you set in `Seed__BootstrapPassword` (step 3). Consider changing these passwords (Settings > Change password) before sharing the URL with real testers.
6. If Render suffixed either service's name (only happens if `acme-hr-api`/`-client` were already taken), the API's `Cors__AllowedOrigins__0` env var and the client's `VITE_API_BASE_URL` build-time env var (both set in `render.yaml`) won't match the real URLs. Update them in each service's **Environment** tab to the actual URLs shown on the dashboard, then trigger a manual redeploy of both (the client needs a rebuild since `VITE_API_BASE_URL` is baked into the JS bundle at build time, not read at runtime).

Free-tier caveats — fine for testing, revisit before treating this as a real deployment:
- The free Postgres database is deleted after Render's free trial period. Upgrade its plan, or swap `ConnectionStrings__Default` for an external always-free provider (e.g. Neon, Supabase), before relying on it beyond that window.
- Free web services spin down after 15 minutes idle; the next request wakes them back up with a ~30-60s cold start — expect that delay on the first login of the day.
- The API runs in `Production` there (unlike the Docker Compose setup above), so Swagger is disabled and HSTS is on — matches how a real deployment should look, just backed by free-tier infra.

**Troubleshooting a failed first deploy:** check the API service's Logs tab. A database connection failure on startup almost always means `ConnectionStrings__Default` (populated automatically from `fromDatabase` in `render.yaml`) doesn't match what Npgsql expects — Render provides it in `postgres://user:password@host/dbname` URI form, which Npgsql accepts natively, but if that specific string ever needs adjusting, the Postgres service's own Info tab shows the individual host/port/user/password/database fields you'd use to build an equivalent `Host=...;Port=...;Database=...;Username=...;Password=...` value by hand.

## Modules

All sidebar modules are implemented end-to-end (backend + frontend): Dashboard, Work Shift, Leave Management, Incidents & Near Miss, Policies & Documents, Medical, Training & Certifications, PPE Management, Legal Appointments, Performance (KPI), My Certificates, Reports & Analytics, Settings.

- **Work Shift**'s "Post a schedule" is a document upload (HR posts a title + attaches the roster as a PDF/image for everyone to view/download), not an in-app roster builder.
- **Incidents**: a report that is sent again because the reply to it got lost is recognised, not added twice. Two reports count as the same one if the reporter, title, description, severity, location and time are all equal. The same goes for a file attached to a report, such as a photo: it is only added again if the sender, file name, type or content is different.

Known simplifications:
- Work Shift / Leave approvals surface a Line Manager's direct reports first (via `Employee.ManagerId`, set at registration or reassigned by HR in the Settings > Employee directory), but any Line Manager can still see and approve any pending request site-wide as a fallback — there is no hard restriction to direct reports only.
- Nobody can approve or reject their own request (leave, shift change, PPE, legal appointment, timesheet correction), so each reviewing role needs at least two people: with only one, that person's own requests stay pending.
- Incident status transitions must move strictly forward (no backward or repeat transitions) but do not require passing through every intermediate stage.
