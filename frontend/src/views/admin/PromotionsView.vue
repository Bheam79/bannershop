<script setup lang="ts">
import { ref, onMounted } from 'vue'
import {
  fetchPromotions,
  createPromotion,
  updatePromotion,
  deletePromotion,
  type Promotion,
  type SavePromotionRequest,
} from '@/api/promotions'

// BANNERSH-318: sitewide promotions (start/end, enabled, discount %, internal name,
// customer-facing title + text). Times are edited in the browser's local time zone
// and stored as UTC.

interface FormState {
  name: string
  title: string
  text: string
  discountPercent: number
  startsAtLocal: string
  endsAtLocal: string
  isEnabled: boolean
}

const promotions = ref<Promotion[]>([])
const loading = ref(false)
const error = ref('')

const formOpen = ref(false)
const editingId = ref<number | null>(null)
const form = ref<FormState>(emptyForm())
const saving = ref(false)
const formError = ref('')

function pad(n: number) {
  return String(n).padStart(2, '0')
}

/** ISO/UTC → value for <input type="datetime-local"> in local time. */
function toLocalInput(iso: string): string {
  const d = new Date(iso)
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}

/** datetime-local value (local time) → ISO UTC string. */
function fromLocalInput(value: string): string {
  return new Date(value).toISOString()
}

function formatDate(iso: string): string {
  return new Date(iso).toLocaleString('nb-NO', { dateStyle: 'short', timeStyle: 'short' })
}

/** Ends are stored exclusive; display the last included minute. */
function formatEnd(iso: string): string {
  return formatDate(new Date(new Date(iso).getTime() - 60_000).toISOString())
}

function emptyForm(): FormState {
  const now = new Date()
  const inAWeek = new Date(now.getTime() + 7 * 24 * 3600 * 1000)
  inAWeek.setHours(23, 59, 0, 0)
  return {
    name: '',
    title: '',
    text: '',
    discountPercent: 10,
    startsAtLocal: toLocalInput(now.toISOString()),
    endsAtLocal: toLocalInput(inAWeek.toISOString()),
    isEnabled: true,
  }
}

function status(p: Promotion): { label: string; cls: string } {
  if (p.isActiveNow) return { label: 'Aktiv nå', cls: 'bg-green-900 text-green-300' }
  if (!p.isEnabled) return { label: 'Deaktivert', cls: 'bg-gray-700 text-gray-300' }
  const now = Date.now()
  if (new Date(p.startsAtUtc).getTime() > now) return { label: 'Planlagt', cls: 'bg-blue-900 text-blue-300' }
  if (new Date(p.endsAtUtc).getTime() <= now) return { label: 'Utløpt', cls: 'bg-gray-700 text-gray-400' }
  return { label: 'Overstyrt', cls: 'bg-yellow-900 text-yellow-300' }
}

async function load() {
  loading.value = true
  error.value = ''
  try {
    promotions.value = await fetchPromotions()
  } catch {
    error.value = 'Kunne ikke laste kampanjer.'
  } finally {
    loading.value = false
  }
}

function openCreate() {
  editingId.value = null
  form.value = emptyForm()
  formError.value = ''
  formOpen.value = true
}

function openEdit(p: Promotion) {
  editingId.value = p.id
  form.value = {
    name: p.name,
    title: p.title,
    text: p.text,
    discountPercent: p.discountPercent,
    startsAtLocal: toLocalInput(p.startsAtUtc),
    // The end is stored exclusive (e.g. 00:00 the next day) — show the last
    // included minute so "23:59" round-trips the way the admin typed it.
    endsAtLocal: toLocalInput(new Date(new Date(p.endsAtUtc).getTime() - 60_000).toISOString()),
    isEnabled: p.isEnabled,
  }
  formError.value = ''
  formOpen.value = true
}

