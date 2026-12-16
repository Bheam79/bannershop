# BannerShop.no

Online shop for ordering printed banners from our print shop.

## Tech Stack

| Layer | Technology |
|-------|------------|
| Backend | C# .NET 10 / ASP.NET Core Web API |
| Frontend | Vue 3 + Vite + Tailwind CSS v4 |
| Database | MariaDB 11 (via EF Core / Pomelo) |
| Auth | JWT Bearer tokens |
| Payments | Stripe |
| Shipping | Bring/Posten API |

## Project Structure

```
BannerShop.slnx            # .NET solution
BannerShop.Core/           # Domain entities & enums
BannerShop.Infrastructure/ # EF Core DbContext, migrations, repositories
BannerShop.Api/            # ASP.NET Core Web API
frontend/                  # Vue 3 + Vite + Tailwind CSS
e2e/                       # Playwright E2E tests
docker-compose.yml         # MariaDB for local dev (outside dev container)
```

## Running Locally

### Prerequisites
- .NET 10 SDK
- Node 22+
- Docker (for MariaDB) — or use the dev container
- Claude Code CLI (for vivid image prompt refinement)

### 1. Start the database

**Outside dev container (standard local dev):**
```bash
docker compose up -d
```

**Inside dev container:**
```bash
cb docker run mariadb:11 --name db \
  -v /workspace/mariadb-data:/var/lib/mysql \
  -e MYSQL_ROOT_PASSWORD=root_dev \
  -e MYSQL_DATABASE=bannershop \
  -e MYSQL_USER=bannershop \
  -e MYSQL_PASSWORD=bannershop_dev
# Get DB IP:
DB_IP=$(cb docker exec db hostname -I)
# Update appsettings.json with the DB IP
```

### 2. Configure appsettings

Copy and edit `BannerShop.Api/appsettings.json`:
- Set `ConnectionStrings:DefaultConnection` to point to your MariaDB
- Set `Jwt:Secret` (min 32 characters)
- Set `Stripe:SecretKey` and `Stripe:WebhookSecret`
- Set `Bring:ApiUid` and `Bring:ApiKey` (or leave as placeholder to use mock)
- Set `Admin:SeedEmail` and `Admin:SeedPassword`

### 3. Run migrations

```bash
BANNERSHOP_DB="Server=<db-host>;Port=3306;Database=bannershop;User=bannershop;Password=bannershop_dev;" \
  dotnet-ef database update \
  --project BannerShop.Infrastructure \
  --startup-project BannerShop.Api
```

### 4. Start the backend

```bash
cd BannerShop.Api
dotnet run
# API available at http://localhost:5000
# Swagger UI at http://localhost:5000/swagger
```

### 5. Start the frontend

```bash
cd frontend
cp .env.example .env
# Edit .env with your Stripe publishable key
npm install
npm run dev
# Frontend at http://localhost:5173
```

## Database Migrations

```bash
# Add a new migration
dotnet-ef migrations add <MigrationName> \
  --project BannerShop.Infrastructure \
  --startup-project BannerShop.Api \
  --output-dir Data/Migrations

# Apply migrations
dotnet-ef database update \
  --project BannerShop.Infrastructure \
  --startup-project BannerShop.Api
```

## Environment Variables

