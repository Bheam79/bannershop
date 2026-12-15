# BannerShop — Dev Notes for Claude

## Stack
- **Backend**: C#.NET 10, ASP.NET Core Web API, EF Core 9 + Pomelo MySQL (MariaDB)
- **Frontend**: Vue 3 + Vite + Tailwind CSS v4 (uses `@tailwindcss/vite` plugin — NOT `tailwind.config.js`)
- **Database**: MariaDB 11 (container managed via `cb docker`)
- **Solution file**: `BannerShop.slnx` (new `.slnx` format, not `.sln`)

## Dev container DB setup
The MariaDB container is a sibling, accessible by IP (not hostname from dev container):
```bash
cb docker run mariadb:11 --name db -v /workspace/mariadb-data:/var/lib/mysql \
  -e MYSQL_ROOT_PASSWORD=root_dev -e MYSQL_DATABASE=bannershop \
  -e MYSQL_USER=bannershop -e MYSQL_PASSWORD=bannershop_dev
DB_IP=$(cb docker exec db hostname -I | tr -d ' ')
# Update appsettings*.json to use $DB_IP instead of localhost/hostname
```
Current DB IP: `10.89.8.2` (changes each time the container restarts — re-read with the `DB_IP=$(cb docker exec db hostname -I | tr -d ' ')` snippet above; appsettings.json is hard-coded to a previous IP and may need updating).

## EF Core migrations
The `DesignTimeDbContextFactory` reads `BANNERSHOP_DB` env var:
```bash
BANNERSHOP_DB="Server=10.89.7.2;Port=3306;Database=bannershop;User=bannershop;Password=bannershop_dev;" \
  dotnet-ef migrations add <Name> \
  --project BannerShop.Infrastructure --startup-project BannerShop.Api --output-dir Data/Migrations

BANNERSHOP_DB="..." dotnet-ef database update \
  --project BannerShop.Infrastructure --startup-project BannerShop.Api
```
**Do NOT use `ServerVersion.AutoDetect()`** — it tries to connect at design time. Use `new MariaDbServerVersion(new Version(11,0,0))`.

## Swashbuckle version conflict
`Microsoft.AspNetCore.OpenApi` v10 brings in `Microsoft.OpenApi` v2.0 which conflicts with Swashbuckle 6.x. We removed `Microsoft.AspNetCore.OpenApi` from the API project and use only `Swashbuckle.AspNetCore` 6.9.0.

## Frontend
- Tailwind v4: no `tailwind.config.js` — configured via `@theme {}` in `main.css`
- API calls: all via `/api` proxy in Vite dev server (proxied to `localhost:5000`)
- Auth store: `localStorage` backed JWT + refresh token

## Production (`make up` / `make down`) — BANNERSH-30
Top-level `Makefile` stands up the full stack on any Linux host with `docker`, `dotnet`, `npm`, `systemctl`, `openssl` in PATH. MariaDB runs as a Docker container; backend (which now also serves the SPA from `BannerShop.Api/wwwroot/`) runs as a `systemctl --user` service.

- Ports: backend `:17080`, MariaDB `127.0.0.1:17006` (both in the 17000–17100 range).
- Layout under `$HOME/.local/share/bannershop/{app,data,secrets}` and unit at `$HOME/.config/systemd/user/bannershop.service`. Installation now enables and verifies `loginctl` lingering for the deployment user (BANNERSH-315); denied host policy produces an administrator command, never automatic sudo. Existing installs can run `make enable-boot` without rebuilding. `systemctl --user` commands must run as that same user.
- Secrets (DB password, JWT key, admin password) are generated on first run via `openssl rand`, kept mode 0600 under `secrets/`, and reused on subsequent `make up`.
- The Vite build is copied into `BannerShop.Api/wwwroot/` at publish time so a single ASP.NET process serves `/api/*` and the SPA (with `MapFallbackToFile("index.html")` for client-side routes — only registered when the file exists, so tests/dev are unaffected).
- `Program.cs` auto-runs `db.Database.Migrate()` only in `Development` or `Production` environments — `Testing` (used by `TestWebApplicationFactory` with the InMemory provider) is skipped because InMemory doesn't support migrations.

## Build commands
```bash
# Backend
dotnet build /workspace/repo/BannerShop.slnx

# Frontend
cd /workspace/repo/frontend && npm run type-check
cd /workspace/repo/frontend && npm run build-only

# Run backend (after starting DB)
cd /workspace/repo/BannerShop.Api && dotnet run
```

## Coverage testing (BANNERSH-195)

### Unit test coverage (C# / Coverlet → HTML)
```bash
# Install local tool once (dotnet-tools.json tracks the version):
dotnet tool restore
# Run tests + generate HTML report → coverage-report/index.html
bash scripts/test-coverage.sh
# or:
make test-coverage
```
- Uses `coverlet.collector` (already in `BannerShop.Tests.csproj`) + `dotnet-reportgenerator-globaltool` (local tool, pinned in `dotnet-tools.json`).
- Output: `TestResults/` (Cobertura XML) + `coverage-report/` (HTML).