async function save() {
  formError.value = ''
  const f = form.value
  if (!f.name.trim() || !f.title.trim() || !f.text.trim()) {
    formError.value = 'Navn, tittel og tekst må fylles ut.'
    return
  }
  if (!(f.discountPercent > 0 && f.discountPercent <= 100)) {
    formError.value = 'Rabatt må være mellom 0 og 100 %.'
    return
  }
  if (!f.startsAtLocal || !f.endsAtLocal) {
    formError.value = 'Start og slutt må fylles ut.'
    return
  }
  // The end field is inclusive to the minute ("til og med 23:59"), so the stored
  // exclusive end is one minute later.
  const endsAt = new Date(new Date(f.endsAtLocal).getTime() + 60_000).toISOString()
  const req: SavePromotionRequest = {
    name: f.name.trim(),
    title: f.title.trim(),
    text: f.text.trim(),
    discountPercent: f.discountPercent,
    startsAtUtc: fromLocalInput(f.startsAtLocal),
    endsAtUtc: endsAt,
    isEnabled: f.isEnabled,
  }
  if (new Date(req.endsAtUtc) <= new Date(req.startsAtUtc)) {
    formError.value = 'Slutt må være etter start.'
    return
  }
  saving.value = true
  try {
    if (editingId.value === null) await createPromotion(req)
    else await updatePromotion(editingId.value, req)
    formOpen.value = false
    await load()
  } catch (err: any) {
    formError.value = err.response?.data?.error ?? 'Lagring feilet.'
  } finally {
    saving.value = false
  }
}

async function toggleEnabled(p: Promotion) {
  try {
    await updatePromotion(p.id, {
      name: p.name,
      title: p.title,
      text: p.text,
      discountPercent: p.discountPercent,
      startsAtUtc: p.startsAtUtc,
      endsAtUtc: p.endsAtUtc,
      isEnabled: !p.isEnabled,
    })
    await load()
  } catch {
    error.value = 'Kunne ikke oppdatere kampanjen.'
  }
}

async function remove(p: Promotion) {
  if (!confirm(`Slette kampanjen «${p.name}»?`)) return
  try {
    await deletePromotion(p.id)
    await load()
  } catch {
    error.value = 'Kunne ikke slette kampanjen.'
  }
}

onMounted(load)
</script>

