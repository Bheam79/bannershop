import apiClient from './client'

/** BANNERSH-318: customer-facing view of the active sitewide promotion. */
export interface ActivePromotion {
  title: string
  text: string
  discountPercent: number
  endsAtUtc: string
}

/** BANNERSH-318: admin view of a promotion. */
export interface Promotion {
  id: number
  name: string
  title: string
  text: string
  discountPercent: number
  startsAtUtc: string
  endsAtUtc: string
  isEnabled: boolean
  isActiveNow: boolean
}

export type SavePromotionRequest = Omit<Promotion, 'id' | 'isActiveNow'>

/** Returns the active promotion, or null when none is running. */
export async function fetchActivePromotion(): Promise<ActivePromotion | null> {
  const res = await apiClient.get<ActivePromotion | ''>('/promotions/active')
  return res.status === 200 && res.data ? res.data : null
}

export async function fetchPromotions(): Promise<Promotion[]> {
  const { data } = await apiClient.get<Promotion[]>('/admin/promotions')
  return data
}

export async function createPromotion(req: SavePromotionRequest): Promise<Promotion> {
  const { data } = await apiClient.post<Promotion>('/admin/promotions', req)
  return data
}

export async function updatePromotion(id: number, req: SavePromotionRequest): Promise<Promotion> {
  const { data } = await apiClient.put<Promotion>(`/admin/promotions/${id}`, req)
  return data
}

export async function deletePromotion(id: number): Promise<void> {
  await apiClient.delete(`/admin/promotions/${id}`)
}
