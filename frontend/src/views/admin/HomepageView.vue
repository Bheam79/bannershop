<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { fetchTemplates, type BannerTemplateItem } from '@/api/designRequests'
import {
  fetchAdminHomepage, saveHomepage, uploadHomepageExample, type AdminHomepageExample,
} from '@/api/homepage'

const templates = ref<BannerTemplateItem[]>([])
const examples = ref<AdminHomepageExample[]>([])
const featuredTemplateId = ref<number | null>(null)
const selected = computed(() => examples.value.filter(e => e.isShown))
const loading = ref(true)
const loadError = ref(false)
const busy = ref(false)
const error = ref('')
const notice = ref('')
const draggedId = ref<number | null>(null)
const altText = ref('')
const imageInput = ref<HTMLInputElement | null>(null)

async function load() {
  loading.value = true
  loadError.value = false
  try {
    const [content, options] = await Promise.all([fetchAdminHomepage(), fetchTemplates()])
    examples.value = content.examples
    featuredTemplateId.value = content.featuredTemplateId
    templates.value = options
  } catch {
    loadError.value = true
  } finally {
    loading.value = false
  }
}
onMounted(load)

function move(from: number, to: number) {
  if (busy.value || from < 0 || to < 0 || to >= examples.value.length || from === to) return
  const [example] = examples.value.splice(from, 1)
  if (example) examples.value.splice(to, 0, example)
  notice.value = ''
}

function startDrag(event: DragEvent, id: number) {
  if (busy.value || !event.dataTransfer) return
  draggedId.value = id
  event.dataTransfer.effectAllowed = 'move'
  event.dataTransfer.setData('text/plain', String(id))
}

function drop(to: number) {
  if (draggedId.value === null) return
  move(examples.value.findIndex(e => e.id === draggedId.value), to)
  draggedId.value = null
}

function errorMessage(e: unknown, fallback: string) {
  return (e as { response?: { data?: { error?: string } } }).response?.data?.error ?? fallback
}

async function publish() {
  if (busy.value || selected.value.length !== 2) return
  busy.value = true
  notice.value = error.value = ''
  try {
    await saveHomepage({
      orderedExampleIds: examples.value.map(e => e.id),
      shownExampleIds: selected.value.map(e => e.id),
      featuredTemplateId: featuredTemplateId.value,
    })
    notice.value = 'Forsiden er oppdatert.'
  } catch (e) {
    error.value = errorMessage(e, 'Kunne ikke oppdatere forsiden. Prøv igjen.')
  } finally {
    busy.value = false
  }
}