<template>
  <div class="max-w-5xl mx-auto px-4 py-10">
    <div class="mb-6 flex items-start justify-between gap-4">
      <div>
        <h1 class="text-2xl font-bold text-white">Kampanjer</h1>
        <p class="text-gray-400 text-sm mt-1">
          En aktiv kampanje gir prosentrabatt på alle bannere (ikke maljer, designhonorar eller frakt),
          og tittel/tekst vises på forsiden. Overlapper flere, gjelder den med høyest rabatt.
        </p>
      </div>
      <button
        class="bg-blue-600 hover:bg-blue-500 text-white text-sm font-medium rounded-lg px-4 py-2 whitespace-nowrap"
        @click="openCreate"
      >
        + Ny kampanje
      </button>
    </div>

    <!-- Form -->
    <div v-if="formOpen" class="bg-gray-800 rounded-xl border border-gray-700 p-6 mb-6 space-y-4">
      <h2 class="font-semibold text-gray-100">{{ editingId === null ? 'Ny kampanje' : 'Rediger kampanje' }}</h2>
      <div class="grid grid-cols-1 sm:grid-cols-2 gap-4">
        <label class="block text-sm">
          <span class="text-gray-300">Navn (internt)</span>
          <input v-model="form.name" maxlength="200" class="mt-1 w-full bg-gray-900 border border-gray-600 text-gray-100 rounded-lg px-3 py-2" />
        </label>
        <label class="block text-sm">
          <span class="text-gray-300">Rabatt (%)</span>
          <input v-model.number="form.discountPercent" type="number" min="0.01" max="100" step="0.01" class="mt-1 w-full bg-gray-900 border border-gray-600 text-gray-100 rounded-lg px-3 py-2" />
        </label>
        <label class="block text-sm sm:col-span-2">
          <span class="text-gray-300">Tittel (vises for kunder)</span>
          <input v-model="form.title" maxlength="200" class="mt-1 w-full bg-gray-900 border border-gray-600 text-gray-100 rounded-lg px-3 py-2" />
        </label>
        <label class="block text-sm sm:col-span-2">
          <span class="text-gray-300">Tekst (vises for kunder)</span>
          <textarea v-model="form.text" maxlength="1000" rows="3" class="mt-1 w-full bg-gray-900 border border-gray-600 text-gray-100 rounded-lg px-3 py-2"></textarea>
        </label>
        <label class="block text-sm">
          <span class="text-gray-300">Start</span>
          <input v-model="form.startsAtLocal" type="datetime-local" class="mt-1 w-full bg-gray-900 border border-gray-600 text-gray-100 rounded-lg px-3 py-2" />
        </label>
        <label class="block text-sm">
          <span class="text-gray-300">Slutt (til og med)</span>
          <input v-model="form.endsAtLocal" type="datetime-local" class="mt-1 w-full bg-gray-900 border border-gray-600 text-gray-100 rounded-lg px-3 py-2" />
        </label>
        <label class="flex items-center gap-2 text-sm text-gray-300">
          <input v-model="form.isEnabled" type="checkbox" class="h-4 w-4" />
          Aktivert
        </label>
      </div>
      <p v-if="formError" class="text-red-400 text-sm">{{ formError }}</p>
      <div class="flex gap-3">
        <button
          :disabled="saving"
          class="bg-green-600 hover:bg-green-500 text-white text-sm font-medium rounded-lg px-4 py-2 disabled:opacity-60"
          @click="save"
        >
          {{ saving ? 'Lagrer…' : 'Lagre' }}
        </button>
        <button class="text-gray-400 hover:underline text-sm" @click="formOpen = false">Avbryt</button>
      </div>
    </div>

    <p v-if="loading" class="text-gray-400">Laster…</p>
    <p v-else-if="error" class="text-red-400">{{ error }}</p>
    <p v-else-if="promotions.length === 0" class="text-gray-400">Ingen kampanjer ennå.</p>

    <div v-else class="bg-gray-800 rounded-xl border border-gray-700 overflow-hidden">
      <table class="w-full text-sm">
        <thead class="bg-gray-900 border-b border-gray-700">
          <tr>
            <th class="text-left px-4 py-3 font-medium text-gray-400">Kampanje</th>
            <th class="text-left px-4 py-3 font-medium text-gray-400">Rabatt</th>
            <th class="text-left px-4 py-3 font-medium text-gray-400 hidden md:table-cell">Periode</th>
            <th class="text-left px-4 py-3 font-medium text-gray-400">Status</th>
            <th class="px-4 py-3"></th>
          </tr>
        </thead>
        <tbody class="divide-y divide-gray-700">
          <tr v-for="p in promotions" :key="p.id" class="hover:bg-gray-700 align-top">
            <td class="px-4 py-3">
              <div class="font-medium text-gray-200">{{ p.name }}</div>
              <div class="text-xs text-gray-300 mt-1">{{ p.title }}</div>
              <div class="text-xs text-gray-500">{{ p.text }}</div>
            </td>
            <td class="px-4 py-3 font-mono text-gray-200">{{ p.discountPercent }} %</td>
            <td class="px-4 py-3 text-gray-400 text-xs hidden md:table-cell whitespace-nowrap">
              {{ formatDate(p.startsAtUtc) }}<br />– {{ formatEnd(p.endsAtUtc) }}
            </td>
            <td class="px-4 py-3">
              <span class="text-xs font-medium rounded-full px-2 py-1 whitespace-nowrap" :class="status(p).cls">{{ status(p).label }}</span>
            </td>
            <td class="px-4 py-3 text-right whitespace-nowrap">
              <button class="text-blue-400 hover:underline text-xs font-medium mr-3" @click="openEdit(p)">Rediger</button>
              <button class="text-yellow-400 hover:underline text-xs font-medium mr-3" @click="toggleEnabled(p)">
                {{ p.isEnabled ? 'Deaktiver' : 'Aktiver' }}
              </button>
              <button class="text-red-400 hover:underline text-xs font-medium" @click="remove(p)">Slett</button>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>
