<script setup lang="ts">
import { RouterLink } from 'vue-router'
import { useAuthStore } from '@/stores/auth'

const auth = useAuthStore()
</script>

<template>
  <nav class="bg-gray-900 text-white">
    <div class="max-w-7xl mx-auto px-4 min-h-14 py-2 flex flex-wrap items-center gap-x-6 gap-y-2">
      <RouterLink to="/admin" class="font-bold text-yellow-400">⚙️ Admin</RouterLink>
      <RouterLink to="/admin/orders" class="text-gray-300 hover:text-white text-sm">Ordrer</RouterLink>
      <RouterLink to="/admin/sizes" class="text-gray-300 hover:text-white text-sm">Størrelser</RouterLink>
      <RouterLink to="/admin/materials" class="text-gray-300 hover:text-white text-sm">Materialer</RouterLink>
      <RouterLink to="/admin/pricing" class="text-gray-300 hover:text-white text-sm">Prissetting</RouterLink>
      <RouterLink to="/admin/homepage" class="text-gray-300 hover:text-white text-sm">Forside</RouterLink>
      <RouterLink to="/admin/promotions" class="text-gray-300 hover:text-white text-sm">Kampanjer</RouterLink>
      <RouterLink to="/admin/traffic" class="text-gray-300 hover:text-white text-sm">📊 Trafikk</RouterLink>
      <div class="ml-auto flex items-center gap-4">
        <RouterLink to="/" class="text-gray-400 hover:text-white text-sm">← Butikk</RouterLink>
        <span class="text-gray-400 text-sm">{{ auth.user?.name }}</span>
      </div>
    </div>
  </nav>
</template>
