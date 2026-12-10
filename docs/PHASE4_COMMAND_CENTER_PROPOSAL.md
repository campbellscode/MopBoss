# Phase 4: Mop Boss Command Center — design and architecture proposal

Status: **approved and implemented** on `feature/phase-4-command-center`. What was built,
how it behaves and what remains before launch is in
[`PHASE4_IMPLEMENTATION.md`](PHASE4_IMPLEMENTATION.md). The interactive design is in
[`design-reference/command-center/`](../design-reference/command-center/index.html).

**Decisions (§6), as answered:** design and mobile-first approach approved; same-origin
`/admin` + `/api` with either a reverse proxy or the Next.js rewrite, configurable; Magick.NET
approved after a licence/advisory/limits check; account emails reuse the existing SMTP with
their own templates; the request-alert address stays in server configuration; work on
`feature/phase-4-command-center`, separate from PR #1.

**Where the implementation differs from this proposal, and why:**

| Proposal | Implemented | Why |
| --- | --- | --- |
| `ServiceCatalog` table with a `ServiceId` FK on requests | Services are a versioned content document with immutable keys; requests store `ServiceKey` plus the name at the time; a removed or hidden service is "not offered" (409 with the current list) | One mechanism for drafts, preview, versions and restore; history is kept by key and name without a FK that would block restoring older versions |
| `ContentDocuments` + `ContentRevisions` | `ContentRevisions` only; the areas are defined by the shared schema | Nothing per-document needed storing beyond its revisions |
| `GET /api/content/published/{area}`, tags `content:<area>` | `GET /api/content` returns every published document (plus photo details); one `content` tag | Pages combine several areas (business info is on every page); one small fetch and one tag keep pages consistent |
| Build-time snapshot committed by the publishing pipeline | Each website server writes a last-known-good snapshot after every successful fetch, then falls back to the built-in wording | No pipeline or repository write needed; works at runtime and on cold start |
| WebP + JPEG, 480/960/1600/2400 px, content-hashed URLs, `immutable` | WebP only, 480/960/1600 px, random ids that change on replace, cached for one day | All supported browsers read WebP; the photos fill at most ~1,200 px; a one-day cache limits how long a removed photo lingers |
| Full decode, then dimension and pixel checks | Header ping first, decode only if within limits; strict ImageMagick policy (reads JPEG/PNG/WebP/HEIC, writes WebP only, no delegates) | Decompression bombs never reach the decoder |
| 20 MB, up to 10 files per request | 25 MB per photo, one per request (the page sends several in turn) | Phone photos can exceed 20 MB; one at a time keeps memory bounded |
| `MediaAssets` with `Sha256`, `ContentType`, `Category`, `Status` | Adds permission confirmation (who, when) and `ArchivedAtUtc`; no hash, type or category | Permission is required to publish; the room is chosen per pair, not per photo |
| Hashed client IP in the audit log | A truncated network (/24 IPv4, /48 IPv6) is stored, and the audit log is kept 13 months (`database/retention.sql`) | Still useful when investigating sign-in attempts without recording a full address; bounded by the retention policy |
| Announcements filtered at request time | Filtered when the cached content refreshes (every 5 minutes at most) | Keeps pages static; an announcement starts and stops within 5 minutes of its day boundary |

---

## 1. The interactive design

Open `design-reference/command-center/index.html` in a browser (double-click works). A black
review bar at the top has a **screen list** (all 14 deliverables) and a **Desktop / Phone**
toggle that shows the real phone layout inside a phone frame. Everything is clickable:
status changes, notes, follow-ups, retries, editing, preview, publishing, uploads, toggles.

All people, requests, prices, photos and dates in it are **fictional sample data** (labelled
"Sample", phone numbers in the 555-01xx range, `example.com` emails). The only real business
facts used are the confirmed ones (Mop Boss, Linda Tucker, (513) 319-4988). Homepage copy is
the live site's copy. Everything Linda has not confirmed (email, hours, areas, story,
credentials, inclusions, prices, testimonials, photos) is shown **empty, with guidance**.

