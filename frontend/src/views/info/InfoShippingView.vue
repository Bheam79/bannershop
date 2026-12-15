<script setup lang="ts">
import InfoPageLayout from './InfoPageLayout.vue'
import { STANDARD_DELIVERY_TIME, STANDARD_PRODUCTION_TIME, TYPICAL_TRANSIT_TIME } from '@/utils/delivery'
</script>

<template>
  <InfoPageLayout
    title="Frakt & levering"
    icon="fa-truck"
    intro="Vi sender bannere over hele Norge med Bring. Fraktprisen beregnes i kassen."
  >
    <h2>Leveringstid</h2>
    <p>
      Standard levering tar normalt <strong>{{ STANDARD_DELIVERY_TIME }}</strong> fra bekreftet
      bestilling. Produksjonen tar vanligvis {{ STANDARD_PRODUCTION_TIME }}, og frakt med Bring tar
      som regel {{ TYPICAL_TRANSIT_TIME }} i tillegg, avhengig av hvor du bor.
      Du kan velge ekspressproduksjon i kassen hvis det haster.
    </p>

    <h2>Leveringsmåter</h2>
    <ul>
      <li><strong>Bring Pakke til hentested</strong> — hentes på nærmeste
          Posten- eller Bring-utleveringssted etter at du har fått SMS.</li>
      <li><strong>Bring Pakke levert hjem</strong> — levert til døren i
          områder hvor Bring tilbyr hjemlevering.</li>
    </ul>

    <h2>Pakking</h2>
    <p>
      Du velger selv pakkemåte (brettet eller rullet) i kassen. Vi viser
      forventet pakkestørrelse og vekt før du legger inn ordren.
    </p>

    <h2>Spørsmål om en bestilling?</h2>
    <p>
      Kontakt oss på
      <a href="mailto:post@bannershop.no">post@bannershop.no</a>
      med ordrenummer, så hjelper vi deg så raskt vi kan.
    </p>
  </InfoPageLayout>
</template>