### E2E coverage (Vue/TS frontend / Istanbul → HTML)
```bash
# Requires API backend already running on localhost:5000
bash scripts/e2e-coverage.sh
# or:
make e2e-coverage
```
- `vite-plugin-istanbul` instruments the frontend when `VITE_COVERAGE=true`; normal builds are unaffected.
- Each Playwright test extracts `window.__coverage__` via the `e2e/helpers/fixtures.ts` extended `test` fixture.
- Global teardown (`e2e/helpers/global-teardown.ts`) merges all per-test JSON files and generates `e2e/coverage/index.html`.
- All spec files import `test`/`expect` from `../helpers/fixtures` (drop-in replacement for `@playwright/test`).

## Ports
- Backend API: `http://localhost:5000` (or port 80 via container)
- Frontend dev: `http://localhost:5173` → mapped to `31780` on host? (Vite on :5173 exposed on :80 → host :31780)

## Seeded data
- 2 materials (160cm/400g and 180cm/680g), 7 banner sizes, 5 pricing parameters
- Seed is in `BannerShopDbContext.SeedData()` — applied via migration

## Parcel preview in checkout (BANNERSH-180)
`POST /api/shipping/parcel-preview` returns the parcel `L × W × H + weight`
that will be sent to Bring for a given `(bannerSizeId, customWidthCm, qty,
packingMode)` — no postal code, no carrier call. `CheckoutView` calls it on
mount for both Folded and Rolled so the customer sees the actual dims under
each Pakkemetode radio before entering a postal code.

The packaging-weight default in `ParcelCalculator` was lowered from 500 g →
**200 g** (matches Michael's measured packaging). The seeded
`shipping_packaging_weight_g` pricing parameter still ships at 500 g in old
migrations, so the displayed weight on existing installs reflects whatever
the admin has stored — update via `/admin/pricing` to surface the new 200 g
default end-to-end.

## Bring shipping (BANNERSH-143)
`BringOptions` ships with the production Mybring credentials hardcoded as defaults
(uid `post@beatgrid.no`, customer number `20027039252`, rates endpoint
`https://api.bring.com/shippingguide/v2`). Override via `Bring:*` in appsettings.
The `ParcelCalculator` supports two customer-selectable packing modes via
`PackingMode { Rolled, Folded }`:
- **Rolled**: L = `min(width,height) + 2 cm`; W = H = `(9 + 0.5 × longSideMeters) × √qty`
- **Folded**: 50 × 60 cm flat; H = `(10 + 1 × longSideMeters) × qty`

`ShippingEstimator.vue` exposes the radio toggle; `CreateOrderDraftRequest.PackingMode`
threads the choice to `OrderService` so the server-side quote matches what the
customer saw. **`TestWebApplicationFactory` re-registers `MockShippingService`** —
because Bring is now considered configured by default, tests would otherwise hit
the live API. Persisting the choice on the `Order` entity for fulfilment is filed
as a follow-up.

## Range-based pricing rules (BANNERSH-255)
`BannerSize` is now a pricing-rules table: each row defines a
`(material × widthRange × heightRange)` and either a `FixedPrice` OR a
`(PricingHeightCm × PricingMultiplier)` formula. The customer always submits
their actual `widthCm`/`heightCm` and the server (or
`IPricingService.FindCheapestAsync`) picks the cheapest matching rule across
the catalogue.

- Old fields removed: `WidthCm`, `HeightCm`, `IsCustomWidth`, `IsCustomHeight`.
- New fields: `MinWidthCm`, `MaxWidthCm`, `MinHeightCm`, `MaxHeightCm`,
  `PricingHeightCm`, `PricingMultiplier`. `FixedPrice` short-circuits both the
  formula AND the multiplier.
- Seed encodes 1×/2×/3× panel-gluing tiers per material via the height ranges
  (e.g. 400g material: 1–154 → ×1 @ pricingHeight 154; 154–300 → ×2; 300–450 → ×3).
- `IPricingService.CalculatePriceAsync(BannerSize rule, int widthCm, int heightCm)`
  is the entry point — the old `(BannerSize, int?, int?)` overload is gone.
- `OrderItemInputDto` carries `WidthCm` + `HeightCm` directly. `BannerSizeId` is
  optional — the server falls back to `FindCheapestAsync` when omitted (with
  optional `MaterialId` pin). The `OrderItem.CustomWidthCm` DB column is kept
  for back-compat and is now always populated with the actual width.
- `ParcelCalculator.CalculateAsync` takes
  `(int widthCm, int heightCm, int materialWeightGsm, int qty, PackingMode)` —
  no BannerSize lookup. Shipping endpoints now accept
  `{ materialId, widthCm, heightCm, qty, packingMode }`.
- `GET /api/sizes/price?widthCm=X&heightCm=Y[&materialId=Z]` returns the
  cheapest match plus the resolved `sizeId` for cart persistence.
- Tests use `DbHelper.MakeSizeRule(...)` instead of the old
  `MakeStandardSize`/`MakeCustomWidthSize` helpers.

The BANNERSH-88 panel multiplier in `PricingService.PanelsNeeded` is **gone** —
panel multipliers are now encoded in the rules table directly (admin sets
`PricingMultiplier = 2/3/…` for the appropriate height tier).

BANNERSH-272 finished the cleanup: `Material.MaxBannerWidthCm` and the
`banner_panel_overlap_cm` pricing parameter (id 15) were deleted from the
schema/DTOs/admin form and a `RemoveMaxBannerWidthAndPanelOverlap` migration
drops the column + the seed row. All panel-count behaviour now lives in
`BannerSize.PricingMultiplier`.

## Banner builder (BANNERSH-15)
- File uploads land under `FileStorage:BasePath` (default `/workspace/uploads`) and are served via StaticFiles at `FileStorage:PublicUrlPrefix` (default `/uploads`).
- `IImageProcessingService` uses `SixLabors.ImageSharp` for raster ops and `PDFtoImage` for PDF→PNG (first page only, 200 DPI).
- `PDFtoImage` v4 has int-page overloads marked obsolete — use the `Index`-based overload.
- Dimension math lives in pure helper `BannerDimensions` (covered by unit tests in `BannerDimensionsTests`).
- Only `SixLabors.ImageSharp` (3.1.5) is referenced — `SixLabors.ImageSharp.Drawing` is NOT, so `Fill`/`DrawText` extensions on `IImageProcessingContext` are unavailable. Use `Image<Rgba32>` constructor with a fill colour, or `Mutate(ctx => ctx.Crop(...))` for crops.

## Banner wizard consolidation (BANNERSH-189)
`AiBannerBuilderView.vue` is now a dual-mode wizard — both `/banner-builder/ai`
and `/banner-builder/manual` route to it. The mode is derived from the URL via
`route.path.endsWith('/manual')`. Manual mode (a) skips the OpenAI call and
generates a canvas-based "Ditt banner" placeholder (sized by the chosen ratio)
that also feeds `aiImageNaturalRatio` so the quality picker works, (b) hides the
credit badge / paywall / regenerate UI, (c) filters past designs by
`mode === 'Manual'` (clicking a past Manual design routes to its account detail
page rather than reopening in the wizard), (d) requires the portrait photo, and
(e) "Gå videre" calls `createManualRequest` to persist the request and adds the
banner + 495 kr designer-fee lines to the cart. The legacy
`ManualBannerBuilderView.vue` was deleted.

## Order creation contract (BANNERSH-249)
**No `Order` row is created before the customer clicks "Betal" in the cart.**
`DesignRequestService.CreateManualRequestAsync` and `PersistAndEnqueueAsync` (AI)
only persist the `DesignRequest`; the `Order` is minted by
`OrderService.CreateDraftAsync` when the user reaches PaymentView. Pre-249 those
two methods each spawned an upfront Order (Manual=Draft+495+banner,
AI=Paid+TotalNok=0 tracking shell) which polluted "Mine ordrer" with rows per
generation attempt.

Manual flow specifics:
- Cart has **one** line item per banner — the 495 kr designer fee is bundled
  into that banner's `LineTotalNok` server-side (computed from
  `DesignRequest.PriceNok`, charged once per DR, NOT per quantity).
  `OrderItemDto.ManualDesignFeeNok` exposes the bundled fee for display.
