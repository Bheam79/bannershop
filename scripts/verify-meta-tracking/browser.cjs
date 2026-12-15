const assert = require('node:assert/strict')
const { chromium, expect } = require(process.env.PLAYWRIGHT_MODULE || '../../e2e/node_modules/@playwright/test')

const base = process.env.META_SMOKE_URL
assert.match(base || '', /^http:\/\/127\.0\.0\.1:\d+$/)
const pixelId = '3554135964766107'
const authorized = { paymentIntent: { id: 'pi_fixture', status: 'requires_capture', livemode: true } }

async function fixture(browser, { stripeResults = [authorized], orderId = 325, blockMeta = false, claimStatus = 200 } = {}) {
  const page = await browser.newPage()
  page.setDefaultTimeout(5000)
  let claims = 0
  let metaRequests = 0
  await page.addInitScript(results => {
    window.metaCalls = []
    window.stripeResults = results
    localStorage.setItem('access_token', 'fixture')
    localStorage.setItem('user', JSON.stringify({
      id: 1, name: 'Fixture Personal Name', email: 'fixture@example.test', role: 'Customer',
    }))
  }, stripeResults)
  await page.route('**/*', async route => {
    const url = new URL(route.request().url())
    if (url.hostname === 'connect.facebook.net') {
      metaRequests++
      if (blockMeta) return route.abort()
      return route.fulfill({ contentType: 'application/javascript', body:
        'fbq.callMethod = (...args) => window.metaCalls.push(args); fbq.queue.splice(0).forEach(x => fbq(...x));' })
    }
    if (url.hostname === 'js.stripe.com') {
      return route.fulfill({ contentType: 'application/javascript', body: `
        window.Stripe = () => ({
          elements: () => ({create: () => ({mount(el) { el.textContent = 'Fixture card' }, on() {}, unmount() {}})}),
          confirmCardPayment: async () => { ++window.confirmCalls; return window.stripeResults.shift() },
        });
        window.confirmCalls = 0;
      ` })
    }
    if (url.origin !== base) return route.abort()
    if (!url.pathname.startsWith('/api/')) return route.continue()
    const json = (data, status = 200) => route.fulfill({ json: data, status })
    switch (url.pathname) {
      case '/api/config/stripe': return json({ publishableKey: 'pk_test_fixture' })
      case '/api/sizes/price': return json({ priceNok: 123.45, originalPriceNok: 123.45 })
      case '/api/orders/draft': return json({
        orderId, clientSecret: 'pi_fixture_secret_synthetic', totalNok: 123.45,
        breakdown: { itemsSubtotalNok: 123.45, shippingCostNok: 0, expressFeeNok: 0, aiActivationFeeNok: 0 },
      })
      case `/api/orders/${orderId}/retry-payment`:
        return json({ orderId, clientSecret: 'pi_fixture_secret_synthetic', totalNok: 123.45, alreadyPaid: false })
      case `/api/orders/${orderId}/meta-purchase`:
        claims++
        assert.deepEqual(route.request().postDataJSON(), { paymentIntentId: 'pi_fixture' })
        return claimStatus === 204 ? route.fulfill({ status: 204 }) : json({ valueNok: 123.45 })
      case `/api/orders/${orderId}`: return json({
        id: orderId, status: 'PendingPayment', totalNok: 123.45, shippingCostNok: 0, items: [],
      })
      case '/api/analytics/track':
      case '/api/promotions/active': return route.fulfill({ status: 204 })
      default: return json([])
    }
  })
  async function events() {
    return page.evaluate(() => window.metaCalls.filter(([command]) => command === 'track' || command === 'trackSingle')
      .map(([command, ...args]) => command === 'trackSingle' ? args.slice(1) : args))
  }
  async function checkout() {
    await page.evaluate(async () => {
      const app = document.querySelector('#app').__vue_app__
      const { useCartStore } = await import('/src/stores/cart.ts')
      const { useCheckoutStore } = await import('/src/stores/checkout.ts')
      const pinia = app.config.globalProperties.$pinia
      useCartStore(pinia).addItem({ bannerSizeId: 1, widthCm: 300, heightCm: 150, materialId: 1,
        bannerSizeName: 'Fixture Personalized Design', quantity: 1, unitPriceNok: 123.45, eyeletFeeNok: 0, eyeletOption: 'None' })
      useCheckoutStore(pinia).setCheckout({ recipientName: 'Fixture Personal Name', customerPhone: '98765432',
        address: { line1: '', city: '', postalCode: '' }, deliveryType: 'Pickup', shippingCostNok: 0,
        expressFeeNok: 0, packingMode: 'Folded' })
      await app.config.globalProperties.$router.push('/checkout')
    })
    await page.getByRole('heading', { name: 'Handlekurv', exact: true }).waitFor()
  }
  async function pay() {
    await page.getByRole('button', { name: 'Gå til betaling' }).click()
    await page.waitForURL('**/checkout/payment')
    await page.getByRole('button', { name: /^Betal / }).click()
  }
  async function resume() {
    await page.goto(`${base}/account/orders/${orderId}/pay`)
    await page.getByText('Fixture card').waitFor()
    await page.getByRole('button', { name: /^Betal / }).click()
  }
  async function confirmation() {
    await page.waitForURL(`**/checkout/confirmation/${orderId}`)
    await page.getByRole('heading', { name: 'Tusen takk for din bestilling!' }).waitFor()
  }
  const allow = () => page.getByRole('button', { name: 'Tillat markedsføring' }).click()
  const reject = () => page.getByRole('button', { name: 'Kun nødvendige' }).click()
  return { page, events, checkout, pay, resume, confirmation, allow, reject,
    claims: () => claims, metaRequests: () => metaRequests }
}

