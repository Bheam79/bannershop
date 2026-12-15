import { readonly, ref } from 'vue'
import type { PaymentIntent } from '@stripe/stripe-js'
import { useAuthStore } from '@/stores/auth'

const PIXEL_ID = '3554135964766107'
export const MARKETING_CONSENT_KEY = 'bannershop_marketing_consent'
type Choice = 'granted' | 'denied'

function parseChoice(value: string | null): Choice | null {
  return value === 'granted' || value === 'denied' ? value : null
}

function readChoice() {
  try { return parseChoice(localStorage.getItem(MARKETING_CONSENT_KEY)) } catch { return null }
}

const choice = ref(readChoice())
export const marketingConsent = readonly(choice)
export const cookieSettingsOpen = ref(false)

export function setMarketingConsent(value: Choice) {
  choice.value = value
  try { localStorage.setItem(MARKETING_CONSENT_KEY, value) } catch { /* current tab only */ }
  cookieSettingsOpen.value = false
}

export function syncMarketingConsent(event: StorageEvent) {
  if (event.key === MARKETING_CONSENT_KEY || event.key === null) choice.value = readChoice()
}

type Pixel = ((...args: unknown[]) => void) & {
  callMethod?: (...args: unknown[]) => void
  queue: unknown[][]
  push: Pixel
  loaded: boolean
  version: string
}
const pixelWindow = window as Window & { fbq?: Pixel; _fbq?: Pixel }
let loading: Promise<Pixel | null> | undefined
let enabled = false
let pageViewSent = false

export function enableCustomerPixel(isCustomerPage: boolean) {
  const allow = isCustomerPage && choice.value === 'granted'
  if (enabled === allow) return
  enabled = allow
  if (!allow) {
    pixelWindow.fbq?.('consent', 'revoke')
    return
  }
  if (loading) pixelWindow.fbq?.('consent', 'grant')
  void track('PageView')
}

function getPixel() {
  if (!enabled || choice.value !== 'granted') return null
  if (!loading) {
    const pixel = ((...args: unknown[]) => {
      if (pixel.callMethod) pixel.callMethod(...args)
      else pixel.queue.push(args)
    }) as Pixel
    Object.assign(pixel, { queue: [], push: pixel, loaded: true, version: '2.0' })
    pixelWindow.fbq = pixelWindow._fbq = pixel
    // Manual events only. Do not allow automatic button/page metadata collection
    // or supply advanced-matching fields to init.
    pixel('set', 'autoConfig', false, PIXEL_ID)
    pixel('init', PIXEL_ID)
    loading = new Promise(resolve => {
      const script = document.createElement('script')
      script.async = true
      script.src = 'https://connect.facebook.net/en_US/fbevents.js'
      script.onload = () => resolve(pixel.callMethod ? pixel : null)
      script.onerror = () => resolve(null)
      document.head.appendChild(script)
    })
  }
  return loading
}

async function track(event: 'PageView' | 'InitiateCheckout') {
  const pixel = await getPixel()
  if (!pixel || !enabled || choice.value !== 'granted') return
  if (event === 'PageView') {
    if (pageViewSent) return
    pageViewSent = true
  }
  try { pixel('trackSingle', PIXEL_ID, event) } catch { /* optional tracking */ }
}

export function trackCheckoutStart() {
  if (!enabled || choice.value !== 'granted') return false
  void track('InitiateCheckout')
  return true
}

export async function trackConfirmedPurchase(orderId: number, intent: PaymentIntent | undefined) {
  if (!intent?.livemode || !['requires_capture', 'succeeded'].includes(intent.status)) return
  const auth = useAuthStore()
  try {
    // Don't claim the conversion when the SDK is blocked or consent is absent.
    const pixel = await getPixel()
    if (!pixel || !enabled || choice.value !== 'granted' || !auth.accessToken) return
    // An optional analytics request must not trigger the API client's login redirect.
    const response = await fetch(`/api/orders/${orderId}/meta-purchase`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${auth.accessToken}` },
      body: JSON.stringify({ paymentIntentId: intent.id }),
      keepalive: true,
    })
    if (response.status !== 200) return
    const { valueNok } = await response.json() as { valueNok: number }
    if (enabled && choice.value === 'granted' && Number.isFinite(valueNok) && valueNok > 0) {
      pixel('trackSingle', PIXEL_ID, 'Purchase', { value: valueNok, currency: 'NOK' })
    }
  } catch {
    // Measurement is best-effort; it must never delay or interrupt checkout.
  }
}