- `CartItem.manualDesignFeeNok` is the client-side mirror so the cart subtotal
  matches what `CreateDraftAsync` computes. Frontend cart never sends a separate
  "fee-only" line (that approach was tried and reverted within 249).
- AI activation fee (95 kr / +20 credits) is suppressed when the linked DR is
  Manual — only AI DRs trigger it.
- Each item's `DesignRequestId` is linked back to the new Order
  (`dr.OrderId = order.Id`) by `CreateDraftAsync` itself.

Duplicate-order prevention:
- `checkout.draftOrderId` + `draftCartHash` (localStorage, key
  `bannershop_draft_order`) caches the last-minted draft. When PaymentView is
  re-mounted with the same cart hash, the next pay click calls
  `retryOrderPayment(orderId)` instead of `createOrderDraft(...)`. Pre-249,
  every PaymentView re-mount minted a fresh Draft row.
- `useCartStore.cartHash` is keyed on the fields that affect server pricing
  (size, custom width, qty, eyelet, designId, designRequestId, manualDesignFee,
  skipCustomSurcharge). Mutating any of those invalidates the cached draft.

Per-item display (BANNERSH-249):
- `OrderItemDto.DesignPreviewUrl` / `DesignDownloadUrl` / `DesignSource`
  ("Ai"/"Manual"/"CustomUpload"/"None") are populated by `OrderMapper.MapItem`
  from the linked `BannerDesign` (custom upload) or `DesignRequest` (AI/Manual).
- Both `account/OrderDetailView.vue` and `admin/OrderDetailView.vue` render one
  section per `OrderItem` so multi-banner orders show each banner's preview +
  design file. Manual just adds a "Designhonorar" row in the per-item breakdown.
  The three legacy order-level type-specific blocks (CustomBanner / AiBanner /
  ManualDesign sub-objects) are still populated for back-compat but the UI no
  longer uses them.
- `OrderQueries.LoadFullOrderAsync` includes `Items → DesignRequest` so the
  mapper can access mode/price without an extra round-trip.

## Manual design requests (BANNERSH-19 / BANNERSH-104)
- `POST /api/design-requests/manual` charges the customer **design fee (495 kr) + physical-banner production cost** in a single Stripe PaymentIntent. Pre-BANNERSH-104 only the 495 kr design fee was collected, which silently left the printed banner unpaid.
- `DesignRequest.PriceNok` stays the design fee (495). New columns `BannerPriceNok`, `BannerSizeId`, `CustomBannerWidthCm` hold the production cost breakdown (migration `AddBannerPriceToManualDesignRequest`).
- Banner cost is resolved server-side from the chosen `AspectRatio` (`18:9` → 300×150 standard size; `16:9` → 266×150 via custom-width size). Mirrored on the frontend in `ManualBannerBuilderView.pickBannerSize` — keep the two in sync. If no `BannerSize` matches (e.g. catalog not seeded in tests), the service logs and degrades to design-fee-only pricing rather than crashing.
- `CreateDesignRequestResponseDto` now also returns `designPriceNok` + `bannerPriceNok` so the wizard's summary panel renders the line items without recomputing.