;(async () => {
  const browser = await chromium.launch()
  try {
    const f = await fixture(browser)
    await f.page.goto(base + '/')
    if (process.env.META_SMOKE_BASELINE === '1') {
      await f.checkout()
      await f.pay()
      await f.confirmation()
      assert.equal(await f.page.evaluate(() => window.confirmCalls), 1)
      assert.deepEqual(await f.events(), [['PageView']])
      console.log('Reproduced: PageView fired before opt-in; no InitiateCheckout or Purchase after checkout and authorized card payment.')
      return
    }

    // Empty checkout doesn't produce an event. Opting in while a real checkout
    // is active starts measurement, and revisiting it doesn't count twice.
    await f.page.goto(base + '/checkout')
    await f.page.waitForURL(base + '/')
    await f.page.getByRole('button', { name: 'Tillat markedsføring' }).waitFor()
    assert.equal(f.metaRequests(), 0)
    await f.checkout()
    assert.deepEqual(await f.events(), [])
    await f.allow()
    const purchase = ['Purchase', { value: 123.45, currency: 'NOK' }]
    await expect.poll(f.events).toEqual([['PageView'], ['InitiateCheckout']])
    await f.page.evaluate(async () => {
      const router = document.querySelector('#app').__vue_app__.config.globalProperties.$router
      await router.push('/')
      await router.push('/checkout')
    })
    await f.pay()
    await f.confirmation()
    await expect.poll(f.events).toEqual([['PageView'], ['InitiateCheckout'], purchase])
    assert.deepEqual(await f.page.evaluate(() => window.metaCalls), [
      ['set', 'autoConfig', false, pixelId], ['init', pixelId],
      ['trackSingle', pixelId, 'PageView'], ['trackSingle', pixelId, 'InitiateCheckout'],
      ['trackSingle', pixelId, ...purchase],
    ])
    assert.equal(f.claims(), 1)
    await f.page.reload()
    await f.page.getByRole('heading', { name: 'Tusen takk for din bestilling!' }).waitFor()
    await expect.poll(f.events).toEqual([['PageView']])
    assert.equal(f.claims(), 1)

    const retry = await fixture(browser, { stripeResults: [
      { error: { message: 'Fixture card declined' } }, authorized,
    ] })
    await retry.page.goto(base + '/')
    await retry.allow()
    await retry.resume()
    await retry.page.getByText('Fixture card declined').waitFor()
    assert.equal(retry.claims(), 0)
    await retry.page.getByRole('button', { name: /^Betal / }).click()
    await retry.confirmation()
    await expect.poll(retry.events).toEqual([['PageView'], purchase])

    // Already claimed by another browser/tab: it gets no Purchase value.
    const duplicate = await fixture(browser, { claimStatus: 204 })
    await duplicate.page.goto(base + '/')
    await duplicate.allow()
    await duplicate.resume()
    await duplicate.confirmation()
    await expect.poll(duplicate.claims).toBe(1)
    assert.deepEqual(await duplicate.events(), [['PageView']])

    const withdrawn = await fixture(browser)
    await withdrawn.page.goto(base + '/')
    await withdrawn.allow()
    await expect.poll(withdrawn.events).toEqual([['PageView']])
    await withdrawn.page.getByRole('button', { name: 'Innstillinger for informasjonskapsler' }).click()
    await withdrawn.reject()
    assert.deepEqual(await withdrawn.page.evaluate(() => window.metaCalls.at(-1)), ['consent', 'revoke'])
    await withdrawn.checkout()
    await withdrawn.pay()
    await withdrawn.confirmation()
    assert.equal(withdrawn.claims(), 0)
    assert.deepEqual(await withdrawn.events(), [['PageView']])
    const beforeReload = withdrawn.metaRequests()
    await withdrawn.page.reload()
    await withdrawn.page.getByRole('heading', { name: 'Tusen takk for din bestilling!' }).waitFor()
    assert.equal(withdrawn.metaRequests(), beforeReload)
    assert.deepEqual(await withdrawn.events(), [])

    for (const options of [
      { blockMeta: true },
      { stripeResults: [{ paymentIntent: { ...authorized.paymentIntent, livemode: false } }] },
      { stripeResults: [{ paymentIntent: { ...authorized.paymentIntent, status: 'processing' } }] },
    ]) {
      const noPurchase = await fixture(browser, options)
      await noPurchase.page.goto(base + '/')
      await noPurchase.allow()
      await noPurchase.checkout()
      await noPurchase.pay()
      await noPurchase.confirmation()
      assert.equal(noPurchase.claims(), 0)
      assert.equal((await noPurchase.events()).filter(([name]) => name === 'Purchase').length, 0)
    }
    console.log('Passed: opt-in/withdrawal, nonempty checkout, confirmed Purchase at 123.45 NOK, payment failure/retry, duplicate claims, SDK blocking, test and unconfirmed payments.')
  } finally {
    await browser.close()
  }
})().catch(e => { console.error(e); process.exitCode = 1 })
