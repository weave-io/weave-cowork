export class ApiError extends Error {
  /** what's wrong, item by item, when the server lists it (a canvas package's canvas.json) */
  constructor(public status: number, message: string, public problems: string[] = []) { super(message) }
}

export async function api<T = any>(method: string, path: string, body?: unknown): Promise<T> {
  const res = await fetch('/api' + path, {
    method,
    headers: body === undefined ? undefined : { 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
    credentials: 'same-origin',
  })
  const text = await res.text()
  const data = text ? JSON.parse(text) : null
  if (!res.ok) throw new ApiError(res.status, data?.error ?? `Something went wrong (${res.status}).`)
  return data as T
}
/** Sends a file as a form's `file` (multipart), with any other fields, and reads the JSON answer. */
export async function upload<T = any>(path: string, file: Blob, name: string, fields: Record<string, string> = {}): Promise<T> {
  const form = new FormData()
  for (const [k, v] of Object.entries(fields)) form.append(k, v)
  form.append('file', file, name)
  const res = await fetch('/api' + path, { method: 'POST', body: form, credentials: 'same-origin' })
  const text = await res.text()
  const data = text ? JSON.parse(text) : null
  if (!res.ok) throw new ApiError(res.status, data?.error ?? `Something went wrong (${res.status}).`, data?.problems ?? [])
  return data as T
}

export const get = <T = any>(p: string) => api<T>('GET', p)
export const post = <T = any>(p: string, b: unknown = {}) => api<T>('POST', p, b)
export const put = <T = any>(p: string, b: unknown = {}) => api<T>('PUT', p, b)
export const patch = <T = any>(p: string, b: unknown) => api<T>('PATCH', p, b)
export const del = <T = any>(p: string) => api<T>('DELETE', p)