## Parallel image generation (BANNERSH-297)
`IAiImageService` now resolves to `ParallelCliImageService`: Codex and Grok native
image tools run concurrently, with independent timeouts (`ImageCli:TimeoutSeconds`,
default 360). One credit buys the pair; if neither yields a valid banner, the
charge/free attempt is refunded. Results are separate `BannerGeneration` rows
(`Provider` column, `AddImageGenerationProvider` migration); the existing activate
endpoint synchronizes preview and print paths when the customer chooses.

Connect both accounts under `/admin/settings`. Device login and refresh use each
provider's CLI and store complete auth JSON in masked `*_image_cli_credentials`
DB rows; child processes use private temporary homes with no inherited API keys
or service credentials. Verified CLI versions: Codex 0.154.0 and Grok 1.0.30.
`grok login --device-auth` works; adding `--oauth` fails because those flags conflict.
Executable paths are configurable via `ImageCli:CodexExecutable` / `GrokExecutable`.
`make up` (also `make build` / `make install-image-clis`) installs pinned
Codex 0.154.0 and Grok 1.0.30 npm packages under
`$HOME/.local/share/bannershop/cli`, reusing matching installations without npm
network calls. Requires Node 20+; never uses sudo or changes global CLI copies.
Override `CODEX_VERSION`, `GROK_VERSION`, or `IMAGE_CLI_PREFIX` via make variables.
Production config uses absolute executable paths; the systemd unit includes the
installer's Node directory in PATH so npm shims also work with nvm. Installation
does not log in: connect accounts with native image access in `/admin/settings`.
BANNERSH-301 follow-up: CLI installation runs before unrelated `check-tools`
failures and always logs its source/install paths. Grok 1.0.30's npm postinstall
writes outside `--prefix` unless `GROK_HOME` is set; the installer scopes that
variable to `<prefix>/grok-install` for npm only, preserving personal CLI config
and per-request auth homes. `bash scripts/verify-image-cli-install.sh` is an
isolated deployment smoke with stubbed npm/Docker/build/systemd (no project suite).
BANNERSH-298 removed the fal.ai implementation, config, and credential row. BANNERSH-312 reintroduces the masked `fal_api_key` solely for admin order 2x/4x SeedVR seamless downloads, not customer image generation. PNGs and durable queue handles are cached by source-content hash + scale under `FileStorage:LocalRoot/admin-upscales`; `scripts/verify-order-upscale/README.md` covers standalone offline checks and failed-job recovery.
The `claude_flux_*` setting keys remain for compatibility with saved admin prompts;
new defaults are provider-neutral and the removal migration preserves custom text.
Copyright-alternative instructions are appended after prompt refinement
and also included in the CLI instruction, including for existing admin prompts.

BANNERSH-300 adds browser OAuth for Grok in the same admin panel, with device-code
login as a fallback. The admin pastes Grok's code or full loopback return URL;
`ImageCliRuntime` relays it only to the active CLI callback, leaving PKCE, token
validation and refresh with Grok. Piping codes to stdin does not work: Grok only
reads OAuth paste input from a TTY. Targeted offline verification:
`dotnet run --project scripts/verify-grok-oauth/VerifyGrokOAuth.csproj`
(`GROK_OAUTH_CHECK_PORT` selects the local fixture port, default 10013).

BANNERSH-304: `ImageProviderPrompts` keeps Codex/Grok instructions separate; Grok
portrait requests explicitly require an unchanged photographic cutout, including
an override after the refined brief. `/admin/settings/prompts` reads the runtime
builders/defaults and Claude DB overrides (no credentials), plus model selection:
Claude's configured alias, and unpinned/unreported Codex/Grok model versions.
`dotnet run --project scripts/verify-image-cli -- prompts-only` checks prompt
transport/catalogue with fake CLIs; it does not verify real-image likeness.

BANNERSH-326 checks saved Codex/Grok logins at startup and hourly with short
text-only turns in the same isolated credential homes as generation. Admin
settings distinguish reauthentication from an inconclusive check. Rejected
logins trigger one combined email per UTC day to `michael@sloged.al` through
the existing SMTP configuration; the last successful send day is stored in
`system_settings`. `dotnet run --project scripts/verify-image-cli -- credential-health`
checks this offline.

