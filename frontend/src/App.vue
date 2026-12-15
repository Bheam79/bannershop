<script setup lang="ts">
import { RouterLink, RouterView, useRoute, useRouter } from 'vue-router'
import { computed, onMounted, onBeforeUnmount, watch } from 'vue'
import NavBar from '@/components/layout/NavBar.vue'
import AdminNavBar from '@/components/layout/AdminNavBar.vue'
import MarketingConsent from '@/components/layout/MarketingConsent.vue'
import { useAuthStore } from '@/stores/auth'
import { useAiCreditsStore } from '@/stores/aiCredits'
import { setupAnalyticsTracker } from '@/composables/useAnalyticsTracker'
import { cookieSettingsOpen, enableCustomerPixel, marketingConsent, syncMarketingConsent } from '@/composables/useMetaPixel'

const route = useRoute()
const router = useRouter()
const isAdmin = computed(() => route.path.startsWith('/admin'))
watch(
  [() => !!route.name && !isAdmin.value, marketingConsent],
  ([isCustomerPage]) => enableCustomerPixel(isCustomerPage),
  { immediate: true, flush: 'sync' },
)

// BANNERSH-285: wire visitor-traffic tracking (fire-and-forget on every navigation)
setupAnalyticsTracker(router)
const isHome  = computed(() => route.path === '/')
// BANNERSH-178: when a user is logged in, the same NavBar (with "Lag ditt banner"
// / "Mine design" / AI credits / hamburger) should appear on every non-admin
// page — including the marketing home view, which otherwise renders its own
// guest-oriented header.
const showNavBar = computed(() => !isAdmin.value && (!isHome.value || auth.isLoggedIn))

// ── AI credit badge bootstrap (BANNERSH-87) ───────────────────────────────────
// Keep the header badge in sync with the logged-in user's balance:
//   • Fetch once on mount when the session is already authenticated (page reload)
//   • Refetch when isLoggedIn flips false → true (after login)
//   • Reset to null when isLoggedIn flips true → false (after logout)
//   • Refetch on route change — covers the common "generated a banner, navigated
//     away" case without each view having to manually sync the store
//   • Refetch on tab-visibility return — picks up cross-tab activity
// Per-view consumers (AiBannerBuilderView etc.) can also call setBalance() to
// short-circuit the round-trip when they already know the new count.
const auth = useAuthStore()
const credits = useAiCreditsStore()

onMounted(() => {
  if (auth.isLoggedIn) credits.fetchBalance()
  document.addEventListener('visibilitychange', onVisibility)
  window.addEventListener('storage', syncMarketingConsent)
})

onBeforeUnmount(() => {
  document.removeEventListener('visibilitychange', onVisibility)
  window.removeEventListener('storage', syncMarketingConsent)
})

function onVisibility() {
  if (document.visibilityState === 'visible' && auth.isLoggedIn) {
    credits.fetchBalance()
  }
}

watch(
  () => auth.isLoggedIn,
  (loggedIn, prev) => {
    if (loggedIn && !prev) credits.fetchBalance()
    if (!loggedIn && prev) credits.reset()
  },
)

// Refetch on every successful navigation when logged in. The /ai-credits/me
// endpoint is a single indexed DB read so this is cheap.
watch(
  () => route.fullPath,
  () => {
    if (auth.isLoggedIn) credits.fetchBalance()
  },
)
</script>

<template>
  <div class="min-h-screen flex flex-col">
    <AdminNavBar v-if="isAdmin" />
    <NavBar v-else-if="showNavBar" />
    <main class="flex-1">
      <RouterView />
    </main>
    <!-- Minimal footer for non-home pages -->
    <footer v-if="!isHome && !isAdmin" class="py-8 mt-16 border-t" style="border-color:var(--line-soft)">
      <div class="wrap text-center" style="color:var(--faint);font-size:13.5px">
        <!-- BANNERSH-222: keep legal + support links reachable from every page -->
        <p style="display:flex;justify-content:center;gap:18px;flex-wrap:wrap;margin-bottom:10px">
          <RouterLink to="/info/shipping" class="footer-mini-link">Frakt &amp; levering</RouterLink>
          <RouterLink to="/info/materials" class="footer-mini-link">Materialer</RouterLink>
          <RouterLink to="/info/about" class="footer-mini-link">Om oss</RouterLink>
          <RouterLink to="/info/contact" class="footer-mini-link">Kontakt oss</RouterLink>
          <RouterLink to="/info/terms" class="footer-mini-link">Brukervilkår</RouterLink>
          <RouterLink to="/info/privacy" class="footer-mini-link">Personvern</RouterLink>
          <button type="button" class="footer-mini-link cursor-pointer" @click="cookieSettingsOpen = true">Innstillinger for informasjonskapsler</button>
        </p>
        <p>© 2026 BannerShop.no — Kvalitetsbannere fra norsk trykkeri</p>
        <p class="mt-1">Beatgrid AS · Org.nr. NO 928 177 572 MVA</p>
      </div>
    </footer>
    <MarketingConsent v-if="route.name && !isAdmin" />
  </div>
</template>

<style scoped>
.footer-mini-link {
  color: var(--muted);
  text-decoration: none;
  transition: color .15s;
}
.footer-mini-link:hover {
  color: var(--text);
}
</style>
