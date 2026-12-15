<script setup lang="ts">
import { formatNok } from '@/utils/format'

defineProps<{
  price: number
  originalPrice?: number | null
  discountPercent?: number
}>()
</script>

<template>
  <span class="banner-price">
    <template v-if="originalPrice != null && originalPrice > price && discountPercent">
      <s class="banner-price__original"><span class="sr-only">Førpris </span>{{ formatNok(originalPrice, 2) }}</s>
      <span class="banner-price__discount">
        <span aria-hidden="true">−{{ discountPercent.toLocaleString('nb-NO') }} %</span>
        <span class="sr-only">{{ discountPercent }} prosent rabatt</span>
      </span>
    </template>
    <span class="banner-price__amount">{{ formatNok(price, 2) }}</span>
  </span>
</template>

<style scoped>
.banner-price {
  display: inline-flex;
  flex-wrap: wrap;
  align-items: baseline;
  justify-content: flex-end;
  gap: 0.25em 0.5em;
}
.banner-price__original {
  color: var(--muted);
  font-size: 0.86em;
  font-weight: 400;
}
.banner-price__discount {
  background: color-mix(in srgb, var(--gold) 13%, transparent);
  color: var(--gold);
  border-radius: 0.35em;
  padding: 0.1em 0.35em;
  font-size: 0.78em;
  font-weight: 700;
}
.banner-price__original, .banner-price__discount, .banner-price__amount {
  white-space: nowrap;
}
</style>