| Variable | Description |
|----------|-------------|
| `ConnectionStrings__DefaultConnection` | MariaDB connection string |
| `Jwt__Secret` | JWT signing secret (min 32 chars) |
| `Stripe__SecretKey` | Stripe secret key (`sk_test_...`) |
| `Stripe__WebhookSecret` | Stripe webhook signing secret |
| `Stripe__PublishableKey` | Stripe publishable key (for frontend) |
| `Bring__ApiUid` | Bring API user ID |
| `Bring__ApiKey` | Bring API key |
| `Bring__SenderPostalCode` | Shop's postal code for shipping calc |
| `Bring__SenderCountryCode` | Shop's country code (default `NO`) |
| `Bring__ProductCodes` | Comma-separated Bring product codes (default `SERVICEPAKKE`) |
| `Bring__ClientUrl` | Identifier sent in `X-Bring-Client-URL` header |
| `Email__From` | Sender address (e.g. `noreply@bannershop.no`) |
| `Email__SmtpHost` | SMTP server hostname; leave empty to disable email (`NullEmailService`) |
| `Email__SmtpPort` | SMTP port (default `587`) |
| `Email__SmtpUser` | SMTP AUTH username |
| `Email__SmtpPass` | SMTP AUTH password |
| `Admin__SeedEmail` | Initial admin user email |
| `Admin__SeedPassword` | Initial admin user password |
| `CLAUDE_CODE_OAUTH_TOKEN` | Optional first-install fallback for Claude CLI prompt refinement; the admin DB setting takes precedence |
| `VITE_STRIPE_PUBLISHABLE_KEY` | Stripe publishable key (frontend `.env`) |

## Production service and reboot startup

`make up` installs **`bannershop.service` as a systemd user service** at
`~/.config/systemd/user/bannershop.service`. It serves the API and frontend on
port 17080. Manage it as the **same Linux user that ran `make up`**:

```bash
systemctl --user status bannershop.service --no-pager
systemctl --user restart bannershop.service
journalctl --user -u bannershop.service -b -n 100 --no-pager
```

