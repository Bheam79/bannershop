# Homepage smoke (BANNERSH-324)

Run against a local API serving the built frontend on your assigned loopback port,
with a fresh, disposable MariaDB database and temporary `FileStorage:LocalRoot`.
Seed an admin using `Admin:SeedEmail` / `Admin:SeedPassword`. Leave all provider
credentials unset (including the Claude token environment fallback). The smoke
publishes a test example, creates a test user and submits test design requests;
do not run it against a shared or production database.

```sh
HOMEPAGE_SMOKE_URL="http://127.0.0.1:$PORT" \
HOMEPAGE_SMOKE_ADMIN_EMAIL="$TEST_ADMIN_EMAIL" \
HOMEPAGE_SMOKE_ADMIN_PASSWORD="$TEST_ADMIN_PASSWORD" \
node scripts/verify-homepage/browser.cjs
```

Requires the e2e Playwright install and Chromium. Alternatively, set
`PLAYWRIGHT_MODULE` to the path of an installed Playwright module.
It checks the migrated defaults, admin-only publishing, validation, image
upload and drag-and-drop, and seasonal AI/manual requests without a name or photo.