## AI design requests (BANNERSH-19)
- `DesignRequest` + `DesignRequestRevision` entities + `AddDesignRequests` migration ship with this task (BANNERSH-26 is the consolidated foundation task — was still TODO when this was done, so the entities were added here).
- Stripe webhook (`payment_intent.succeeded`) calls BOTH `OrderService.MarkPaidAsync` and `DesignRequestService.MarkPaidAndEnqueueAsync` — the latter looks up by PaymentIntentId, ignores misses, and enqueues a job. Design-request PaymentIntents use `orderId = -designRequestId` metadata so order-lookups by id won't accidentally hit them.
- AI pipeline runs in `DesignRequestJobProcessor` (BackgroundService) reading from `IDesignRequestJobQueue` (in-process `Channel<int>`). No external queue dependency for v1 volumes.
- **BANNERSH-290: portrait references.** image requests name the attached portrait as `@image1`; the pipeline re-appends non-negotiable identity + exact customer-text constraints after prompt refinement. Anonymous portrait uploads are resolved by `(BannerDesign.Id, IpAddress)`, Generate is disabled while an upload is pending, and a requested-but-missing portrait now fails/refunds rather than silently falling back to text-to-image.
- **BANNERSH-127 (historical):** `OpenAiImageService` supported DB-first image model/quality overrides. It is no longer the registered image provider; those two settings were removed.
- No Replicate upscaling runs on the customer pipeline — `NoopUpscalingService` returns input unchanged. `IPhotoCompositor` remains a stub because portraits are passed to the image providers.
- **BANNERSH-287: `moderation_block` and quota errors.** `OpenAiImageService.ReadOrThrowAsync` detects two OpenAI failure codes and stores a distinguishable sentinel in `DesignRequest.LastError`: `429 insufficient_quota` → `"openai_quota_exceeded"` (billing quota exhausted — check https://platform.openai.com/settings/organization/billing/overview, not something visible anywhere in our own DB/admin panel), and `400 moderation_block` → `"moderation_block: <OpenAI's own error.message>"`. Before BANNERSH-287 the moderation sentinel was the bare literal `"moderation_block"` with the real reason discarded, and the frontend *always* showed a hardcoded "this looks like a copyrighted character" explanation — misleading when the actual trigger was something else (most plausibly here: the uploaded portrait being flagged for depicting a real, identifiable person during `/v1/images/edits`). The admin design-request detail page shows `LastError` verbatim, so the real OpenAI reason is now visible there for diagnosis; customer-facing copy in `BannerBuilderStep3.vue` / `BannerGenerationInlineArea.vue` stays generic (mentions both copyright AND the uploaded photo as possible causes) and matches via `.startsWith('moderation_block')`, not exact equality.
- **BANNERSH-57: Real-ESRGAN 4x upscaler** (`Services/DesignRequests/Replicate/RealEsrganUpscalingService.cs`) calls Replicate `nightmareai/real-esrgan`. Registered only when `Replicate:ApiToken` is set; injected into `AdminDesignRequestService` as a constructor-optional dependency. Triggered via `POST /api/admin/design-requests/{id}/upscale?scale=4` — writes a new file alongside the original and repoints `FinalCroppedStoragePath`. The customer-facing `IUpscalingService` DI registration stays `NoopUpscalingService` (this is order-backend only).
- **BANNERSH-61 / BANNERSH-291: prompt refinement.** `IPromptRefinementService` sits between `BannerPromptService.BuildPrompt` and `IAiImageService.GenerateAsync`. The registered `ClaudeCliPromptRefinementService` invokes `claude -p` statelessly with tools disabled, using `system_settings.claude_code_oauth_token` (or `CLAUDE_CODE_OAUTH_TOKEN` when the DB setting is blank). Its main instruction and all eight category directions are seeded `claude_flux_*` settings editable under `/admin/settings`; missing rows fall back to the same built-in defaults. Refiner failures never block generation and return the deterministic base prompt.
- **BANNERSH-293: Claude OAuth lifecycle.** `/admin/settings` can run the Claude Code PKCE copy/paste flow; access/refresh/expiry values stay in masked `system_settings` rows and `ClaudeOAuthRefreshService` rotates them before expiry. Saving a manual setup-token clears prior refresh metadata. Claude credentials are always seeded blank; `CLAUDE_CODE_OAUTH_TOKEN` remains the environment fallback.
- **BANNERSH-83: AI banner wizard UX (free-first surfacing).** `AiBannerBuilderView` now reads `/api/ai-credits/me` on mount (both `creditsRemaining` and `hasUsedFreeGeneration`) and uses it to (a) label the Generate button accurately ("Generer banner gratis" / "Generer banner (1 kreditt)" / "Kjøp kreditter for å generere") and (b) open the paywall modal *before* posting when the call is known to 402 — the previous "I clicked the FREE button and got a popup" flow is gone. After a banner is ready, "Generer ny versjon" is demoted to a tertiary action; the primary secondary CTA is "Tilbake og endre detaljer" which clears `currentDesignRequest` / `designRequestId` / the `ai_banner_draft_id` localStorage key and jumps back to step 2 with inputs preserved. A new "Tidligere genererte banner" gallery (also embedded inside the paywall) renders the user's prior AI designs as cards — clicking one loads the detail and lands on the ready phase. The list endpoint `GET /api/design-requests` was extended with `previewUrl` (resolved server-side via `BannerFileStorage.PublicUrlFor`), `personName`, and `themeDescription` to feed the gallery without an extra round-trip; the AccountDesignRequestsView ignores the new fields.
- **BANNERSH-67: free-first AI request flow.** `POST /api/design-requests/ai` is now `[AllowAnonymous]` + `[ServiceFilter(typeof(BotProtectionFilter))]` and no longer creates a Stripe PaymentIntent. `DesignRequest.UserId` became nullable and `IpAddress` (varchar 45) was added (migration `AddDesignRequestAnonymousFields`). Anonymous callers get 1 free generation per IP per rolling 30 days (`IAiCreditService.IsAnonymousEligibleAsync`); auth callers get 1 free per user (`User.HasUsedFreeAiGeneration`) then must consume credits. 402 paywall response carries `{ reason, creditsRemaining, paywallOptions: { creditPackPriceNok, creditPackCount, bannerOrderActivationFeeNok, manualDesignerUrl, uploadOwnUrl } }` sourced from `PricingParameter` keys seeded by BANNERSH-65. `MarkPaidAndEnqueueAsync` for `mode=Ai` is now a dead-code guard (log + no-op) — only Manual requests still go through Stripe. The pipeline buckets anonymous file output under user "0" via `request.UserId ?? 0`. Frontend (`apiClient`, `createAiRequest`) still expects the old `{ clientSecret, totalNok }` shape — owner of follow-up BANNERSH-69 should rewire it to `{ requiresAuth, creditsRemaining }`.
- **BANNERSH-162: quality/size picker placement + image-ratio-driven sizing.** In `AiBannerBuilderView`, the "Velg kvalitet og størrelse" block is rendered *below* the generated preview (not above it) and is hidden until `genPhase === 'ready' && currentDesignRequest.previewUrl`. The displayed widths come from `aiImageAspectRatio` (preferred: `aiImageNaturalRatio` captured by the preview `<img>`'s `@load` handler; fallback: parsing `currentDesignRequest.aspectRatio` as `WxH` or `A:B`). High → 150 cm tall × `round(150 × ratio)` wide; Good → 180 cm tall × `round(180 × ratio)` wide; Custom width ↔ height are linked via the same ratio (lock cleared on `nextTick` so Vue's same-value skip doesn't strand the guard). `step2Valid` only requires custom W/H once `genPhase === 'ready'`, since the picker is invisible during the pre-generation form. `aiImageNaturalRatio` is reset in `generateBanner`, `regenerate`, `selectPastDesign`, and `returnToWizardIdle` so the next image's `@load` is authoritative.
- **BANNERSH-139: credit packs tracked as Orders.** AI credit-pack purchases now write a real `Order` row with `OrderType = CreditPack` (enum value 3) so transaction reports pick them up. The buy endpoint (`AiCreditsController.BuyCreditPack`) creates the Order + a synthetic `OrderItem` *before* asking Stripe for a PaymentIntent, then stamps the PI id on the order. `IStripePaymentService.CreateCreditPackPaymentIntentAsync` now takes an optional `orderId` so the PI metadata includes it. The webhook handler still routes `type=ai_credit_pack` to the credits-grant path, AND additionally calls `OrderService.MarkPaidAsync(pi, orderId)` — `MarkPaidAsync` skips production-row seeding AND the order-confirmation email for `OrderType=CreditPack` orders (those flows don't apply). Admin orders list (`OrderService.ListAllAsync` + `AdminOrderFilter.IncludeCreditPacks` + `GET /api/admin/orders?includeCreditPacks=true`) hides them by default; the type filter overrides the hide. Frontend admin OrdersView has an "Inkluder AI-kjøp" checkbox + a gold `CreditPack` chip; account OrdersView + AccountView label them "AI-pakke" with a matching chip.

## Unpaid-order retry + soft-delete (BANNERSH-185)
`Order.Deleted` (bool, default false; migration `AddOrderDeletedFlag`, indexed) hides
unpaid rows from `ListMineAsync` / `GetMineAsync` / admin `ListAllAsync` / `GetAnyAsync`.
Two customer endpoints back the new buttons in "Mine ordrer":
- `DELETE /api/orders/{id}` → soft-deletes Draft / PendingPayment / Cancelled orders
  (also cancels the Stripe PI). Paid orders refuse with `cannot be deleted`.
- `POST /api/orders/{id}/retry-payment` → returns `{orderId, clientSecret, totalNok,
  alreadyPaid}`. Reuses the existing PaymentIntent when its status is retryable
  (`requires_payment_method` / `requires_confirmation` / `requires_action`) via the
  new `IStripePaymentService.RetrievePaymentIntentAsync` method; otherwise mints a
  new PI. Already-paid orders return `alreadyPaid=true` + null `clientSecret` so
  the frontend can route straight to the confirmation page.

Frontend: `OrdersView` exposes "Betal nå" + "Slett" actions per-row (mobile + desktop);
`OrderDetailView` shows the same actions in the header. The pay-now CTA routes to
`/account/orders/:id/pay` (new `RetryPaymentView.vue`) which mounts a Stripe card
element bound to the retrieved client secret — separate file from `PaymentView`
to avoid bloating the checkout path with retry-mode conditionals.

## Stripe webhook (BANNERSH-166)
Yes — the app uses Stripe webhooks. The endpoint is:

```
POST /api/webhooks/stripe
```

In production (`make up`) the backend listens on port **17080**, so the URL to register in the Stripe dashboard is:

```
https://<your-domain>/api/webhooks/stripe
```

(replace `<your-domain>` with the public hostname/IP pointed at the server, e.g. via nginx/Caddy that proxies `:443` → `:17080`).

Events handled: `payment_intent.amount_capturable_updated` (banner orders: authorization confirmed, marks order Paid so production can start), `payment_intent.succeeded` (capture confirmed for banner orders — idempotent; AI credit packs; manual design requests), and `payment_intent.payment_failed`.

The **webhook signing secret** (`whsec_…`) from the Stripe dashboard must be saved to `system_settings.stripe_webhook_secret` via `/admin/settings` — no appsettings fallback.

For local dev with the Stripe CLI:
```bash
stripe listen --forward-to localhost:5000/api/webhooks/stripe
# Copy the printed "whsec_…" into /admin/settings → Stripe Webhook Secret
```

### Debugging webhook delivery in prod
All API logs land in the systemd-user journal under unit `bannershop`. Tail
them with **`make logs`** (= `journalctl --user -u bannershop -f`). The
webhook controller logs at Information level on EVERY inbound hit, so a quick
filter answers "did Stripe actually call us?":
```bash
# live tail of just webhook lines
journalctl --user -u bannershop -f | grep -i "Stripe webhook"

# last hour, all webhook activity
journalctl --user -u bannershop --since "1 hour ago" | grep -i webhook
```
Three log lines per successful delivery:
1. `Stripe webhook received: bodyBytes=…, hasSignature=True, sourceIp=…`  ← endpoint reached
2. `Stripe webhook verified: type=payment_intent.succeeded, pi=…, metaType=ai_credit_pack` ← signature ok
3. `Granted N AI credits to user X via credit pack (PI pi_…).` ← side-effect applied

If line 1 never appears, Stripe is not reaching the server — check the dashboard
webhook endpoint URL, the reverse-proxy from :443 → :17080, and any firewall.
If line 1 appears but line 2 says "verification failed", the `stripe_webhook_secret`
in `/admin/settings` doesn't match the signing secret shown in the Stripe Dashboard.

### Stripe Dashboard shows "no delivery attempts at all"
When the Stripe Dashboard's webhook page lists zero attempts even though customers
are paying, the issue is on the Stripe side — Stripe isn't trying to deliver yet.
Four common causes (in descending order of frequency):

1. **Event types not subscribed on the endpoint.** Stripe sends *nothing* by
   default — you must add events explicitly. Open the endpoint in the dashboard
   → "Listening to" section → make sure `payment_intent.amount_capturable_updated`,
   `payment_intent.succeeded` AND `payment_intent.payment_failed` are all in the
   list. If the list says "0 events" or only has unrelated events, that's the issue.

2. **Test/Live mode mismatch.** The dashboard has a Test/Live toggle (top right).
   Test-mode PIs only generate webhook attempts on test-mode endpoints; live-mode
   PIs only generate attempts on live-mode endpoints. The PI-creation log line
   `Created Stripe PI pi_xxx in <test|live> mode …` tells you which mode the app
   is currently using — make sure the dashboard tab you're checking matches.

3. **Endpoint is "Disabled".** The endpoint detail page shows a status badge;
   if it says Disabled, Stripe won't send. Click "Enable endpoint".

4. **Endpoint registered as a Connect endpoint instead of Account.** We don't
   use Stripe Connect — the endpoint must be of type "Account". Re-create as
   a regular endpoint if it was added under Connect by mistake.

Note: customer-facing credit-pack purchases also call `POST /api/ai-credits/packs/activate`
synchronously (BANNERSH-213), so credits land immediately even when the webhook
is mis-configured — but order rows stay in `PendingPayment` until the webhook
arrives, so transaction reports under-count.

## Test-mode "Marker som betalt" (BANNERSH-182)
`POST /api/orders/{id}/mock-pay` (`OrderService.MockMarkPaidAsync`) flips a
Draft/PendingPayment order to Paid without going through Stripe — same
post-payment side-effects as the webhook path (production rows seeded,
confirmation email, AI-credit grant). Gated by `TestingOptions`
(`Testing:EnableMockPayment` + `Testing:MockPaymentPassword`, default
`test1234`). The checkout's `confirmMockPayment` reuses one cached draft id
across password retries; `pay()` similarly caches `orderId` + `clientSecret`
across failed `confirmCardPayment` retries on the same PaymentView mount —
either of those flows creating a fresh draft per click was the source of the
"every order makes 2 orders" duplication.

## Rate limiting on anonymous endpoints

Every `[AllowAnonymous]` endpoint that costs real money, real CPU or real disk
carries an `[EnableRateLimiting("<policy>")]` attribute. Policies are declared in
`Program.cs` (`AddRateLimiter`) and all share the `SlidingAuthPartition` helper,
which partitions by `RemoteIpAddress` and reads its permit/window from
`RateLimiting:<Key>:{PermitLimit,WindowSeconds,AutoReplenishment}`.

| Policy | Endpoint | Default |
|---|---|---|
| `auth-login` / `auth-register` / `auth-refresh` / `auth-change-password` | `AuthController` | 10 / 5 / 20 / 5 per 60s |
| `analytics-track` | `POST /api/analytics/track` | 120 / 60s |
| `banner-upload` | `POST /api/banner-builder/upload` | 20 / 60s |
| `ai-design-request` | `POST /api/design-requests/ai` | 12 / 60s |
| `banner-rotate` | `PUT /api/banner-builder/{id}/rotate` | 30 / 60s |
| `banner-preview` | `GET /api/banner-preview/generate` | 60 / 60s |

Notes:
- The config values are read **lazily inside the partitioner** (via
  `httpContext.RequestServices`), not inline at startup — `WebApplicationFactory`
  adds its config providers after top-level `Program.cs` runs, so an inline read
  would always see the defaults and no test could override them.
- Tests assert 429 by setting `PermitLimit=1` **and** `AutoReplenishment=false`.
  Never shrink `WindowSeconds` instead: there is no injectable `TimeProvider` on
  `SlidingWindowRateLimiterOptions`, so a short real window races under parallel
  suite load. See `*RateLimitTests.cs` in `BannerShop.Tests/Controllers/`.
- The limiter runs as endpoint middleware, ahead of the action, so a request that
  would 404 still consumes a permit — which is what lets the tests assert a 429
  against a nonexistent id without touching the image pipeline.
- `GET /api/banner-preview/{guid}` is deliberately **not** limited: it is a plain
  read of a content-addressed cache file, and one page can legitimately request
  many previews at once.

## API keys: DB-only (BANNERSH-161)
All secret API keys live in `system_settings` and are set via `/admin/settings`. **There is no appsettings fallback.** Affected rows:
- `openai_api_key` → consumed by `OpenAiPromptRefinementService`; refinement is silently skipped → base prompt if the key is blank
- `stripe_secret_key`, `stripe_webhook_secret`, `stripe_publishable_key` → consumed by `StripePaymentService` and `ConfigController` (frontend pulls publishable via `GET /api/config/stripe`)

Non-secret tuning (`OpenAi:ChatModel`, `OpenAi:BaseUrl`, `Stripe:Currency`, etc.) **stays in appsettings**.

Heads-up: when adding a new SystemSettings migration with only seed data, EF won't generate the `.Designer.cs` automatically if you wrote the `.cs` by hand. Always use `dotnet ef migrations add <Name>` (see CLAUDE.md migrations section) — running `dotnet ef migrations list` will reveal a missing migration if the Designer.cs is absent.

## Guest preview and account return (BANNERSH-305)
Guest AI creation issues a 30-day HttpOnly, per-request Data Protection cookie. GET detail accepts that proof; numeric IDs/IPs alone grant no access. After auth, POST `/{id}/claim` atomically assigns the request and portrait to the account; approval still requires auth. The wizard polls guests normally and restores `?dr=<id>` plus tab-local form/size edits across login/signup. Old guest requests created before this cookie existed cannot be claimed by ID alone. `scripts/verify-guest-banner/README.md` describes standalone browser/SQLite smokes (no project suite or live AI).

BANNERSH-305 follow-up: guest detail DTOs must preserve nullable `UserId` (not
map null to 0). Guest-claim transactions run inside `CreateExecutionStrategy()`
because production enables MySQL retries; SQLite-only smokes miss that failure.
The standalone guest smoke supports disposable MariaDB and exports real DTOs
for its browser checks (see its README).

## Admin new-order alerts (BANNERSH-314)
Confirmed banner payments notify current Admin profiles by email and SMS (not drafts/credit packs); repeat paid webhooks skip alerts. SMS uses masked DB `admin_order_sms_key` and `AdminOrderNotifications:SmsEndpoint` (default supplied gateway), with HTTP URL logging disabled because the key is a query parameter. Delivery is best-effort, without retries; email requires existing SMTP configuration. Offline verification: `dotnet run --project scripts/verify-admin-order-notifications/VerifyAdminOrderNotifications.csproj` (no real sends/project suite). `/admin/users` currently displays roles but has no role-editing UI/API.

BANNERSH-316: runtime CLI credentials can occupy SystemSettings ID 20; new setting migrations must omit the ID and insert only when the unique key is absent, with rollback by key. Do not add these rows to `HasData`/the snapshot (future ID-based updates/deletes could target a credential). `scripts/verify-settings-migration` exercises real MariaDB startup migrations, including the original collision and existing SMS values, without the project suite.

## Sitewide promotions (BANNERSH-318)
`Promotions` table (admin CRUD at `/admin/promotions`, API `/api/admin/promotions`; public `GET /api/promotions/active` → 204 when none). While enabled and `StartsAtUtc <= now < EndsAtUtc` (exclusive end; admin form shows/accepts the inclusive last minute), `PricingService` discounts every banner price (not eyelets, design fee, AI fee or shipping) — overlapping promos: largest % wins. Admin size catalogue uses `CalculateListPriceAsync` (undiscounted); `/api/sizes/price` also returns `originalPriceNok`. The `AddPromotions` migration inserts the Black Friday 2026 row (20 %, ends 2026-11-27 23:00 UTC = 23:59 Oslo) as plain data, not `HasData`.

BANNERSH-320 adds `Material.DiscountPercent` under `/admin/materials`. `PricingService` uses the higher of the material and active sitewide rates and compares final prices across materials. Cart price refreshes pass `sizeId` to `/api/sizes/price` to keep the selected rule. A zero-total draft completes through the normal paid-order lifecycle without a Stripe intent.

## Homepage showcase (BANNERSH-324)
`/admin/homepage` publishes exactly two ordered examples and optionally promotes a
banner template to the first homepage occasion. Uploaded examples live under
`FileStorage:LocalRoot/homepage-examples`, not the replaceable SPA build. The
migration inserts the original examples as initial data only. Christmas and New
Year skip name/portrait inputs in both builder modes; other templates are unchanged.
See `scripts/verify-homepage` for the standalone browser/MariaDB smoke.