An enabled user service needs **lingering** to start before anyone logs in.
Older installations enabled the unit without configuring lingering, so a reboot
could leave the site down until the deployment user logged in. `make up` now
enables and verifies lingering; it stops with an actionable error if host policy
denies the change. See [systemd's lingering documentation](https://www.freedesktop.org/software/systemd/man/latest/loginctl.html).

To enable an existing installation and start it now, run this on the production
host as its deployment user (no rebuild or configuration changes):

```bash
make enable-boot
```

The equivalent commands, which also work with an older checkout, are:

```bash
loginctl enable-linger "$(id -un)"
systemctl --user enable --now bannershop.service
# Expected: Linger=yes, enabled, and active respectively
loginctl show-user "$(id -un)" --property=Linger
systemctl --user is-enabled bannershop.service
systemctl --user is-active bannershop.service
```

If `loginctl` reports access denied, ask a host administrator to run
`loginctl enable-linger <deployment-user>` once, then run `make enable-boot`
as the deployment user. Running `systemctl --user` as another user manages that
other user's services.

MariaDB uses the `bannershop-db` Docker container with `--restart unless-stopped`;
the host's Docker daemon must also start at boot. Check with
`systemctl is-enabled docker.service` and `docker ps -a --filter name=bannershop-db`.
If MariaDB was deliberately stopped (for example by `make down`), start it with
`make db-up`, then `make restart`. `make status` shows service enablement,
lingering, and the running database container; `make logs` tails application logs.
If a service remains down despite `Linger=yes`, inspect its journal above for
the actual startup error. After the next planned reboot, verify the site responds
before logging in as the deployment user.

## Production image CLI installation

`make up` checks/installs pinned Codex and Grok CLIs **before** checking the
remaining application tools. The log always includes
`>>> Checking/installing Codex ... and Grok ... CLIs`, followed by the installer
path, installation directory, and each executable's version. An existing matching
installation prints `Keeping ... (already installed; no npm download needed)`.
Installation or executable verification failures stop startup.

These are private application copies, not global commands: `command -v codex`
or `command -v grok` in your shell need not find them. Verify them directly with:

```bash
"$HOME/.local/share/bannershop/cli/bin/codex" --version
"$HOME/.local/share/bannershop/cli/bin/grok" --version
# Install/check only the CLIs, without starting Docker or the application:
make install-image-clis
```

The service gets their absolute paths automatically. CLI installation does not
log in; connect both accounts in `/admin/settings`. Node 20+ and npm are required.
`IMAGE_CLI_PREFIX`, `CODEX_VERSION`, and `GROK_VERSION` can be overridden as make
variables. If the checking/installing line is absent, confirm you are running
`make up` in the updated checkout (`pwd`, `git log -1 --oneline`, and
`grep -n 'Checking/installing' Makefile`); include the full output when reporting
an error, including any lines before the frontend build.

## Production admin and database access

Run these commands from the repository directory on the production host, as
the same OS user that originally ran `make up`.

The generated administrator login is `admin@bannershop.no`. Its password is
stored outside the repository and can be printed with:

```bash
make print-admin-password
```

After signing in with an administrator account, open the hamburger menu and
select **Adminpanel** to enter the admin area. The link is hidden for customer
accounts.

The application synchronizes that generated password to the admin account on
startup. If the printed password is rejected, restart the service once with
`make restart`, then try the login again.

To inspect the non-sensitive columns in the `Users` table without exposing
password hashes:

```bash
make db-users
```

To open an interactive MariaDB session using the application's generated
database credentials:

```bash
make db-shell
```

Inside the session, the equivalent query is:

```sql
SELECT Id, Email, Name, Role, CreatedAt FROM Users ORDER BY Id;
```

Use `exit` to leave the database shell. The production database is bound only
to `127.0.0.1:17006`; do not expose that port publicly. Passwords are BCrypt
hashes and cannot be recovered from the `PasswordHash` column.

## AI banner generation

AI banner requests first build a deterministic prompt from the customer's
details. Claude Code (Sonnet by default) then refines that prompt; if Claude is
not configured or fails, generation continues with the deterministic prompt.
Codex and Grok native image tools generate alternatives in parallel. Connect both
accounts under `/admin/settings`; executable paths and timeouts are configured
under `ImageCli`. One credit buys the pair, and a failed pair is refunded.
The older OpenAI API implementations remain only as legacy code.

The API invokes the configured `ClaudeCli:ExecutablePath` as a child process,
equivalent to:

```bash
CLAUDE_CODE_OAUTH_TOKEN=... claude \
  --print --no-session-persistence --disable-slash-commands \
  --setting-sources "" --tools "" --output-format text \
  --model sonnet --system-prompt "..."
```

The customer-derived prompt is written to standard input. The
`--no-session-persistence` flag is intentional, so these calls do **not** create
transcripts in `~/.claude/projects`. Success (prompt lengths only), skipped
refinement, and failures are logged by the API instead; in production, inspect
them with `journalctl --user -u bannershop | grep -Ei 'Claude|prompt refined'`
or via `make logs`. Prompt content and the OAuth token are never logged.

An administrator can connect a Claude account from `/admin/settings`. The API
uses a ten-minute PKCE flow, stores the resulting access/refresh credentials as
masked sensitive settings, and refreshes the access token in the background
before it expires. A manually generated `claude setup-token` can still be saved
in the same settings page; `CLAUDE_CODE_OAUTH_TOKEN` is the fallback for hosts
that inject the token into the service environment. No Claude credential is
seeded or read from checked-in appsettings files.

## Shipping (Bring/Posten)

Checkout uses the Bring Shipping Guide 2.0 API to quote shipping cost.

- Configure credentials via `Bring__ApiUid` and `Bring__ApiKey` (env or appsettings).
- If credentials are missing / left as `REPLACE_WITH_...`, a deterministic mock
  implementation is wired up so the rest of the checkout flow stays usable in dev.
- The sender postal code (`Bring__SenderPostalCode`) and country (`Bring__SenderCountryCode`)
  are also configurable. The product code(s) requested default to `SERVICEPAKKE`
  (Bring Bedriftspakke) and can be overridden via `Bring__ProductCodes` (comma-separated).

The endpoint is:

```
POST /api/shipping/calculate
{
  "postalCode": "5003",
  "city": "Bergen",
  "bannerSizeId": 1,
  "customWidthCm": null,
  "qty": 1
}
```

Response includes `standard` and `express` options. Express uses the same shipping
cost; the 500 NOK express production fee is added on top (from the `express_fee`
pricing parameter).

Parcel dimensions for the carrier rating are derived from the banner size and
material gsm; the relevant knobs live in the `PricingParameter` table:

| Key                              | Default | Meaning                                  |
|----------------------------------|---------|------------------------------------------|
| `shipping_tube_diameter_cm`      | 15      | Estimated rolled tube diameter           |
| `shipping_packaging_weight_g`    | 500     | Tube + endcaps + label weight            |
| `shipping_max_length_cm`         | 240     | Carrier max parcel length                |

Results are cached in memory for 1 hour per (postal code, parcel dimensions) to
avoid hammering the Bring API.

## Transactional Email (SMTP)

Customer order confirmations, shipment notices, and admin new-order alerts
are sent through `IEmailService`.

- Configure delivery via `Email__SmtpHost`, `Email__SmtpPort` (default `587`),
  `Email__SmtpUser`, `Email__SmtpPass` and `Email__From`.
- SMTP AUTH is always required; an empty user/pass pair will provoke an auth
  failure at the server so misconfiguration is surfaced loudly rather than
  silently dropping mail.
- If `Email__SmtpHost` is empty (or unset), the API auto-wires
  `NullEmailService` instead — all calls succeed and are logged but no mail
  is actually sent. This is the default in dev and in any deployment that
  does not need outbound email. The fallback logs at `Debug` in Development
  and at `Warning` elsewhere so a dropped email in Production is visible
  in the logs.
- Email failures inside `OrderService` (Stripe webhook → `MarkPaidAsync`,
  admin → `SetShippingAsync`) are caught and logged; they never propagate
  back to the caller so webhook retries / admin requests are unaffected.

### Admin new-order emails

When a banner order first moves to `Paid`, BannerShop emails each current
Admin at their profile address with the subject `Ny ordre – BannerShop #<order ID>`.
Unpaid orders and AI credit packs do not trigger the alert. There are no
scheduled follow-up reminders or automatic retries for failed sends.

The default `make up` configuration leaves SMTP off. To check a specific order,
look for its subject in `make logs` or in recent entries using
`journalctl --user -u bannershop --since "24 hours ago"`. `Email sent` means the
SMTP server accepted the message (not necessarily that it reached the inbox).
`NullEmailService: suppressed email` means SMTP was not configured. For a
failed send, look for `Admin email failed for order` and the order ID.

## Orders, Payments & Production

The full order flow is implemented:

```
Draft → PendingPayment → Paid → InProduction → ReadyToShip → Shipped → Delivered
                                                                      ↘ Cancelled
```

### Customer endpoints (require Bearer token)

| Method | Path | Purpose |
|--------|------|---------|
| `POST` | `/api/orders/draft` | Create a draft order + Stripe PaymentIntent. Body: `{ deliveryType, shippingAddress, items: [{ bannerSizeId, customWidthCm?, quantity, notes }] }`. Returns `{ orderId, clientSecret, totalNok, breakdown }`. |
| `GET`  | `/api/orders?page=1&pageSize=20` | List the caller's orders, newest first. |
| `GET`  | `/api/orders/{id}` | Full order detail (items, production history, shipment). |
| `POST` | `/api/orders/{id}/cancel` | Cancel a `Draft` or `PendingPayment` order. |

### Admin endpoints (require Admin role)

| Method | Path | Purpose |
|--------|------|---------|
| `GET`  | `/api/admin/orders?status=&fromUtc=&toUtc=&search=&page=&pageSize=` | Paginated list with filters. `search` matches order id, customer email & name. |
| `GET`  | `/api/admin/orders/{id}` | Full detail. |
| `PUT`  | `/api/admin/orders/{id}/status` | `{ status }` — set order status. |
| `PUT`  | `/api/admin/orders/{id}/items/{itemId}/production` | `{ stage, notes? }` — append a production-stage row. Auto-promotes order to `InProduction` and (when every item is `ReadyToShip`) to `ReadyToShip`. |
| `POST` | `/api/admin/orders/{id}/shipping` | `{ carrier, trackingNumber, trackingUrl?, shippedAt?, estimatedArrival? }` — create/update shipment tracking and set status to `Shipped`. |

### Stripe webhook

`POST /api/webhooks/stripe` — verifies the `Stripe-Signature` header against
`Stripe__WebhookSecret` and reacts to:

- `payment_intent.succeeded` → marks order `Paid`, seeds `Queued`
  `ProductionStatus` rows for each item.
- `payment_intent.payment_failed` → logs the failure; order stays at
  `PendingPayment` so the customer can retry.

The handler is idempotent — repeated webhook delivery is a no-op.

### Pricing snapshot

When `POST /api/orders/draft` is called, the server:

1. Validates and loads each `BannerSize` (with material).
2. Calls `IPricingService` per item to compute `UnitPriceNok` and snapshots
   that, the area, and the line total onto the `OrderItem` rows so historic
   orders retain their pricing forever.
3. For each item, calls `ParcelCalculator` + `IShippingService` to compute
   shipping cost (sum over items). Express adds the `express_fee` pricing
   parameter as a production surcharge.
4. Estimated delivery = today + `standard_lead_time_days` (default 4) or
   `express_lead_time_days` (default 3), plus the largest carrier transit time.
5. Creates an `Address` row, the `Order` (status `PendingPayment`), then the
   Stripe PaymentIntent (amount in øre = NOK × 100, metadata `{ orderId, userId }`).

If Stripe credentials are missing/placeholder, the API auto-wires
`MockStripePaymentService` so the rest of the flow can be exercised in dev
(client secrets are obviously fake — the frontend Stripe.js confirm step will
fail in dev until real keys are configured).

## Seeded Data

On first migration the following data is seeded:

**Materials:**
- 400g Frontlit Banner (160cm wide) — available immediately
- 680g Heavy Duty Banner (180cm wide) — available from 2026-08-31

**Standard Banner Sizes:**
- 300×150 cm, 350×150 cm, 400×150 cm, 450×150 cm, 500×150 cm
- Custom width × 150 cm (price calculated)
- 300×180 cm — fixed price 699 NOK (180cm material, pre-order)

## E2E Tests (Playwright)

The `e2e/` folder contains a Playwright TypeScript test project covering all critical user journeys.

### Prerequisites

- Backend API running at `http://localhost:5000` (or set `API_URL`)
- Frontend dev server running at `http://localhost:5173` (or set `BASE_URL`)
- Chromium browser (ships with the system Playwright install)

### Setup

```bash
cd e2e
cp .env.example .env
# Edit .env — set TEST_USER_EMAIL, TEST_USER_PASSWORD, ADMIN_EMAIL, ADMIN_PASSWORD
npm install
```

### Running tests

```bash
cd e2e

# Run all tests (headless)
npx playwright test

# Run a specific suite
npx playwright test tests/shop.spec.ts
npx playwright test tests/checkout.spec.ts
npx playwright test tests/account.spec.ts
npx playwright test tests/admin.spec.ts

# Run headed (see the browser)
npx playwright test --headed

# Open interactive UI
npx playwright test --ui

# View HTML report
npx playwright show-report
```

### Test suites

| File | Covers |
|------|--------|
| `tests/shop.spec.ts` | Home page, banner sizes, pricing, shipping estimator, add to cart |
| `tests/checkout.spec.ts` | Checkout form validation, delivery toggle, payment, confirmation |
| `tests/account.spec.ts` | Register, login, order list, order detail, production stages, tracking |
| `tests/admin.spec.ts` | Admin access control, sizes CRUD, pricing params, orders, production, shipping |

### Notes

- Tests that require an admin user or test user will be skipped (not fail) if
  the credentials are not configured.
- The mock Stripe flow (`pi_mock_` client secret) is used in dev; real Stripe
  is tested in CI with Stripe test cards when real keys are configured.
- Screenshots are captured on failure in `test-results/`.
- Run `npx playwright install chromium` if the system browser is not found.