| # | Deliverable | Where in the prototype |
| --- | --- | --- |
| 1 | Sign in and account recovery | `Sign in` (states: wrong password, locked, two-step code, recovery code, forgot password, email sent) |
| 2 | Dashboard | `Home`: "Needs you today", requests at a glance, activity, quick actions, alert status, "Finish your website" (0 of 28) |
| 3 | Quote request list | `Quote requests`: search (name, email, phone digits, MB- number), status/service/date filters; cards on phones, table on computers |
| 4 | Quote request detail | Call/Text/Email, status stepper with confirmation, price, follow-up log with reminder, private notes, full history, email-to-you status with retry and "handled another way" |
| 5 | Website content editor | `Pages`: Homepage (9 sections) and About; character guidance; restricted rich text (bold, italic, internal links) |
| 6 | Services manager | Order, show on website, offer in quote form, inclusions, optional "From $" price, photo; renames never touch past requests |
| 7 | Gallery manager | Before/after pairs, "Real result" vs "Illustration" labels, alt text, categories, homeowner permission gate before publishing |
| 8 | Media library | Upload with visible safety steps (photo check, location data removed, sizes made), rejected file types, alt text, where-used, replace, archive blocked while in use |
| 9 | Testimonials | Exact words only, recorded permission (how and when), publish, order; empty state; no ratings |
| 10 | Business settings | Contact, hours, areas, address visibility, credentials, satisfaction policy, reply expectation, social links, request-alert address; Announcements with start and **required** end dates |
| 11 | Notification center | `Request alerts`: Needs you / Sending soon / Emailed / Handled another way, plain-language reasons, safe actions |
| 12 | Account security | Password, two-step sign-in, recovery codes, signed-in devices, sign out everywhere, roles table (Owner now, Staff later), security activity |
| 13 | Mobile dashboard and quote detail | Screens 13a and 13b (Phone toggle): bottom tab bar, thumb-sized contact buttons, one-tap status |
| 14 | Draft, preview and publishing | Publishing bar on every editor (unsaved / draft / live), real-design preview on computer and phone, publish confirmation, `Changes & versions` with restore-as-draft and discard |

Design language: Boss Gloss tokens (Boss Pink for actions and focus, Deep Pink for text,
ink type, Unbounded headings, Poppins body, Bodoni italic for one warm accent), white
surfaces, hard shadow only on the primary action, restrained motion (spring on buttons,
sheet rise), `prefers-reduced-motion` respected. Status is never colour-only (text and
icons everywhere). Touch targets are at least 44px. Plain words throughout: "Request
alerts" not "outbox", "Sending soon" not "Pending", "Handled another way" not
"HandledManually".

---

## 2. What exists today (inspected)

- **Website** (`mopboss.client`): Next.js 16 App Router with `cacheComponents`, prerendered
  pages, typed content in `src/content/*` (facts, services, pages, quote options), null
  facts render nothing, strict CSP, deployment guard.
- **API** (`MopBoss.Server`): ASP.NET Core 10, one public endpoint (`POST /api/quote`),
  durable idempotency keys, transactional outbox with lease-safe worker, statuses New →
  Contacted → Quoted → Scheduled → Completed / Cancelled, operator SQL for recovery, strict
  per-environment configuration (MB-Dev / MB-Prod), schema readiness, no authentication.
- **Database**: SQL Server via EF Core 10, reviewed migrations applied manually, guarded
  migration tooling, least-privilege runtime identity (verified by test).

The Command Center builds on all of this. Nothing in it replaces the quote pipeline.

---

## 3. Architecture

```
Browser (Linda's phone or computer)
  │  one origin, e.g. https://www.<domain>
  ├── /, /services, /about, /gallery, /quote   Next.js public pages (prerendered, revalidated on publish)
  ├── /admin/...                               Next.js Command Center UI (dynamic, noindex, never cached)
  └── /api/...  ──reverse proxy──▶ MopBoss.Server (ASP.NET Core 10)
                                     ├─ POST /api/quote                 (public, unchanged)
                                     ├─ GET  /api/content/published/... (public, published only)
                                     ├─ GET  /api/media/{id}/{variant}  (public, published assets only)
                                     ├─ /api/admin/...                  (cookie auth + antiforgery + policies)
                                     └─ NotificationWorker (unchanged)
                                   SQL Server (MB-Dev / MB-Prod)   Media storage (persistent volume, behind IMediaStorage)
```

- **Same origin.** The site and API share one origin through the host's reverse proxy
  (`/api/*` → API). Admin auth is an `HttpOnly` cookie that the browser never exposes to
  JavaScript; nothing goes in `localStorage`. If the host cannot path-route, Next.js
  `rewrites()` can proxy `/api/*` server-side as a fallback.
- **Authority stays in the API.** The admin UI is presentation only. Every admin read and
  write is an API call that checks authentication, the permission policy, antiforgery and
  input validation on the server. Hiding a button in React is never the control.
- **Admin UI in the existing Next.js app** under a separate route group (`app/(admin)/admin`)
  with its own layout, `noindex`, `Cache-Control: no-store`, and no shared public caching.
  Next.js `proxy` (formerly middleware) only redirects signed-out visitors to the sign-in
  page for convenience.

