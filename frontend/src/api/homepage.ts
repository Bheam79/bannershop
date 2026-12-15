import apiClient from './client'

export interface HeroExample {
  imageUrl: string
  altText: string
}

export interface FeaturedCategory {
  category: string
  nameNb: string
}

export interface HomepageContent {
  heroExamples: HeroExample[]
  featuredCategory: FeaturedCategory | null
}

export interface AdminHomepageExample extends HeroExample {
  id: number
  isShown: boolean
}

export interface AdminHomepage {
  examples: AdminHomepageExample[]
  featuredTemplateId: number | null
}

export async function fetchHomepage() {
  const { data } = await apiClient.get<HomepageContent>('/homepage')
  return data
}

export async function fetchAdminHomepage() {
  const { data } = await apiClient.get<AdminHomepage>('/admin/homepage')
  return data
}

export async function saveHomepage(request: {
  orderedExampleIds: number[]
  shownExampleIds: number[]
  featuredTemplateId: number | null
}) {
  await apiClient.put('/admin/homepage', request)
}

export async function uploadHomepageExample(image: File, altText: string) {
  const form = new FormData()
  form.append('image', image)
  form.append('altText', altText)
  const { data } = await apiClient.post<AdminHomepageExample>('/admin/homepage/examples', form, {
    headers: { 'Content-Type': 'multipart/form-data' },
  })
  return data
}
