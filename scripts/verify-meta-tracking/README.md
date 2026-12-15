# Meta checkout tracking (BANNERSH-325)

Dataset: **Website data conversion**, ID `3554135964766107`. Browser Pixel only;
there is no Conversions API token. Meta ads measurement is off until the
visitor opts in. Both footers and the privacy page can reopen the preference.

- `PageView`: once per customer document after opt-in.
- `InitiateCheckout`: nonempty banner checkout, once per basket in the current
  session (also if the visitor first opts in while that checkout is open).
- `Purchase`: live Stripe confirmation in checkout or account payment retry.
  BannerShop confirms the order when Stripe authorizes the funds
  (`requires_capture`); it captures them later. Use Stripe's authorized amount
  then, or the received amount if already captured, converted from øre to NOK.
  A cancelled, unpaid, test, mock, free or AI-credit order does not qualify.
  Reloading the confirmation page does not send a Purchase. An atomic server
  claim prevents two browsers from emitting it for the same order, even if the
  Stripe webhook has not arrived yet.

Only `value` and `currency` are sent as Purchase parameters. The Pixel's automatic
configuration is disabled and the app does not provide advanced matching data.
In Events Manager, keep **Automatic Advanced Matching** and automatic or
Event Setup Tool rules for these events off for this dataset. As with any
browser Pixel, tracking is best-effort; a blocked script or closed browser can
prevent delivery. We do not backfill missed events or resend at capture.

## Offline checks

These are standalone checks, not the project test suite. They make no real
Stripe or Meta requests.

1. Start Vite on your assigned loopback port:
   `npm --prefix frontend run dev -- --host 127.0.0.1 --port "$PORT" --strictPort`.
   Then run `META_SMOKE_URL="http://127.0.0.1:$PORT" node scripts/verify-meta-tracking/browser.cjs`
   with the e2e Playwright dependencies and Chromium installed.
2. Start a fresh, disposable MariaDB with database `meta325fixture`. Set
   `META_SMOKE_MYSQL` to its connection string and run
   `dotnet run --project scripts/verify-meta-tracking`. This runs the migrations
   and tests the real controller and SQL claim with a local Stripe HTTP fixture,
   including concurrent attempts, authorization vs. capture values and ineligible
   orders. Stop and remove the temporary DB afterwards.

After deploying, verify **PageView** and **InitiateCheckout** under Events Manager
→ **Test events** with marketing consent enabled, and **Purchase** on the next
eligible live order. Stripe test-mode and mock payments intentionally do not
send Purchase to the real dataset.