### 3.1 Authentication and accounts (ASP.NET Core Identity)

| Concern | Design |
| --- | --- |
| Identity | ASP.NET Core Identity in `MopBoss.Server` with EF Core stores in the same database; no external identity provider (no paid service) |
| Passwords | Identity's PBKDF2 hasher; minimum 12 characters; no composition rules that push predictable patterns. Checking against a breached-password list is a later option |
| Session | Cookie `__Host-MopBossAdmin`: `HttpOnly`, `Secure`, `SameSite=Strict`, path `/`; 30-minute sliding idle timeout, 12-hour absolute lifetime; "keep me signed in" extends idle only on trusted devices |
| CSRF | ASP.NET Core antiforgery on every state-changing admin request (token fetched from `/api/admin/antiforgery`, sent as a header); `SameSite=Strict` as a second layer; admin endpoints reject non-JSON bodies |
| Brute force | Identity lockout (5 failures → 15 minutes, escalating), plus a per-IP and per-account rate limit on sign-in, reset and two-step endpoints; sign-in responses never reveal whether an account exists |
| MFA | TOTP authenticator apps (Identity's authenticator key) + 10 single-use recovery codes, hashed at rest; MFA **required** for the Owner before any admin page loads |
| Revocation | Security stamp validated every 5 minutes; password change, MFA change, "sign out everywhere" and role changes rotate the stamp; a session list (`AdminSessions`) lets Linda end one device |
| Data Protection | Keys persisted to SQL Server (`PersistKeysToDbContext`) so cookies and tokens survive restarts and multiple instances; key-at-rest encryption with a certificate where the host supports it |
| Provisioning | **No sign-up endpoint and no default account.** An operator runs a one-time command (`MopBoss.Server provision-owner --email …`) against the target database; it creates the Owner with no password and prints a single-use setup link (valid 30 minutes) where Linda sets her password and MFA. The command refuses to create a second Owner unless explicitly told to |
| Recovery | Password reset by emailed single-use link (30 minutes), MFA still required afterwards; lost phone → recovery code; lost both → operator re-runs the provisioning reset (documented runbook, audited) |
| Roles | `Owner` now; `Staff` defined but unused. Permissions are explicit claims (`Requests.View`, `Requests.Edit`, `Content.Edit`, `Content.Publish`, `Media.Manage`, `Alerts.Resolve`, `Settings.Manage`, `People.Manage`); policies require permissions, not role names. Only an Owner can change roles, with password re-entry; the last Owner cannot be removed or demoted |
| Audit | Every sign-in (success and failure), MFA change, password change, role change, status change, note, publish, restore, upload, archive, retry and resolution writes an `AdminAuditEvents` row |

### 3.2 Data model (proposed; migrations only after approval)

New tables, plus Identity's standard tables:

| Table | Purpose and key columns |
| --- | --- |
| `ServiceCatalog` | Stable service registry. `Id`, `Key` (immutable slug, unique), `Name`, `IsOfferedInQuoteForm`, `IsShownOnWebsite`, `SortOrder`. Updated when the Services content is published |
| `QuoteRequests` (changed) | Add `ServiceId` (FK, nullable for legacy rows) while **keeping the existing `Service` text** as the name the customer saw. Add `QuotedPrice decimal(10,2)`, `ScheduledForUtc`, `FollowUpDueUtc`, `CancelReason`. Existing rows backfilled by name match; unmatched rows keep text only |
| `QuoteActivity` | Append-only history. `QuoteRequestId`, `Kind` (StatusChanged, Note, FollowUp, PriceRecorded, AlertRetried, AlertResolved), `FromStatus`, `ToStatus`, `Text` (≤ 2000), `ActorUserId`, `CreatedAtUtc`. Notes are never edited or deleted; corrections are new notes. The runtime identity gets no UPDATE/DELETE on this table |
| `ContentDocuments` / `ContentRevisions` | Versioned public content, one document per area: `home`, `about`, `services`, `gallery`, `testimonials`, `business`, `announcements`. A revision holds schema-validated JSON (`BodyJson`, size-capped), `State` (Draft / Published / Superseded), `Version`, `BasedOnVersion`, `CreatedBy/At`, `PublishedBy/At`. At most one draft per document |
| `MediaAssets` | `Id`, `StorageKey`, sanitised `OriginalName`, `ContentType`, `Width`, `Height`, `Bytes`, `Sha256`, `AltText`, `Category`, `Status` (Active / Archived), `Variants` (JSON), `UploadedBy/At`. Usage is computed from draft and published content, so it can't drift |
| `AdminAuditEvents` | `OccurredAtUtc`, `ActorUserId`, `Action`, `TargetType`, `TargetId`, `Summary` (references and counts only, never customer contact data), `Succeeded`, hashed client IP. Insert-only for the runtime identity |
| `AdminSessions` | One row per signed-in device for the device list and targeted sign-out |
| `DataProtectionKeys` | ASP.NET Core Data Protection key ring |

Why documents for content: each page has a fixed shape owned by the site's components, so a
typed, versioned JSON document per area gives draft, preview, publish, history and restore
with one mechanism, and it cannot hold HTML or script (schemas allow plain strings, the
restricted rich-text node set, asset IDs and internal link targets only). Things other
records point at get real tables: services (`ServiceCatalog`), media files and the audit trail.

Historical integrity: a quote keeps the service **name it was submitted with** and the stable
`ServiceId`. Renaming a service changes `ServiceCatalog.Name` only. Services that have been
requested can be hidden, never deleted (FK with `NO ACTION`).

Least privilege: the runtime identity gets SELECT/INSERT/UPDATE on the new mutable tables,
INSERT/SELECT only on `QuoteActivity` and `AdminAuditEvents`, and DELETE only where
Identity requires it (tokens, logins). `least-privilege.sql` and its SQL test are extended
to match. Environment isolation, migration guards, readiness and container-only tests stay
as they are.

### 3.3 Admin API surface (all under `/api/admin`, all authorised server-side)

- Requests: list with search, filters and paging (server-side); detail; change status (with
  allowed transitions validated); add note; record price; log follow-up.
- Alerts: list by state; **retry** (only `Failed` → `Pending`, resets attempts, always to the
  configured alert address; the endpoint takes no recipient); **mark handled** (only
  `Failed` → `HandledManually`, reason required). Both write `QuoteActivity` and audit rows.
  Failure reasons are mapped from stored codes (e.g. `SmtpCommand:…:550`) to plain sentences
  on the server; raw codes, exceptions and stack traces are never returned.
- Content: get draft/published, save draft (with `BasedOnVersion` conflict check), discard
  draft, publish, list revisions, restore revision as draft.
- Media: upload, list, update alt text/category, replace, archive (refused while in use).
- Account: profile, password change, MFA setup/verify/disable, recovery codes, sessions.
- A test enumerates every admin endpoint and asserts 401 when signed out, 403 without the
  permission, and 400 without an antiforgery token.

### 3.4 Public website integration

- **Published content only.** `GET /api/content/published/{area}` returns the current
  published revision, shaped for the site (no drafts, notes, actors, customer data or
  internal IDs beyond asset IDs). Media is served only for assets referenced by published
  content.
- **Rendering stays static.** Pages remain prerendered Server Components. Content fetches use
  the `'use cache'` directive with `cacheTag('content:<area>')`. Publishing calls a signed
  (HMAC, shared secret) revalidation endpoint on the site, which runs `revalidateTag`. The
  live site updates in seconds without a redeploy, and visitors still get static HTML.
- **Fallbacks so a database outage never takes the site down.** Cached pages keep serving
  if the API is unavailable (failed revalidation keeps the last good page). At build time,
  if the API is unreachable, the build uses a last-known-good snapshot committed by the
  publishing pipeline, else the current typed defaults in `src/content` (which become the
  schema source and seed). The quote form keeps its own reliability path: submission goes to
  the API as today, and an outage shows the existing "call Linda" message.
- **Fidelity.** Editors fill slots in the existing components; they do not change layout,
  colours or interactions. Field limits come from what fits the approved design (for
  example, the hero headline limit). Null facts still render nothing; structured data is
  generated from published business info with the same "never invent" rules and no ratings.
- **Quote form.** Service choices come from published services with "Offer in quote form";
  the API validates against `ServiceCatalog` (active and offered) instead of the JSON file,
  with the other choices (property, size, frequency) unchanged.
- **Preview.** Uses Next.js Draft Mode, enabled only through an admin route that checks the
  session server-side, so Linda previews the **real pages** with her draft content. The
  preview response is `no-store` and never cached publicly.
- **Announcements.** Rendered as a small banner from the published `announcements` document,
  filtered by start and end time at request time through a short-lived cache tag, so they
  start and stop on schedule.
- **Images.** Variants (WebP plus JPEG fallback, 480/960/1600/2400 px) with content-hashed
  URLs and `immutable` caching; `next/image` loads them from the same origin; CSP stays
  `img-src 'self'`.

### 3.5 Media pipeline and storage

- `IMediaStorage` abstraction (`Save`, `OpenRead`, `Delete`, `Exists`). Launch
  implementation: a persistent filesystem directory configured by `Media:Root`, outside both
  the API and website deployment folders, included in backups. An S3-compatible provider can
  be added later without schema changes.
- Upload endpoint only: 20 MB request limit, max 10 files per request, auth + antiforgery.
- Validation by **content, not name**: magic-byte sniffing, then a full decode with
  dimension (≤ 12,000 px a side) and pixel-count (≤ 50 MP) limits to stop decompression
  bombs. Allowed: JPEG, PNG, WebP, HEIC/HEIF. Everything else, including SVG, PDF and
  executables, is refused with a plain message.
- **Every image is re-encoded**; original bytes are never served. Auto-orient, strip all
  metadata (EXIF, GPS, XMP, IPTC), convert to sRGB, generate variants. Stored under random
  keys; file names are display-only.
- Image library: **Magick.NET** (Apache-2.0, HEIC support, resource limits) is the proposed
  dependency. It needs your approval as a new package. Alternatives: NetVips (MIT, libvips
  LGPL); SkiaSharp (MIT, no HEIC without extra work).

### 3.6 Notification management

Reuses the outbox exactly. Linda's views map to statuses: Sending soon = `Pending`, Emailed =
`Sent`, Needs you = `Failed`, Handled another way = `HandledManually`. `Suppressed` exists
only outside production and is not shown to Linda. Retry and resolve use the same rules as
`database/operations-recovery.sql` (Failed only, row-count checked, audited), now through
an API method so Linda never needs SQL. The dashboard counts and readiness check stay
consistent with the worker's reminder log.

---

## 4. Launch scope versus later

| Mandatory for launch | Optional, later |
| --- | --- |
| Owner account provisioning, sign-in, sign-out, password reset, MFA with recovery codes, lockout, session list and revocation, audit log | Staff accounts and invitations (roles and permissions exist from day one) |
| Dashboard (counts, needs-you-today, activity, alert status, content completion) | Email or SMS digests, push notifications |
| Quote list (search, filters, paging), detail, status changes, notes, price, follow-ups with due dates, call/text/email links, full history | Follow-up reminder emails; calendar export (.ics) for scheduled jobs |
| Request alerts: list, retry, mark handled | Changing the alert address in the admin (launch: set by configuration; design shown) |
| Content editing with draft, preview, publish, versions, restore, discard for Homepage, About, Services, Gallery, Testimonials, Business info, Announcements | Side-by-side version comparison; scheduled publishing |
| Media library with safe upload pipeline, alt text, usage, replace, archive | Bulk upload, cropping and focal point, S3-compatible storage |
| Public site reading published content with revalidation and fallbacks | Per-section analytics (would need a privacy decision) |
| Phone-first layouts for every screen | Installable app (PWA) |

Out of scope (as instructed): payroll, staff tracking, payments, invoicing, accounting,
scheduling engine, any paid service.

---

## 5. Delivery plan (after approval)

1. **Foundation**: Identity, cookie auth, antiforgery, MFA, provisioning command, Data
   Protection key store, audit log, admin shell and sign-in screens. Endpoint authorisation
   test.
2. **Requests**: `QuoteActivity`, new quote columns, list/detail/status/notes/price/
   follow-ups, alerts retry/resolve.
3. **Content**: documents and revisions, schemas, editors, preview (Draft Mode), publish with
   revalidation, fallbacks; move typed content into seeds and schemas.
4. **Services, gallery, testimonials, business info, announcements**, `ServiceCatalog` and quote
   validation switch.
5. **Media** pipeline and storage.
6. Hardening: least-privilege update, Playwright admin journeys (phone and desktop, three
   engines), accessibility checks, load-shedding checks, docs and runbooks.

Each step ships with reviewed migrations (scripts regenerated, never applied by me), tests on
disposable SQL Server containers, and no access to MB-Dev or MB-Prod.

## 6. Decisions needed from you

1. **Approve the design** (or list changes) and the launch scope in §4.
2. **Same-origin routing**: confirm the host can route `/api/*` to the API on the site's domain
   (otherwise use the Next.js rewrite fallback).
3. **Image library**: approve Magick.NET (or choose NetVips/SkiaSharp).
4. **Reset email sender**: password-reset and security emails reuse the existing SMTP account
   (no new service). Confirm.
5. **Alert address**: keep it in configuration for launch (recommended) or include the
   in-app change flow.
6. **Branch**: where the design and, later, implementation should live (PR #1 is still open
   and unmerged).
