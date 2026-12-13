export type AuthUser = {
  id: string
  username: string
  displayName: string
  email: string | null
  avatarKey: string
}

export type ApplicationStatus = 'Saved' | 'Applied' | 'Interview' | 'Offer' | 'Rejected' | 'Withdrawn'

export type JobApplication = {
  id: number
  companyName: string
  jobTitle: string
  location: string | null
  salary: number | null
  jobUrl: string | null
  applicationDate: string
  status: ApplicationStatus
  notes: string | null
  isFavorite: boolean
  isPriority: boolean
}

export type ApplicationRequest = Omit<JobApplication, 'id' | 'isFavorite' | 'isPriority'>

export type ApplicationFlags = Partial<Pick<JobApplication, 'isFavorite' | 'isPriority'>>

export type TimelineEntry = {
  id: number
  recordedAt: string
  note: string | null
  previousStatus: ApplicationStatus | null
  newStatus: ApplicationStatus | null
}

export type ApplicationTimeline = {
  notes: string | null
  entries: TimelineEntry[]
}

export type PagedResponse<T> = {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}

export type ApplicationImportResponse = {
  importedCount: number
}

export type ApplicationDocument = {
  id: number
  fileName: string
  sizeBytes: number
  uploadedAt: string
  applicationId: number | null
  companyName: string | null
  jobTitle: string | null
}

export type InterviewType = 'Phone' | 'Video' | 'InPerson' | 'Other'

export type InterviewRequest = {
  startsAt: string
  type: InterviewType
  location: string | null
  meetingLink: string | null
  interviewer: string | null
  notes: string | null
}

export type Interview = InterviewRequest & {
  id: number
  applicationId: number
  companyName: string
  jobTitle: string
}

export type ApplicationStatistics = {
  totalCount: number
  byStatus: Record<ApplicationStatus, number>
  byMonth: { year: number; month: number; count: number }[]
  interviewCount: number
  offerCount: number
  applicationToInterviewRate: number | null
  interviewToOfferRate: number | null
}

type ApiProblem = {
  title?: string
  detail?: string
  errors?: Record<string, string[]>
}

type CsrfResponse = {
  requestToken: string
  headerName: string
}

export class ApiError extends Error {
  readonly status: number

  constructor(message: string, status: number) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

let csrfToken: CsrfResponse | null = null

async function readProblem(response: Response): Promise<never> {
  const problem = await response.json().catch(() => null) as ApiProblem | null
  const fieldMessages = problem?.errors
    ? Object.values(problem.errors).flat().join(' ')
    : ''
  throw new ApiError(
    fieldMessages || problem?.detail || problem?.title || `Request failed (${response.status}).`,
    response.status,
  )
}

async function getCsrfToken(): Promise<CsrfResponse> {
  if (csrfToken) return csrfToken

  let response: Response
  try {
    response = await fetch('/api/auth/csrf', {
      credentials: 'include',
      cache: 'no-store',
    })
  } catch {
    throw new Error('Unable to reach JobTracker. Check your connection and try again.')
  }

  if (!response.ok) return readProblem(response)
  csrfToken = await response.json() as CsrfResponse
  return csrfToken
}

export async function refreshCsrfToken(): Promise<void> {
  csrfToken = null
  await getCsrfToken()
}

export type ApiRequestOptions = {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE'
  body?: object | Blob
  contentType?: string
}

export async function apiRequest<T>(
  path: string,
  { method = 'GET', body, contentType }: ApiRequestOptions = {},
): Promise<T> {
  const headers: Record<string, string> = {}
  const isBlob = body instanceof Blob
  const isForm = body instanceof FormData
  if (body && !isForm) {
    headers['Content-Type'] = isBlob
      ? contentType ?? body.type ?? 'application/octet-stream'
      : 'application/json'
  }

  if (method !== 'GET') {
    const csrf = await getCsrfToken()
    headers[csrf.headerName] = csrf.requestToken
  }

  let response: Response
  try {
    response = await fetch(path, {
      method,
      credentials: 'include',
      cache: 'no-store',
      headers,
      body: body ? (isBlob || isForm ? body : JSON.stringify(body)) : undefined,
    })
  } catch {
    throw new Error('Unable to reach JobTracker. Check your connection and try again.')
  }

  if (!response.ok) {
    if (method !== 'GET' && response.status === 400) csrfToken = null
    return readProblem(response)
  }

  return response.status === 204 ? undefined as T : response.json() as Promise<T>
}

export async function getCurrentUser(): Promise<AuthUser | null> {
  try {
    return await apiRequest<AuthUser>('/api/auth/me')
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) return null
    throw error
  }
}

