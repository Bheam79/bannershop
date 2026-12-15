<script setup lang="ts">
import { RouterLink } from 'vue-router'
import { cookieSettingsOpen, marketingConsent, setMarketingConsent } from '@/composables/useMetaPixel'
</script>

<template>
  <section
    v-if="marketingConsent === null || cookieSettingsOpen"
    class="cookie-notice"
    aria-labelledby="cookie-notice-title"
  >
    <h2 id="cookie-notice-title">Informasjonskapsler</h2>
    <p>
      Med ditt samtykke bruker vi Meta Pixel til å måle effekten av annonser.
      Du kan handle uten å samtykke og endre valget når som helst.
      <RouterLink to="/info/privacy" class="underline">Les om personvern</RouterLink>
    </p>
    <div class="cookie-actions">
      <button class="btn btn-ghost" type="button" @click="setMarketingConsent('denied')">Kun nødvendige</button>
      <button class="btn btn-ghost" type="button" @click="setMarketingConsent('granted')">Tillat markedsføring</button>
    </div>
  </section>
</template>

<style scoped>
.cookie-notice {
  position: fixed;
  z-index: 90;
  inset: auto 1rem 1rem auto;
  max-width: min(31rem, calc(100vw - 2rem));
  max-height: 80dvh;
  overflow: auto;
  padding: 1rem;
  border: 1px solid var(--line-soft);
  border-radius: var(--radius);
  background: var(--surface);
  color: var(--text);
  box-shadow: 0 4px 24px #0008;
}
.cookie-notice h2 { font-weight: 700; margin-bottom: .25rem; }
.cookie-notice p { font-size: .875rem; }
.cookie-actions { display: flex; flex-wrap: wrap; gap: .5rem; margin-top: .75rem; }
</style>