async function upload() {
  const image = imageInput.value?.files?.[0]
  if (!image || busy.value || !altText.value.trim()) return
  notice.value = error.value = ''
  if (image.size > 10 * 1024 * 1024) {
    error.value = 'Bildet kan ikke være større enn 10 MB.'
    return
  }

  busy.value = true
  try {
    examples.value.push(await uploadHomepageExample(image, altText.value.trim()))
    altText.value = ''
    if (imageInput.value) imageInput.value.value = ''
    notice.value = 'Bildet er lagt til i listen. Velg det og publiser for å vise det på forsiden.'
  } catch (e) {
    error.value = errorMessage(e, 'Kunne ikke laste opp bildet. Prøv et JPEG-, PNG- eller WebP-bilde.')
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="max-w-4xl mx-auto px-4 py-8 space-y-6">
    <h1 class="text-2xl font-bold text-gray-100">Forside</h1>

    <p v-if="loading" class="text-gray-400">Laster forsideinnhold …</p>
    <div v-else-if="loadError" role="alert" class="text-red-300">
      Kunne ikke laste forsideinnhold.
      <button type="button" class="underline" @click="load">Prøv igjen</button>
    </div>
    <template v-else>
      <form class="space-y-6" @submit.prevent="publish">
        <fieldset :disabled="busy" class="space-y-6 min-w-0">
          <section class="bg-gray-800 border border-gray-700 rounded-xl p-4 space-y-3">
            <h2 class="font-semibold text-gray-100">Eksempelbilder øverst på forsiden</h2>
            <p class="text-sm text-gray-300">
              Velg to bilder. Dra for å endre rekkefølgen, eller bruk pilknappene.
              Det første valgte bildet vises fremst. Fjern ett valg før du bytter bilde.
            </p>
            <p aria-live="polite" class="text-sm text-gray-300">{{ selected.length }} av 2 valgt</p>
            <ol class="space-y-2">
              <li
                v-for="(example, index) in examples" :key="example.id"
                class="flex flex-wrap items-center gap-3 bg-gray-900 border border-gray-700 rounded-lg p-2"
                :class="{ 'opacity-50': draggedId === example.id }"
                @dragover.prevent
                @drop.prevent="drop(index)"
              >
                <span
                  :draggable="!busy" aria-hidden="true" class="cursor-grab p-1 text-gray-400"
                  @dragstart="startDrag($event, example.id)" @dragend="draggedId = null"
                >⠿</span>
                <img :src="example.imageUrl" alt="" draggable="false" loading="lazy" class="w-24 h-14 rounded object-cover">
                <label class="flex flex-1 items-center gap-2 text-sm text-gray-100 min-w-32">
                  <input
                    v-model="example.isShown" type="checkbox"
                    :disabled="!example.isShown && selected.length >= 2" @change="notice = ''"
                  >
                  {{ example.altText }}
                  <span v-if="example.isShown" class="text-gray-400">(plass {{ selected.indexOf(example) + 1 }})</span>
                </label>
                <div class="flex gap-2">
                  <button
                    type="button" class="rounded border border-gray-600 px-2 text-gray-100 disabled:opacity-40"
                    :aria-label="`Flytt ${example.altText} opp`" :disabled="index === 0" @click="move(index, index - 1)"
                  >↑</button>
                  <button
                    type="button" class="rounded border border-gray-600 px-2 text-gray-100 disabled:opacity-40"
                    :aria-label="`Flytt ${example.altText} ned`" :disabled="index === examples.length - 1" @click="move(index, index + 1)"
                  >↓</button>
                </div>
              </li>
            </ol>
          </section>

          <section class="bg-gray-800 border border-gray-700 rounded-xl p-4 space-y-2">
            <h2 class="font-semibold text-gray-100"><label for="featured-template">Første anledning på forsiden</label></h2>
            <p class="text-sm text-gray-300">Velg hvilken feiringsmal som skal ligge først under «Velg anledning».</p>
            <select
              id="featured-template" v-model="featuredTemplateId"
              class="bg-gray-900 border border-gray-600 rounded px-3 py-2 text-gray-100" @change="notice = ''"
            >
              <option :value="null">Standard (Bursdag først)</option>
              <option v-for="template in templates" :key="template.id" :value="template.id">
                {{ template.category === 'Other' ? 'Sommerfest (Annen feiring)' : template.nameNb }}
              </option>
            </select>
          </section>
        </fieldset>

        <button
          type="submit" :disabled="busy || selected.length !== 2"
          class="rounded bg-blue-600 px-4 py-2 font-semibold text-white disabled:opacity-50"
        >Publiser på forsiden</button>
      </form>

      <form class="bg-gray-800 border border-gray-700 rounded-xl p-4" @submit.prevent="upload">
        <h2 class="font-semibold text-gray-100 mb-3">Legg til eksempelbilde</h2>
        <fieldset :disabled="busy" class="grid gap-3 min-w-0">
          <label class="grid gap-1 text-sm text-gray-300">
            Bildefil (JPEG, PNG eller WebP, maks 10 MB)
            <input
              ref="imageInput" type="file" accept="image/jpeg,image/png,image/webp" required
              class="text-gray-100 file:mr-3 file:rounded file:bg-gray-700 file:px-3 file:py-2 file:text-white"
            >
          </label>
          <label class="grid gap-1 text-sm text-gray-300">
            Kort bildebeskrivelse
            <input v-model="altText" maxlength="160" required class="bg-gray-900 border border-gray-600 rounded px-3 py-2 text-gray-100">
          </label>
          <button type="submit" class="justify-self-start rounded bg-gray-700 px-4 py-2 text-white disabled:opacity-50">Last opp bilde</button>
        </fieldset>
      </form>

      <p v-if="error" role="alert" class="text-red-300">{{ error }}</p>
      <p v-if="notice" role="status" class="text-green-300">{{ notice }}</p>
    </template>
  </div>
</template>
