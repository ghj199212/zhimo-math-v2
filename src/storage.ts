import type { Note, NoteMeta } from './types'

// 存储抽象：Tauri 走 Rust commands（原子写文件），浏览器预览走 IndexedDB。
export const isTauri = typeof window !== 'undefined' && '__TAURI_INTERNALS__' in window
async function invoke<T>(cmd: string, args?: Record<string, unknown>): Promise<T> {
  const { invoke: inv } = await import('@tauri-apps/api/core')
  return inv<T>(cmd, args)
}

// ---- IndexedDB fallback ----
function idb(): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    const req = indexedDB.open('zhimo-math', 1)
    req.onupgradeneeded = () => {
      req.result.createObjectStore('notes')
      req.result.createObjectStore('pdfs')
    }
    req.onsuccess = () => resolve(req.result)
    req.onerror = () => reject(req.error)
  })
}
async function idbOp<T>(store: string, mode: IDBTransactionMode, run: (s: IDBObjectStore) => IDBRequest<T>): Promise<T> {
  const db = await idb()
  return new Promise((resolve, reject) => {
    const req = run(db.transaction(store, mode).objectStore(store))
    req.onsuccess = () => resolve(req.result)
    req.onerror = () => reject(req.error)
  })
}

export async function listNotes(): Promise<NoteMeta[]> {
  if (isTauri) return invoke<NoteMeta[]>('list_notes')
  const all = await idbOp<Note[]>('notes', 'readonly', (s) => s.getAll() as IDBRequest<Note[]>)
  return all.map(({ sheets, ...meta }) => ({ ...meta, pages: sheets.length }))
    .sort((a, b) => b.updated - a.updated)
}
export async function readNote(id: string): Promise<Note> {
  if (isTauri) return JSON.parse(await invoke<string>('read_note', { id })) as Note
  const note = await idbOp<Note | undefined>('notes', 'readonly', (s) => s.get(id) as IDBRequest<Note | undefined>)
  if (!note) throw new Error('笔记不存在')
  return note
}
export async function saveNote(note: Note): Promise<void> {
  if (isTauri) { await invoke('save_note', { id: note.id, json: JSON.stringify(note) }); return }
  await idbOp('notes', 'readwrite', (s) => s.put(note, note.id))
}
export async function deleteNote(id: string): Promise<void> {
  if (isTauri) { await invoke('delete_note', { id }); return }
  await idbOp('notes', 'readwrite', (s) => s.delete(id))
  await idbOp('pdfs', 'readwrite', (s) => s.delete(id))
}
export async function putPdf(id: string, bytes: Uint8Array): Promise<void> {
  if (isTauri) { await invoke('put_pdf', { id, bytes: Array.from(bytes) }); return }
  await idbOp('pdfs', 'readwrite', (s) => s.put(bytes, id))
}
export async function getPdf(id: string): Promise<Uint8Array> {
  if (isTauri) return new Uint8Array(await invoke<number[]>('get_pdf', { id }))
  const bytes = await idbOp<Uint8Array | undefined>('pdfs', 'readonly', (s) => s.get(id) as IDBRequest<Uint8Array | undefined>)
  if (!bytes) throw new Error('原始 PDF 不存在')
  return bytes
}
export async function exportFile(name: string, bytes: Uint8Array): Promise<boolean> {
  if (isTauri) return invoke<boolean>('export_file', { name, bytes: Array.from(bytes) })
  const url = URL.createObjectURL(new Blob([bytes.buffer as ArrayBuffer]))
  const a = document.createElement('a')
  a.href = url; a.download = name; a.click()
  setTimeout(() => URL.revokeObjectURL(url), 4000)
  return true
}
export async function toggleFullscreen(): Promise<boolean> {
  if (isTauri) return invoke<boolean>('toggle_fullscreen')
  if (document.fullscreenElement) { await document.exitFullscreen(); return false }
  await document.documentElement.requestFullscreen()
  return true
}
export async function onCloseRequest(handler: () => Promise<void>): Promise<() => void> {
  if (!isTauri) {
    const fn = () => { void handler() }
    window.addEventListener('pagehide', fn)
    return () => window.removeEventListener('pagehide', fn)
  }
  const { getCurrentWindow } = await import('@tauri-apps/api/window')
  const win = getCurrentWindow()
  const unlisten = await win.onCloseRequested(async (event) => {
    event.preventDefault()
    try { await handler() } finally { await win.destroy() }
  })
  return () => { void unlisten() }
}