export type ApplicationFilters = {
  search: string
  status: ApplicationStatus | ''
  location: string
  from: string
  to: string
  priority: '' | 'true' | 'false'
  newestFirst: boolean
}

export const emptyFilters: ApplicationFilters = {
  search: '',
  status: '',
  location: '',
  from: '',
  to: '',
  priority: '',
  newestFirst: true,
}

export async function getApplications(
  page: number,
  filters: ApplicationFilters,
  pageSize = 20,
): Promise<PagedResponse<JobApplication>> {
  const query = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
    newestFirst: String(filters.newestFirst),
  })
  if (filters.search.trim()) query.set('search', filters.search.trim())
  if (filters.status) query.set('status', filters.status)
  if (filters.location.trim()) query.set('location', filters.location.trim())
  if (filters.from) query.set('from', filters.from)
  if (filters.to) query.set('to', filters.to)
  if (filters.priority) query.set('priority', filters.priority)
  return apiRequest<PagedResponse<JobApplication>>(`/api/applications/?${query}`)
}

export async function getApplication(id: number): Promise<JobApplication> {
  return apiRequest<JobApplication>(`/api/applications/${id}`)
}

export function getApplicationTimeline(id: number): Promise<ApplicationTimeline> {
  return apiRequest<ApplicationTimeline>(`/api/applications/${id}/timeline`)
}

export function addApplicationNote(id: number, note: string): Promise<TimelineEntry> {
  return apiRequest<TimelineEntry>(`/api/applications/${id}/timeline/notes`, { method: 'POST', body: { note } })
}

export function getApplicationStatistics(): Promise<ApplicationStatistics> {
  return apiRequest<ApplicationStatistics>('/api/applications/statistics')
}

export async function createApplication(request: ApplicationRequest): Promise<JobApplication> {
  return apiRequest<JobApplication>('/api/applications/', { method: 'POST', body: request })
}

export async function updateApplication(
  id: number,
  request: ApplicationRequest,
): Promise<JobApplication> {
  return apiRequest<JobApplication>(`/api/applications/${id}`, { method: 'PUT', body: request })
}

export async function deleteApplication(id: number): Promise<void> {
  await apiRequest<void>(`/api/applications/${id}`, { method: 'DELETE'})
}

export async function importApplications(file: File): Promise<ApplicationImportResponse> {
  return apiRequest<ApplicationImportResponse>('/api/applications/import', {
    method: 'POST',
    body: file,
    contentType: 'text/csv',
  })
}

export function updateApplicationFlags(id: number, flags: ApplicationFlags): Promise<void> {
  return apiRequest<void>(`/api/applications/${id}/flags`, { method: 'PATCH', body: flags })
}

export function getDocuments(): Promise<ApplicationDocument[]> {
  return apiRequest<ApplicationDocument[]>('/api/documents')
}

export function uploadDocument(file: File, applicationId: number | null): Promise<ApplicationDocument> {
  const body = new FormData()
  body.append('file', file)
  if (applicationId !== null) body.append('applicationId', String(applicationId))
  return apiRequest<ApplicationDocument>('/api/documents', { method: 'POST', body })
}

export function setDocumentAttachment(id: number, applicationId: number | null): Promise<ApplicationDocument> {
  return apiRequest<ApplicationDocument>(`/api/documents/${id}/attachment`, {
    method: 'PUT', body: { applicationId },
  })
}

export function deleteDocument(id: number): Promise<void> {
  return apiRequest<void>(`/api/documents/${id}`, { method: 'DELETE' })
}

export function getInterviews(upcoming: boolean, applicationId?: number, limit?: number): Promise<Interview[]> {
  const query = new URLSearchParams({ upcoming: String(upcoming) })
  if (applicationId !== undefined) query.set('applicationId', String(applicationId))
  if (limit !== undefined) query.set('limit', String(limit))
  return apiRequest<Interview[]>(`/api/interviews?${query}`)
}

export function createInterview(applicationId: number, request: InterviewRequest): Promise<Interview> {
  return apiRequest<Interview>(`/api/applications/${applicationId}/interviews`, { method: 'POST', body: request })
}

export function updateInterview(id: number, request: InterviewRequest): Promise<Interview> {
  return apiRequest<Interview>(`/api/interviews/${id}`, { method: 'PUT', body: request })
}

export function deleteInterview(id: number): Promise<void> {
  return apiRequest<void>(`/api/interviews/${id}`, { method: 'DELETE' })
}
