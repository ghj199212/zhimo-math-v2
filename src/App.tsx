import {
  useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode,
} from 'react'
import {
  Bookmark, BookOpen, ChevronDown, ChevronLeft, ChevronRight, Crop, Download, Eraser, FileUp,
  Hand, Highlighter, Image as ImageIcon, Lasso, Minus, MoveHorizontal, PanelLeftOpen, Pen as PenIcon, PenTool,
  Plus, Presentation, Redo2, Scan, Search, Settings2, Shapes, SquareDashed, Star, Trash2,
  Type, Undo2, X, ChartSpline, Zap, SquarePlus,
} from 'lucide-react'
import Board, { type Brushes } from './Board'
import { tryCompile } from './expr'
import { cloneItem, drawGraph, type Rect } from './paint'
import { captureRegion, exportPdf, exportPng, openPdf, renderSheet, type PdfSource } from './pdf'
import {
  deleteNote, exportFile, getPdf, listNotes, onCloseRequest, putPdf, readNote,
  saveNote, toggleFullscreen,
} from './storage'
import {
  COLORS, blankSheet, createNote, uid,
  type Graph, type Item, type Note, type NoteMeta, type Paper, type Pen,
  type ShapeKind, type Sheet, type Style, type TextBox, type Tool,
} from './types'

const PEN_NAMES: Record<Pen, string> = { ball: '圆珠笔', fountain: '钢笔', highlighter: '荧光笔' }
const SHAPES: { kind: ShapeKind; name: string }[] = [
  { kind: 'line', name: '线段' }, { kind: 'arrow', name: '箭头' }, { kind: 'point', name: '实心点' },
  { kind: 'axes', name: '坐标系' }, { kind: 'grid', name: '网格' },
  { kind: 'triangle', name: '三角形' }, { kind: 'rightTriangle', name: '直角三角形' },
  { kind: 'rect', name: '矩形' },
  { kind: 'ellipse', name: '圆与椭圆' }, { kind: 'pentagon', name: '五边形' },
  { kind: 'hexagon', name: '六边形' },
  { kind: 'cube', name: '长方体' }, { kind: 'cylinder', name: '圆柱' },
  { kind: 'cone', name: '圆锥' }, { kind: 'sphere', name: '球' }, { kind: 'pyramid', name: '四棱锥' },
  // 菱形/数轴/角/弧线/正弦/余弦/抛物线/贝塞尔已从面板删除（用户要求）；
  // 绘制代码保留：停顿修正仍可生成，已有笔记仍可显示/导出。
]
const QUICK_COLORS = [
  { color: '#1c2436', name: '黑色', key: '1' },
  { color: '#ed4049', name: '红色', key: '2' },
  { color: '#2464e9', name: '蓝色', key: '3' },
]
const SHORTCUTS: [string, string][] = [
  ['Ctrl+Z / Ctrl+Y', '撤销 / 重做'], ['1 / 2 / 3', '黑 / 红 / 蓝'],
  ['B / F / H', '圆珠笔 / 钢笔 / 荧光笔'], ['E / V / G', '橡皮 / 套索 / 平移'],
  ['L / S', '激光笔 / 数学图形'], ['[ 与 ]', '笔刷变细 / 变粗'],
  ['Delete', '删除选中'], ['Ctrl+D', '复制选中'], ['Ctrl+A', '全选本页'],
  ['Ctrl+S', '立即保存'], ['Esc', '取消选择 / 关闭面板'],
]
const style = (color: string, width: number, opacity = 1): Style => ({ color, width, opacity, dash: 'solid' })
type Settings = {
  brushes: Brushes
  presets: { pen: Pen; brush: Style }[] // 旧数据保留，不再展示
  perfectShapes: boolean
  eraserMode: 'stroke' | 'part'
  eraserSize: number
  selectionMode: 'rect' | 'free'
  shapeFill: boolean
  snap: boolean
  dock: 'bottom' | 'left' | 'right'
  displayMode: 'single' | 'continuous'
  author: string
}
export const widthRange = (tool: Pen | 'shape') =>
  tool === 'highlighter' ? { min: 8, max: 40, step: 1 } : { min: 1, max: 10, step: 0.1 }
const clampWidth = (tool: Pen | 'shape', w: number) => {
  const { min, max } = widthRange(tool)
  return Math.min(max, Math.max(min, Math.round(w * 10) / 10))
}
const DEFAULT_SETTINGS: Settings = {
  brushes: {
    ball: style('#2464e9', 3.2), fountain: style('#1c2436', 5),
    highlighter: style('#ffdb30', 24, 0.48), shape: style('#2464e9', 2.6),
  },
  presets: [
    { pen: 'ball', brush: style('#2464e9', 3.2) },
    { pen: 'ball', brush: style('#ed4049', 3.2) },
    { pen: 'highlighter', brush: style('#ffdb30', 24, 0.48) },
  ],
  perfectShapes: true, eraserMode: 'stroke', eraserSize: 26,
  selectionMode: 'free', shapeFill: false, snap: true, dock: 'bottom',
  displayMode: 'single', author: '高洪吉',
}
function loadSettings(): Settings {
  try {
    const saved = JSON.parse(localStorage.getItem('zhimo-settings') ?? 'null')
    if (saved?.brushes?.ball) {
      const brushes = { ...DEFAULT_SETTINGS.brushes, ...saved.brushes }
      for (const k of ['ball', 'fountain', 'highlighter', 'shape'] as const)
        brushes[k] = { ...brushes[k], width: clampWidth(k, brushes[k].width || DEFAULT_SETTINGS.brushes[k].width) }
      return { ...DEFAULT_SETTINGS, ...saved, brushes }
    }
  } catch { /* ignore */ }
  return DEFAULT_SETTINGS
}
function welcomeNote(): Note {
  const note = createNote('欢迎使用知墨数学', '我的讲义')
  const sheet = note.sheets[0]
  sheet.items = [
    { id: uid(), kind: 'text', x: 60, y: 46, w: 700, h: 60, text: '二次函数 y = x² - 2x - 3 的图象', size: 34, color: '#1c2436' },
    {
      id: uid(), kind: 'graph', x: 90, y: 140, w: 560, h: 480, expr: 'x^2-2x-3', color: '#2464e9',
      xMin: -4, xMax: 6, yMin: -6, yMax: 8, showRoots: true,
    },
    { id: uid(), kind: 'text', x: 710, y: 170, w: 340, h: 220, text: '试一试：\n· 用触控笔在图上批注\n· 双指捏合缩放页面\n· 画一个圆，笔停住 0.5 秒等它修正\n· 点工具栏的函数图标插入新图象', size: 23, color: '#43536e' },
  ]
  return note
}

export default function App() {
  const [settings, setSettings] = useState<Settings>(loadSettings)
  const [note, setNote] = useState<Note | null>(null)
  const [pdf, setPdf] = useState<PdfSource | undefined>()
  const [library, setLibrary] = useState<NoteMeta[] | null>(null)
  const [tool, setTool] = useState<Tool>('ball')
  const [shapeKind, setShapeKind] = useState<ShapeKind>('axes')
  const [selection, setSelection] = useState<string[]>([])
  const [pagesOpen, setPagesOpen] = useState(true)
  const [teaching, setTeaching] = useState(false)
  const [saved, setSaved] = useState('已保存到本地')
  const [busy, setBusy] = useState('')
  const [toast, setToast] = useState('')
  const [panel, setPanel] = useState<'brush' | 'shape' | 'eraser' | 'select' | 'settings' | 'export' | 'insert' | null>(null)
  const [lastPen, setLastPen] = useState<Pen>('ball')
  const [contZoom, setContZoom] = useState(1) // 已应用缩放（决定画布尺寸）
  const [contZoomTarget, setContZoomTarget] = useState(1) // 手势目标缩放（先 transform 预览）
  const [contWidth, setContWidth] = useState(0)
  const [visibleRange, setVisibleRange] = useState<[number, number]>([0, 2])
  const scrollRef = useRef<HTMLDivElement>(null)
  const scrollRaf = useRef(0)
  const pendingScroll = useRef<number | null>(null)
  const [editing, setEditing] = useState<Item | null>(null)
  const [promptState, setPromptState] = useState<{ title: string; value: string; ok: (v: string) => void } | null>(null)
  const [confirmState, setConfirmState] = useState<{ text: string; ok: () => void } | null>(null)
  const [addPageOpen, setAddPageOpen] = useState(false)
  const current = useRef<Note | null>(null)
  const dirty = useRef<Note | null>(null)
  const saving = useRef<Promise<void> | null>(null)
  const saveTimer = useRef(0)
  const toastTimer = useRef(0)
  const past = useRef<{ sheets: Sheet[]; index: number }[]>([])
  const future = useRef<{ sheets: Sheet[]; index: number }[]>([])
  const [, force] = useState(0)
  const importRef = useRef<HTMLInputElement>(null)
  const imageRef = useRef<HTMLInputElement>(null)
  const importFolder = useRef('我的讲义')

  const tell = useCallback((msg: string) => {
    setToast(msg)
    window.clearTimeout(toastTimer.current)
    toastTimer.current = window.setTimeout(() => setToast(''), 3600)
  }, [])
  useEffect(() => { localStorage.setItem('zhimo-settings', JSON.stringify(settings)) }, [settings])

  const flush = useCallback(async (): Promise<void> => {
    window.clearTimeout(saveTimer.current)
    if (saving.current) { await saving.current; if (dirty.current) await flush(); return }
    if (!dirty.current) return
    const next = dirty.current
    saving.current = saveNote(next)
    try {
      await saving.current
      if (dirty.current === next) { dirty.current = null; setSaved('已保存到本地') }
    } catch (e) {
      setSaved('保存失败，点击重试')
      throw e
    } finally { saving.current = null }
    if (dirty.current) await flush()
  }, [])
  const update = useCallback((next: Note) => {
    current.current = next
    dirty.current = next
    setNote(next)
    setSaved('保存中…')
    window.clearTimeout(saveTimer.current)
    // 停笔 1.5 秒后才落盘，避免全量序列化卡在下一笔起笔时。
    saveTimer.current = window.setTimeout(() => {
      flush().catch(() => tell('本地保存失败，请检查磁盘空间后重试'))
    }, 1500)
  }, [flush, tell])

  const openNote = useCallback(async (next: Note, source?: PdfSource) => {
    await flush().catch(() => {})
    const nextPdf = source ?? (next.pdfId ? await openPdf(await getPdf(next.pdfId)) : undefined)
    setPdf((old) => { if (old && old !== nextPdf) old.close(); return nextPdf })
    current.current = next
    setNote(next)
    setLibrary(null)
    setSelection([])
    past.current = []; future.current = []
    setSaved('已保存到本地')
    localStorage.setItem('zhimo-last-note', next.id)
  }, [flush])

  useEffect(() => {
    (async () => {
      try {
        const notes = await listNotes()
        const last = notes.find((n) => !n.trashed && n.id === localStorage.getItem('zhimo-last-note'))
          ?? notes.find((n) => !n.trashed)
        if (last) await openNote(await readNote(last.id))
        else {
          const welcome = welcomeNote()
          await saveNote(welcome)
          await openNote(welcome)
        }
      } catch (e) {
        tell('打开笔记失败：' + (e instanceof Error ? e.message : String(e)))
        const welcome = welcomeNote()
        current.current = welcome; setNote(welcome)
      }
    })()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])
  useEffect(() => {
    let cleanup: (() => void) | undefined
    onCloseRequest(async () => { await flush().catch(() => {}) }).then((fn) => { cleanup = fn })
    return () => cleanup?.()
  }, [flush])

  const page = note?.sheets[note.index]
  const changeSheets = useCallback((sheets: Sheet[], index = current.current?.index ?? 0) => {
    const cur = current.current
    if (!cur) return
    past.current.push({ sheets: cur.sheets, index: cur.index })
    if (past.current.length > 150) past.current.shift()
    future.current = []
    setSelection([])
    update({ ...cur, sheets, index, updated: Date.now() })
    force((v) => v + 1)
  }, [update])
  const commit = useCallback((items: Item[], sheetIndex?: number) => {
    const cur = current.current
    if (!cur) return
    const at = sheetIndex ?? cur.index
    const sheets = cur.sheets.slice()
    sheets[at] = { ...sheets[at], items }
    past.current.push({ sheets: cur.sheets, index: cur.index })
    if (past.current.length > 150) past.current.shift()
    future.current = []
    update({ ...cur, sheets, updated: Date.now() })
    force((v) => v + 1)
  }, [update])
  const undo = useCallback(() => {
    const cur = current.current, prev = past.current.pop()
    if (!cur || !prev) return
    future.current.push({ sheets: cur.sheets, index: cur.index })
    setSelection([])
    update({ ...cur, ...prev, updated: Date.now() })
    force((v) => v + 1)
  }, [update])
  const redo = useCallback(() => {
    const cur = current.current, next = future.current.pop()
    if (!cur || !next) return
    past.current.push({ sheets: cur.sheets, index: cur.index })
    setSelection([])
    update({ ...cur, ...next, updated: Date.now() })
    force((v) => v + 1)
  }, [update])
  const selectionSheet = () => {
    const cur = current.current
    if (!cur || !selection.length) return -1
    return cur.sheets.findIndex((sh) => sh.items.some((i) => selection.includes(i.id)))
  }
  const applyColor = useCallback((color: string) => {
    setSettings((prev) => {
      const key = tool === 'shape' ? 'shape'
        : tool === 'ball' || tool === 'fountain' || tool === 'highlighter' ? tool : lastPen
      return { ...prev, brushes: { ...prev.brushes, [key]: { ...prev.brushes[key], color } } }
    })
  }, [tool, lastPen])
  const chooseTool = useCallback((t: Tool) => {
    setTool(t)
    if (t === 'ball' || t === 'fountain' || t === 'highlighter') setLastPen(t)
  }, [])
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null
      if (target?.matches('input,textarea,select,[contenteditable="true"]')) return
      const mod = e.ctrlKey || e.metaKey
      const key = e.key.toLowerCase()
      if (mod && key === 'z') { e.preventDefault(); if (e.shiftKey) redo(); else undo(); return }
      if (mod && key === 'y') { e.preventDefault(); redo(); return }
      if (mod && key === 's') {
        e.preventDefault()
        flush().then(() => tell('已保存到本地')).catch(() => tell('保存失败，请检查磁盘'))
        return
      }
      if (mod && key === 'd') {
        e.preventDefault()
        const at = selectionSheet()
        if (at >= 0 && current.current) {
          const items = current.current.sheets[at].items
          const copies = items.filter((i) => selection.includes(i.id)).map((i) => cloneItem(i))
          commit([...items, ...copies], at)
          setSelection(copies.map((i) => i.id))
        }
        return
      }
      if (mod && key === 'a') {
        e.preventDefault()
        if (page) setSelection(page.items.map((i) => i.id))
        return
      }
      if (mod || e.altKey) return
      if (e.key === 'Escape') { setPanel(null); setSelection([]); return }
      if ((e.key === 'Delete' || e.key === 'Backspace') && selection.length) {
        const at = selectionSheet()
        if (at >= 0 && current.current) {
          commit(current.current.sheets[at].items.filter((i) => !selection.includes(i.id)), at)
          setSelection([])
        }
        return
      }
      const quick = QUICK_COLORS.find((q) => q.key === e.key)
      if (quick) { applyColor(quick.color); return }
      const toolKeys: Record<string, Tool> = {
        b: 'ball', f: 'fountain', h: 'highlighter', e: 'eraser',
        v: 'select', g: 'hand', l: 'laser', s: 'shape',
      }
      if (toolKeys[key]) { chooseTool(toolKeys[key]); setPanel(null); return }
      if (e.key === '[' || e.key === ']') {
        const dir = e.key === ']' ? 1 : -1
        setSettings((prev) => {
          const k = tool === 'shape' ? 'shape'
            : tool === 'ball' || tool === 'fountain' || tool === 'highlighter' ? tool : lastPen
          const step = k === 'highlighter' ? 1 : 0.2
          return {
            ...prev,
            brushes: {
              ...prev.brushes,
              [k]: { ...prev.brushes[k], width: clampWidth(k, prev.brushes[k].width + dir * step) },
            },
          }
        })
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [undo, redo, selection, page, commit, flush, tell, applyColor, chooseTool, tool, lastPen])

  async function importPdf(file: File, folder: string) {
    setBusy('正在导入讲义…')
    try {
      const data = new Uint8Array(await file.arrayBuffer())
      const source = await openPdf(data)
      const next = createNote(file.name.replace(/\.pdf$/i, ''), folder)
      next.sheets = []
      for (let i = 0; i < source.count; i++) {
        const { w, h } = await source.size(i)
        next.sheets.push({ id: uid(), w, h, paper: 'plain', pdfIndex: i, items: [] })
      }
      next.pdfId = next.id
      await putPdf(next.id, data)
      await saveNote(next)
      await openNote(next, source)
      tell('已导入 ' + source.count + ' 页讲义')
    } catch (e) {
      tell(e instanceof Error ? e.message : String(e))
    } finally { setBusy('') }
  }
  async function showLibrary() {
    await flush().catch(() => {})
    setLibrary(await listNotes())
  }
  async function modifyMeta(meta: NoteMeta, changes: Partial<Note>) {
    const full = current.current?.id === meta.id ? current.current : await readNote(meta.id)
    const updated = { ...full, ...changes, updated: Date.now() }
    await saveNote(updated)
    if (current.current?.id === meta.id) { current.current = updated; setNote(updated) }
    setLibrary(await listNotes())
  }
  async function doExport(kind: 'pdf' | 'png') {
    if (!note || !page) return
    setPanel(null)
    setBusy(kind === 'pdf' ? '正在生成 PDF…' : '正在生成图片…')
    try {
      await flush()
      const bytes = kind === 'pdf'
        ? await exportPdf(note, pdf, note.pdfId ? await getPdf(note.pdfId) : undefined,
            (done, total) => setBusy(`正在生成 PDF ${done} / ${total}`), settings.author)
        : await exportPng(page, pdf, settings.author)
      const name = kind === 'pdf' ? note.title + '.pdf' : `${note.title} - 第${note.index + 1}页.png`
      if (await exportFile(name, bytes)) tell('已导出到本地')
    } catch (e) {
      tell('导出失败：' + (e instanceof Error ? e.message : String(e)))
    } finally { setBusy('') }
  }
  function insertGraph() {
    if (!page) return
    const g: Graph = {
      id: uid(), kind: 'graph', x: page.w / 2 - 260, y: page.h / 2 - 230, w: 520, h: 460,
      expr: 'x^2-2x-3', color: '#2464e9', xMin: -5, xMax: 5, yMin: -5, yMax: 5, showRoots: true,
    }
    commit([...page.items, g])
    setEditing(g)
  }
  function insertText() {
    if (!page) return
    const t: TextBox = {
      id: uid(), kind: 'text', x: page.w / 2 - 200, y: page.h / 2 - 40, w: 400, h: 90,
      text: '输入文字', size: 28, color: '#1c2436',
    }
    commit([...page.items, t])
    setEditing(t)
  }
  function insertImage(file: File) {
    if (!page) return
    const reader = new FileReader()
    reader.onload = () => {
      const src = String(reader.result)
      const img = new Image()
      img.onload = () => {
        const maxW = page.w * 0.55, maxH = page.h * 0.55
        const scale = Math.min(1, maxW / img.naturalWidth, maxH / img.naturalHeight)
        const w = img.naturalWidth * scale, h = img.naturalHeight * scale
        commit([...page.items, {
          id: uid(), kind: 'image', x: (page.w - w) / 2, y: (page.h - h) / 2, w, h, src,
        }])
      }
      img.src = src
    }
    reader.readAsDataURL(file)
  }
  // 截图去向：复制到剪贴板 / 插入到新页（当前页后，居中并跳过去）/ 插入到本页
  async function handleScreenshot(action: 'copy' | 'newPage' | 'thisPage', rect: Rect, sheetIndex: number) {
    const cur = current.current
    const sheet = cur?.sheets[sheetIndex]
    if (!cur || !sheet) return
    try {
      const canvas = await captureRegion(sheet, pdf, rect, settings.author)
      if (action === 'copy') {
        const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/png'))
        if (!blob) throw new Error('截图生成失败')
        await navigator.clipboard.write([new ClipboardItem({ 'image/png': blob })])
        tell('截图已复制，可粘贴到微信 / Word')
        return
      }
      const src = canvas.toDataURL('image/png')
      if (action === 'thisPage') {
        const item: Item = {
          id: uid(), kind: 'image', src,
          x: Math.max(0, Math.min(rect.x + 18, sheet.w - rect.w)),
          y: Math.max(0, Math.min(rect.y + 18, sheet.h - rect.h)),
          w: rect.w, h: rect.h,
        }
        commit([...sheet.items, item], sheetIndex)
        chooseTool('select'); setSelection([item.id])
        tell('截图已插入本页，可拖动缩放')
      } else {
        const fit = Math.min((sheet.w * 0.92) / rect.w, (sheet.h * 0.92) / rect.h)
        const w = rect.w * fit, h = rect.h * fit
        const item: Item = {
          id: uid(), kind: 'image', src,
          x: (sheet.w - w) / 2, y: (sheet.h - h) / 2, w, h,
        }
        const sheets = cur.sheets.slice()
        sheets.splice(sheetIndex + 1, 0, {
          id: uid(), w: sheet.w, h: sheet.h, paper: 'grid', items: [item],
        })
        if (settings.displayMode === 'continuous') pendingScroll.current = sheetIndex + 1
        changeSheets(sheets, sheetIndex + 1)
        chooseTool('select'); setSelection([item.id])
        tell('截图已插入新页，可继续批注')
      }
    } catch (e) {
      tell(action === 'copy'
        ? '复制失败：浏览器不支持或未授权，可改用「插入到新页」'
        : '截图失败：' + (e instanceof Error ? e.message : String(e)))
    }
  }
  function saveEdited(item: Item) {
    const cur = current.current
    if (!cur) return
    const at = cur.sheets.findIndex((sh) => sh.items.some((i) => i.id === item.id))
    if (at >= 0) commit(cur.sheets[at].items.map((i) => (i.id === item.id ? item : i)), at)
    setEditing(null)
  }
  const jump = (index: number) => {
    if (!note || index < 0 || index >= note.sheets.length) return
    setSelection([])
    if (settings.displayMode === 'continuous') pendingScroll.current = index
    update({ ...note, index })
  }
  // ---- 无缝连续模式：虚拟化滚动，只挂载可见及相邻页的完整画板 ----
  const contBaseW = Math.max(320, Math.min(contWidth - 64, 1500))
  const slotW = contBaseW * contZoom
  const slotH = (sheet: Sheet) => (slotW * sheet.h) / sheet.w
  const slotOffset = (index: number) => {
    if (!note) return 0
    let y = 18
    for (let i = 0; i < index; i++) y += slotH(note.sheets[i]) + 18
    return y
  }
  const syncVisible = useCallback(() => {
    const el = scrollRef.current
    const cur = current.current
    if (!el || !cur) return
    const top = el.scrollTop, bottom = top + el.clientHeight
    const baseW = Math.max(320, Math.min(el.clientWidth - 64, 1500)) * contZoom
    let y = 18, first = -1, last = 0, centerPage = cur.index
    for (let i = 0; i < cur.sheets.length; i++) {
      const h = (baseW * cur.sheets[i].h) / cur.sheets[i].w
      if (first < 0 && y + h >= top) first = i
      if (y <= bottom) last = i
      if (y <= top + Math.min(240, el.clientHeight * 0.4)) centerPage = i
      y += h + 18
    }
    if (first < 0) first = last
    // 完整画板数量设上限（可见±1 且最多 5 页），远处页只占位
    let lo = Math.max(0, first - 1), hi = Math.min(cur.sheets.length - 1, last + 1)
    while (hi - lo + 1 > 5) { if (lo < centerPage) lo++; else hi-- }
    setVisibleRange((prev) => (prev[0] === lo && prev[1] === hi ? prev : [lo, hi]))
    if (centerPage !== cur.index && pendingScroll.current === null) {
      const next = { ...cur, index: centerPage }
      current.current = next
      setNote(next)
    }
  }, [contZoom])
  // 缩放手势先用 transform 预览，停稳 160ms 后才改页面尺寸重绘，避免每帧重建画布；
  // 应用新缩放时锚定视口中心所在页及其页内比例，当前页不跳走。
  useEffect(() => {
    if (Math.abs(contZoomTarget - contZoom) < 0.001) return
    const timer = window.setTimeout(() => {
      const el = scrollRef.current
      const cur = current.current
      let anchor: { index: number; frac: number } | null = null
      if (el && cur) {
        const baseW = Math.max(320, Math.min(el.clientWidth - 64, 1500)) * contZoom
        const centerY = el.scrollTop + el.clientHeight / 2
        let y = 18
        for (let i = 0; i < cur.sheets.length; i++) {
          const h = (baseW * cur.sheets[i].h) / cur.sheets[i].w
          if (centerY <= y + h || i === cur.sheets.length - 1) {
            anchor = { index: i, frac: Math.max(0, Math.min(1, (centerY - y) / h)) }
            break
          }
          y += h + 18
        }
      }
      setContZoom(contZoomTarget)
      if (el && cur && anchor) {
        const { index, frac } = anchor
        requestAnimationFrame(() => {
          const baseW = Math.max(320, Math.min(el.clientWidth - 64, 1500)) * contZoomTarget
          let y = 18
          for (let i = 0; i < index; i++) y += (baseW * cur.sheets[i].h) / cur.sheets[i].w + 18
          const h = (baseW * cur.sheets[index].h) / cur.sheets[index].w
          el.scrollTop = y + frac * h - el.clientHeight / 2
        })
      }
    }, 160)
    return () => window.clearTimeout(timer)
  }, [contZoomTarget, contZoom])
  // 无缝模式适合宽度/适合整页（与单页模式按钮一致）：页面贴合可视区、留边距
  const contFitWidth = () => {
    if (!contWidth) return
    setContZoomTarget(Math.min(2.5, Math.max(0.4, (contWidth - 64) / contBaseW)))
  }
  const contFitPage = () => {
    const el = scrollRef.current
    const sheet = current.current?.sheets[current.current.index]
    if (!el || !sheet || !contWidth) return
    const zWidth = (contWidth - 64) / contBaseW
    const zHeight = ((el.clientHeight - 36) * sheet.w) / (contBaseW * sheet.h)
    setContZoomTarget(Math.min(2.5, Math.max(0.4, Math.min(zWidth, zHeight))))
  }
  useEffect(() => {
    if (settings.displayMode !== 'continuous') return
    const el = scrollRef.current
    if (!el) return
    pendingScroll.current = current.current?.index ?? 0
    const measure = () => setContWidth(el.clientWidth)
    measure()
    const obs = new ResizeObserver(measure)
    obs.observe(el)
    return () => obs.disconnect()
  }, [settings.displayMode, note?.id])
  useEffect(() => {
    if (settings.displayMode !== 'continuous' || !contWidth) return
    if (pendingScroll.current !== null && scrollRef.current) {
      const target = pendingScroll.current
      pendingScroll.current = null
      scrollRef.current.scrollTop = slotOffset(target)
    }
    syncVisible()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [settings.displayMode, contWidth, contZoom, note?.index, note?.sheets.length])
  const panelFor = (t: Tool) =>
    t === 'ball' || t === 'fountain' || t === 'highlighter' ? 'brush' as const
    : t === 'shape' ? 'shape' as const
    : t === 'eraser' ? 'eraser' as const
    : t === 'select' ? 'select' as const : null
  const toolButton = (t: Tool, title: string, icon: ReactNode) => (
    <button
      key={t} title={title} aria-label={title}
      className={'tool' + (tool === t ? ' active' : '')}
      onClick={() => {
        if (tool === t) {
          const target = panelFor(t)
          if (target) setPanel(panel === target ? null : target)
        } else {
          chooseTool(t)
          setPanel(null)
        }
      }}
    >{icon}</button>
  )
  const activeBrush: Style | null =
    tool === 'ball' || tool === 'fountain' || tool === 'highlighter' ? settings.brushes[tool]
    : tool === 'shape' ? settings.brushes.shape : null

  if (!note || !page) return <div className="loading">正在打开知墨数学…</div>
  const toolbarEl = (
    <div className="toolbar">
      <button className="tool tool-end" title="撤销 Ctrl+Z" aria-label="撤销"
        disabled={!past.current.length} onClick={undo}><Undo2 size={21} /></button>
      {!pagesOpen && !teaching && (
        <button className="tool" title="打开页面栏" onClick={() => setPagesOpen(true)}>
          <PanelLeftOpen size={20} />
        </button>
      )}
      {toolButton('hand', '平移 G', <Hand size={20} />)}
      {toolButton('ball', '圆珠笔 B（再点一下调笔刷）', <PenIcon size={20} />)}
      {toolButton('fountain', '钢笔 F（再点一下调笔刷）', <PenTool size={20} />)}
      {toolButton('highlighter', '荧光笔 H（再点一下调笔刷）', <Highlighter size={20} />)}
      {toolButton('eraser', '橡皮擦 E（再点一下设置）', <Eraser size={20} />)}
      {toolButton('select', '套索选择 V（再点一下切换模式）', <Lasso size={20} />)}
      {toolButton('shape', '数学图形 S（再点一下选图形）', <Shapes size={20} />)}
      <button
        className={'tool' + (panel === 'insert' || tool === 'screenshot' ? ' active' : '')}
        title="插入（函数图 / 文字 / 图片 / 截图）" aria-label="插入"
        onClick={() => setPanel(panel === 'insert' ? null : 'insert')}
      ><SquarePlus size={20} /></button>
      {toolButton('tape', '遮挡胶带（点击显隐）', <SquareDashed size={20} />)}
      {toolButton('laser', '激光笔 L', <Zap size={20} />)}
      <span className="divide" />
      <span className="quick-colors">
        {QUICK_COLORS.map((q) => (
          <button
            key={q.color} title={`${q.name} ${q.key}`} aria-label={q.name}
            className={'quick-color' + (activeBrush?.color === q.color ? ' active' : '')}
            style={{ background: q.color }}
            onClick={() => applyColor(q.color)}
          />
        ))}
      </span>
      <span className="divide" />
      <div className="page-controls">
        <button title="上一页" disabled={note.index === 0} onClick={() => jump(note.index - 1)}><ChevronLeft size={18} /></button>
        <span>{note.index + 1} / {note.sheets.length}</span>
        <button title="下一页" disabled={note.index === note.sheets.length - 1} onClick={() => jump(note.index + 1)}><ChevronRight size={18} /></button>
        <button title="添加页面" onClick={() => setAddPageOpen(true)}><Plus size={18} /></button>
      </div>
      <button
        className={'tool' + (panel === 'settings' ? ' active' : '')}
        title="设置" aria-label="设置"
        onClick={() => setPanel(panel === 'settings' ? null : 'settings')}
      ><Settings2 size={20} /></button>
      <button
        className={'tool teach-tool' + (teaching ? ' active' : '')}
        title={teaching ? '退出授课' : '开始授课'} aria-label={teaching ? '退出授课' : '开始授课'}
        onClick={async () => {
          setPanel(null)
          setTeaching(!teaching)
          await toggleFullscreen().catch(() => {})
        }}
      ><Presentation size={20} /><span>{teaching ? '退出授课' : '开始授课'}</span></button>
      <span className="toolbar-spacer" />
      <button className="tool tool-end" title="重做 Ctrl+Y" aria-label="重做"
        disabled={!future.current.length} onClick={redo}><Redo2 size={21} /></button>
    </div>
  )
  const boardProps = {
    pdf, tool, brushes: settings.brushes, shapeKind, shapeFill: settings.shapeFill,
    eraserMode: settings.eraserMode, eraserSize: settings.eraserSize,
    selectionMode: settings.selectionMode, perfectShapes: settings.perfectShapes,
    selection, select: setSelection, commit,
    editItem: (item: Item) => setEditing(item),
    author: settings.author, snap: settings.snap,
    onCanvasDown: () => setPanel(null),
    onScreenshot: (action: 'copy' | 'newPage' | 'thisPage', rect: Rect, sheetIndex: number) =>
      void handleScreenshot(action, rect, sheetIndex),
  }
  return (
    <main className={'app dock-' + settings.dock + (teaching ? ' teaching' : '')}>
      <input ref={importRef} hidden type="file" accept=".pdf" onChange={(e) => {
        const f = e.target.files?.[0]; if (f) void importPdf(f, importFolder.current); e.target.value = ''
      }} />
      <input ref={imageRef} hidden type="file" accept="image/png,image/jpeg,image/webp,image/bmp" onChange={(e) => {
        const f = e.target.files?.[0]; if (f) insertImage(f); e.target.value = ''
      }} />
      {!teaching && (
        <header className="topbar">
          <button className="brand" onClick={showLibrary}><BookOpen size={20} /><span>笔记库</span></button>
          <span className="divide" />
          <button className="note-name" title="重命名" onClick={() => setPromptState({
            title: '笔记名称', value: note.title,
            ok: (v) => v.trim() && update({ ...note, title: v.trim(), updated: Date.now() }),
          })}>{note.title}<ChevronDown size={16} /></button>
          <button className={'star' + (note.favorite ? ' on' : '')} title="收藏"
            onClick={() => update({ ...note, favorite: !note.favorite, updated: Date.now() })}>
            <Star size={18} fill={note.favorite ? 'currentColor' : 'none'} />
          </button>
          <button className="save-state" title={saved} onClick={() => flush().catch(() => tell('保存失败，请检查磁盘'))}>
            {saved}
          </button>
          <div className="top-actions">
            <button className="action" onClick={() => { importFolder.current = note.folder; importRef.current?.click() }}>
              <FileUp size={18} />导入 PDF
            </button>
            <button className="action" onClick={() => setPanel(panel === 'export' ? null : 'export')}>
              <Download size={18} />导出<ChevronDown size={14} />
            </button>
          </div>
        </header>
      )}
      <div className="workspace">
        {pagesOpen && !teaching && (
          <PagesPanel
            note={note} pdf={pdf}
            onJump={jump}
            onHide={() => setPagesOpen(false)}
            onAdd={() => setAddPageOpen(true)}
            onToggleMark={(i) => {
              const sheets = note.sheets.slice()
              sheets[i] = { ...sheets[i], marked: !sheets[i].marked }
              changeSheets(sheets)
            }}
            onDuplicate={(i) => {
              const copy: Sheet = JSON.parse(JSON.stringify(note.sheets[i]))
              copy.id = uid()
              copy.items = copy.items.map((it) => ({ ...it, id: uid() }))
              const sheets = note.sheets.slice(); sheets.splice(i + 1, 0, copy)
              changeSheets(sheets, i + 1)
            }}
            onDelete={(i) => {
              if (note.sheets.length <= 1) { tell('至少保留一页'); return }
              setConfirmState({
                text: `删除第 ${i + 1} 页？此操作可通过撤销恢复。`,
                ok: () => {
                  const sheets = note.sheets.filter((_, j) => j !== i)
                  changeSheets(sheets, Math.min(note.index, sheets.length - 1))
                },
              })
            }}
          />
        )}
        <div className="desk">
          {settings.displayMode === 'continuous' ? (
            <>
              <div
                className="continuous-scroll" ref={scrollRef}
                onScroll={() => {
                  if (scrollRaf.current) return
                  scrollRaf.current = requestAnimationFrame(() => {
                    scrollRaf.current = 0
                    syncVisible()
                  })
                }}
              >
                <div
                  className="continuous-inner"
                  style={{
                    width: Math.max(slotW + 36, contWidth),
                    transform: contZoomTarget !== contZoom
                      ? `scale(${contZoomTarget / contZoom})` : undefined,
                    transformOrigin: '50% 0',
                  }}
                >
                  {note.sheets.map((sheet, i) => {
                    const h = slotH(sheet)
                    const mounted = i >= visibleRange[0] && i <= visibleRange[1]
                    return (
                      <div key={sheet.id} className="flow-slot" style={{ width: slotW, height: h }}>
                        {mounted && contWidth > 0 ? (
                          <Board
                            {...boardProps}
                            sheet={sheet} sheetIndex={i}
                            flow={{ width: slotW, height: h }}
                            onActivate={() => {
                              const cur = current.current
                              if (cur && cur.index !== i) {
                                const next = { ...cur, index: i }
                                current.current = next
                                setNote(next)
                              }
                            }}
                            onPinchZoom={(f) => setContZoomTarget((z) => Math.min(2.5, Math.max(0.4, z * f)))}
                            onPanScroll={(dx, dy) => scrollRef.current?.scrollBy(-dx, -dy)}
                          />
                        ) : (
                          <div className="flow-placeholder">
                            <span>第 {i + 1} 页</span>
                          </div>
                        )}
                      </div>
                    )
                  })}
                </div>
              </div>
              <div className="toolbar-wrap">{toolbarEl}</div>
              <div className="zoom-controls cont-zoom">
                <button title="缩小" onClick={() => setContZoomTarget((z) => Math.max(0.4, z / 1.2))}><Minus size={17} /></button>
                <button title="适合宽度" className="ratio" onClick={contFitWidth}>{Math.round(contZoomTarget * 100)}%</button>
                <button title="放大" onClick={() => setContZoomTarget((z) => Math.min(2.5, z * 1.2))}><Plus size={17} /></button>
                <button title="适合宽度" onClick={contFitWidth}><MoveHorizontal size={17} /></button>
                <button title="适合整页" onClick={contFitPage}><Scan size={17} /></button>
              </div>
            </>
          ) : (
            <Board
              key={note.id + page.id}
              {...boardProps}
              sheet={page} sheetIndex={note.index}
              toolbar={toolbarEl}
            />
          )}
        </div>
      </div>

      {panel && (
        <div className={'popover pop-' + panel} onPointerDown={(e) => e.stopPropagation()}>
          <button className="panel-close" onClick={() => setPanel(null)}><X size={18} /></button>
          {panel === 'brush' && activeBrush && (
            <BrushPanel
              title={tool === 'shape' ? '图形笔刷' : PEN_NAMES[tool as Pen]}
              brush={activeBrush}
              range={widthRange(tool === 'shape' ? 'shape' : (tool as Pen))}
              onChange={(brush) => setSettings({
                ...settings,
                brushes: {
                  ...settings.brushes,
                  [tool === 'shape' ? 'shape' : (tool as Pen)]: {
                    ...brush,
                    width: clampWidth(tool === 'shape' ? 'shape' : (tool as Pen), brush.width),
                  },
                },
              })}
              extra={tool === 'shape' ? (
                <label className="row-check">
                  <input type="checkbox" checked={settings.shapeFill}
                    onChange={(e) => setSettings({ ...settings, shapeFill: e.target.checked })} />
                  图形填充浅色
                </label>
              ) : undefined}
            />
          )}
          {panel === 'shape' && (
            <div>
              <h3>数学图形</h3>
              <div className="shape-grid">
                {SHAPES.map((sh) => (
                  <button key={sh.kind} className={shapeKind === sh.kind ? 'active' : ''}
                    onClick={() => { setShapeKind(sh.kind); chooseTool('shape'); setPanel(null) }}>
                    <ShapeIcon kind={sh.kind} />
                    <span>{sh.name}</span>
                  </button>
                ))}
              </div>
              <div className="shape-switches">
                <label className="switch-row">
                  <span>填充</span>
                  <button
                    role="switch" aria-checked={settings.shapeFill}
                    className={'switch' + (settings.shapeFill ? ' on' : '')}
                    onClick={() => setSettings({ ...settings, shapeFill: !settings.shapeFill })}
                  ><i /></button>
                </label>
                <label className="switch-row">
                  <span>吸附</span>
                  <button
                    role="switch" aria-checked={settings.snap}
                    className={'switch' + (settings.snap ? ' on' : '')}
                    onClick={() => setSettings({ ...settings, snap: !settings.snap })}
                  ><i /></button>
                </label>
              </div>
              <p className="hint">在页面上拖拽绘制；吸附开启时自动对齐角度/正方形，按住 Shift 可临时切换。</p>
              <button className="wide-btn" onClick={() => setPanel('brush')}>图形笔刷（颜色 / 粗细 / 线型）</button>
            </div>
          )}
          {panel === 'insert' && (
            <div>
              <h3>插入</h3>
              <div className="insert-grid">
                <button onClick={() => { setPanel(null); insertGraph() }}>
                  <ChartSpline size={26} /><span>函数图</span>
                </button>
                <button onClick={() => { setPanel(null); insertText() }}>
                  <Type size={26} /><span>文字</span>
                </button>
                <button onClick={() => { setPanel(null); imageRef.current?.click() }}>
                  <ImageIcon size={26} /><span>图片</span>
                </button>
                <button onClick={() => { setPanel(null); chooseTool('screenshot'); tell('拖拽框选要截图的区域，Esc 取消') }}>
                  <Crop size={26} /><span>截图</span>
                </button>
              </div>
            </div>
          )}
          {panel === 'eraser' && (
            <div>
              <h3>橡皮擦</h3>
              <div className="seg">
                <button className={settings.eraserMode === 'stroke' ? 'active' : ''}
                  onClick={() => setSettings({ ...settings, eraserMode: 'stroke' })}>整笔擦</button>
                <button className={settings.eraserMode === 'part' ? 'active' : ''}
                  onClick={() => setSettings({ ...settings, eraserMode: 'part' })}>局部擦</button>
              </div>
              <label className="slider-row">大小 {settings.eraserSize}
                <input type="range" min={8} max={80} value={settings.eraserSize}
                  onChange={(e) => setSettings({ ...settings, eraserSize: Number(e.target.value) })} />
              </label>
            </div>
          )}
          {panel === 'select' && (
            <div>
              <h3>套索选择</h3>
              <div className="seg">
                <button className={settings.selectionMode === 'free' ? 'active' : ''}
                  onClick={() => setSettings({ ...settings, selectionMode: 'free' })}>自由圈选</button>
                <button className={settings.selectionMode === 'rect' ? 'active' : ''}
                  onClick={() => setSettings({ ...settings, selectionMode: 'rect' })}>矩形框选</button>
              </div>
              <p className="hint">圈选后可拖动、拉右下角缩放、拖顶部手柄旋转、改色、复制、删除；双击文本或函数图可编辑。</p>
            </div>
          )}
          {panel === 'settings' && (
            <div className="settings-panel">
              <h3>设置</h3>
              <div className="field-label">显示模式</div>
              <div className="seg">
                <button className={settings.displayMode === 'single' ? 'active' : ''}
                  onClick={() => setSettings({ ...settings, displayMode: 'single' })}>单页</button>
                <button className={settings.displayMode === 'continuous' ? 'active' : ''}
                  onClick={() => {
                    pendingScroll.current = note.index
                    setSettings({ ...settings, displayMode: 'continuous' })
                  }}>无缝连续</button>
              </div>
              <div className="field-label">作者（显示在页面签名与导出 PDF）</div>
              <input
                className="expr-input" value={settings.author} maxLength={24}
                onChange={(e) => setSettings({ ...settings, author: e.target.value })}
                placeholder="如：高洪吉"
              />
              <label className="row-check">
                <input type="checkbox" checked={settings.perfectShapes}
                  onChange={(e) => setSettings({ ...settings, perfectShapes: e.target.checked })} />
                手写修正（画完笔不离屏停住 0.5 秒，自动修正为标准图形：抛物线、正弦/余弦、三角形等；直接抬笔不识别，写字不受影响）
              </label>
              <label className="row-check">
                <input type="checkbox" checked={settings.snap}
                  onChange={(e) => setSettings({ ...settings, snap: e.target.checked })} />
                图形吸附（角度 / 正方形 / 旋转 15°）
              </label>
              <label className="row-check">
                <input type="checkbox" checked={settings.shapeFill}
                  onChange={(e) => setSettings({ ...settings, shapeFill: e.target.checked })} />
                图形默认填充浅色
              </label>
              <div className="field-label">工具栏位置</div>
              <div className="seg">
                {(['bottom', 'left', 'right'] as const).map((dock) => (
                  <button key={dock} className={settings.dock === dock ? 'active' : ''}
                    onClick={() => setSettings({ ...settings, dock })}>
                    {dock === 'bottom' ? '底部' : dock === 'left' ? '左侧' : '右侧'}
                  </button>
                ))}
              </div>
              <div className="field-label">橡皮模式</div>
              <div className="seg">
                <button className={settings.eraserMode === 'stroke' ? 'active' : ''}
                  onClick={() => setSettings({ ...settings, eraserMode: 'stroke' })}>整笔擦</button>
                <button className={settings.eraserMode === 'part' ? 'active' : ''}
                  onClick={() => setSettings({ ...settings, eraserMode: 'part' })}>局部擦</button>
              </div>
              <div className="field-label">快捷键</div>
              <table className="shortcut-table">
                <tbody>
                  {SHORTCUTS.map(([keys, desc]) => (
                    <tr key={keys}><td><kbd>{keys}</kbd></td><td>{desc}</td></tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          {panel === 'export' && (
            <div>
              <h3>导出</h3>
              <button className="wide-btn" onClick={() => doExport('pdf')}>导出整本 PDF（批注叠加）</button>
              <button className="wide-btn" onClick={() => doExport('png')}>导出当前页 PNG</button>
            </div>
          )}
        </div>
      )}

      {addPageOpen && (
        <AddPageModal
          onClose={() => setAddPageOpen(false)}
          onAdd={(paper, landscape) => {
            const sheets = note.sheets.slice()
            sheets.splice(note.index + 1, 0, blankSheet(paper, landscape))
            changeSheets(sheets, note.index + 1)
            setAddPageOpen(false)
          }}
        />
      )}
      {editing?.kind === 'graph' && (
        <GraphEditor graph={editing} onClose={() => setEditing(null)} onSave={saveEdited} />
      )}
      {editing?.kind === 'text' && (
        <TextEditor box={editing} onClose={() => setEditing(null)} onSave={saveEdited} />
      )}
      {promptState && (
        <PromptModal {...promptState} onClose={() => setPromptState(null)} />
      )}
      {confirmState && (
        <div className="panel-backdrop" onClick={() => setConfirmState(null)}>
          <div className="panel small" onClick={(e) => e.stopPropagation()}>
            <p>{confirmState.text}</p>
            <div className="modal-actions">
              <button onClick={() => setConfirmState(null)}>取消</button>
              <button className="danger" onClick={() => { confirmState.ok(); setConfirmState(null) }}>确定</button>
            </div>
          </div>
        </div>
      )}
      {library && (
        <Library
          notes={library} currentId={note.id}
          onClose={() => setLibrary(null)}
          onOpen={async (meta) => openNote(await readNote(meta.id))}
          onNew={(folder) => {
            const next = createNote('未命名笔记', folder)
            void saveNote(next).then(() => openNote(next))
          }}
          onImport={(folder) => { importFolder.current = folder; importRef.current?.click() }}
          onModify={modifyMeta}
          onDeleteForever={(meta) => setConfirmState({
            text: `永久删除「${meta.title}」？无法恢复。`,
            ok: async () => { await deleteNote(meta.id); setLibrary(await listNotes()) },
          })}
          askName={(title, value, ok) => setPromptState({ title, value, ok })}
        />
      )}
      {busy && <div className="busy">{busy}</div>}
      {toast && <div className="toast">{toast}</div>}
    </main>
  )
}

function BrushPanel({ title, brush, range, onChange, extra }: {
  title: string; brush: Style
  range: { min: number; max: number; step: number }
  onChange: (b: Style) => void; extra?: ReactNode
}) {
  return (
    <div>
      <h3>{title}</h3>
      <div className="swatches">
        {COLORS.map((color) => (
          <button key={color} style={{ background: color }} title={color}
            className={brush.color === color ? 'active' : ''}
            onClick={() => onChange({ ...brush, color })} />
        ))}
        <input type="color" value={brush.color} title="自定义颜色"
          onChange={(e) => onChange({ ...brush, color: e.target.value })} />
      </div>
      <label className="slider-row">粗细 {brush.width.toFixed(1)} pt
        <input type="range" min={range.min} max={range.max} step={range.step} value={brush.width}
          onChange={(e) => onChange({ ...brush, width: Number(e.target.value) })} />
      </label>
      <div className="range-hint">{range.min} ~ {range.max} pt（[ 与 ] 也可调）</div>
      <label className="slider-row">透明度 {Math.round(brush.opacity * 100)}%
        <input type="range" min={0.1} max={1} step={0.02} value={brush.opacity}
          onChange={(e) => onChange({ ...brush, opacity: Number(e.target.value) })} />
      </label>
      <div className="field-label">线型</div>
      <div className="seg">
        {([['solid', '实线'], ['dash', '虚线'], ['dot', '点线']] as const).map(([dash, name]) => (
          <button key={dash} className={brush.dash === dash ? 'active' : ''}
            onClick={() => onChange({ ...brush, dash })}>{name}</button>
        ))}
      </div>
      {extra}
    </div>
  )
}

// 数学图形面板图标：内联 SVG 简洁线条（参考用户提供的面板图）
function ShapeIcon({ kind }: { kind: ShapeKind }) {
  const paths: Partial<Record<ShapeKind, ReactNode>> = {
    line: <path d="M6 30 L42 8" />,
    arrow: <path d="M6 30 L40 10 M30 8 L41 9 L39 20" />,
    point: <circle cx="24" cy="18" r="5" fill="currentColor" stroke="none" />,
    axes: <path d="M24 4 V32 M6 18 H42 M24 4 l-3 6 M24 4 l3 6 M42 18 l-6 -3 M42 18 l-6 3" />,
    grid: <path d="M8 6 H40 M8 14 H40 M8 22 H40 M8 30 H40 M14 4 V32 M24 4 V32 M34 4 V32" />,
    triangle: <path d="M24 6 L42 31 H6 Z" />,
    rightTriangle: <path d="M12 6 V31 H40 Z M12 24 h7 v7" />,
    rect: <rect x="9" y="8" width="30" height="21" />,
    diamond: <path d="M24 5 L41 18 L24 32 L7 18 Z" />,
    ellipse: <ellipse cx="24" cy="18" rx="17" ry="12" />,
    pentagon: <path d="M24 5 L40 16 L34 32 H14 L8 16 Z" />,
    hexagon: <path d="M15 7 H33 L42 18 L33 30 H15 L6 18 Z" />,
    cube: (<>
      <path d="M8 13 H32 V30 H8 Z M8 13 L16 7 H40 V24 L32 30 M32 13 L40 7" />
      <path d="M16 7 V24 H40 M8 30 L16 24" strokeDasharray="3 2.5" />
    </>),
    cylinder: (<>
      <path d="M11 9 a13 4.5 0 1 0 26 0 a13 4.5 0 1 0 -26 0 M11 9 V28 a13 4.5 0 0 0 26 0 V9" />
      <path d="M11 28 a13 4.5 0 0 1 26 0" strokeDasharray="3 2.5" />
    </>),
    cone: (<>
      <path d="M24 5 L38 28 a14 4.5 0 0 1 -28 0 Z" />
      <path d="M10 28 a14 4.5 0 0 1 28 0" strokeDasharray="3 2.5" />
    </>),
    sphere: (<>
      <path d="M24 5 a13 13 0 1 0 .001 0 M11 18 a13 4 0 0 0 26 0" />
      <path d="M11 18 a13 4 0 0 1 26 0" strokeDasharray="3 2.5" />
    </>),
    pyramid: (<>
      <path d="M24 5 L8 30 H41 Z M8 30 L24 25" />
      <path d="M24 25 L41 30 M24 5 L24 25" strokeDasharray="3 2.5" />
    </>),
    numberLine: <path d="M5 18 H43 M43 18 l-6 -3 M43 18 l-6 3 M14 13 V23 M24 13 V23 M34 13 V23" />,
    angle: <path d="M10 31 L38 31 L16 8 M10 31 a13 13 0 0 1 9 -9" />,
    arc: <path d="M8 29 A18 18 0 0 1 40 29" />,
    sine: <path d="M5 18 Q14 2 24 18 T43 18" />,
    cosine: <path d="M5 8 Q14 34 24 18 T43 8" />,
    parabola: <path d="M8 6 Q24 38 40 6" />,
    bezier: <path d="M6 30 C18 2 30 34 42 8" />,
    circleArc: <path d="M8 29 A18 18 0 0 1 40 29" />,
  }
  return (
    <svg viewBox="0 0 48 36" width="44" height="33" fill="none" stroke="currentColor"
      strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
      {paths[kind]}
    </svg>
  )
}

function PagesPanel({ note, pdf, onJump, onHide, onAdd, onToggleMark, onDuplicate, onDelete }: {
  note: Note; pdf?: PdfSource
  onJump: (i: number) => void; onHide: () => void; onAdd: () => void
  onToggleMark: (i: number) => void; onDuplicate: (i: number) => void; onDelete: (i: number) => void
}) {
  const [menu, setMenu] = useState<number | null>(null)
  const [visible, setVisible] = useState<Set<string>>(new Set())
  const listRef = useRef<HTMLDivElement>(null)
  const order = note.sheets.map((s) => s.id).join(',')
  useLayoutEffect(() => {
    listRef.current?.querySelector('.page-row.current')?.scrollIntoView({ block: 'nearest' })
  }, [note.index, order])
  useEffect(() => {
    const root = listRef.current!
    const obs = new IntersectionObserver((entries) => {
      setVisible((prev) => {
        const next = new Set(prev)
        for (const e of entries) {
          const id = (e.target as HTMLElement).dataset.sheet!
          if (e.isIntersecting) next.add(id); else next.delete(id)
        }
        return next
      })
    }, { root, rootMargin: '200px 0px' })
    root.querySelectorAll('[data-sheet]').forEach((el) => obs.observe(el))
    return () => obs.disconnect()
  }, [order])
  return (
    <aside className="pages-panel">
      <header>
        <h2>页面</h2><span className="count">{note.sheets.length}</span>
        <button title="收起" onClick={onHide}><X size={17} /></button>
      </header>
      <div className="pages-scroll" ref={listRef}>
        {note.sheets.map((sheet, i) => (
          <div key={sheet.id} data-sheet={sheet.id}
            className={'page-row' + (i === note.index ? ' current' : '')}>
            <button className="page-thumb" onClick={() => onJump(i)}>
              <span className="thumb-paper" style={{ aspectRatio: sheet.w / sheet.h }}>
                {visible.has(sheet.id) && <Thumbnail sheet={sheet} pdf={pdf} />}
                {sheet.marked && <Bookmark className="mark" size={18} fill="currentColor" />}
              </span>
              <span className="page-num">{i + 1}</span>
            </button>
            <button className="page-menu-btn" title="页面选项" onClick={() => setMenu(menu === i ? null : i)}>
              <ChevronDown size={16} />
            </button>
            {menu === i && (
              <div className="page-menu">
                <button onClick={() => { onToggleMark(i); setMenu(null) }}>{sheet.marked ? '取消书签' : '加书签'}</button>
                <button onClick={() => { onDuplicate(i); setMenu(null) }}>复制此页</button>
                <button className="danger" onClick={() => { onDelete(i); setMenu(null) }}>删除此页</button>
              </div>
            )}
          </div>
        ))}
      </div>
      <footer><button onClick={onAdd}><Plus size={17} />添加页面</button></footer>
    </aside>
  )
}
function Thumbnail({ sheet, pdf }: { sheet: Sheet; pdf?: PdfSource }) {
  const ref = useRef<HTMLCanvasElement>(null)
  useEffect(() => {
    let active = true
    const timer = window.setTimeout(async () => {
      try {
        const rendered = await renderSheet(sheet, pdf, 320, 'all')
        if (!active || !ref.current) return
        ref.current.width = rendered.width; ref.current.height = rendered.height
        ref.current.getContext('2d')!.drawImage(rendered, 0, 0)
      } catch { /* 缩略图失败不打扰书写 */ }
    }, ref.current && ref.current.width > 0 ? 1200 : 0)
    return () => { active = false; window.clearTimeout(timer) }
  }, [sheet, pdf])
  return <canvas ref={ref} width={0} height={0} aria-hidden="true" />
}

function AddPageModal({ onClose, onAdd }: {
  onClose: () => void; onAdd: (paper: Paper, landscape: boolean) => void
}) {
  const [paper, setPaper] = useState<Paper>('grid')
  const [landscape, setLandscape] = useState(true)
  return (
    <div className="panel-backdrop" onClick={onClose}>
      <div className="panel" onClick={(e) => e.stopPropagation()}>
        <button className="panel-close" onClick={onClose}><X size={18} /></button>
        <h3>添加演算页</h3>
        <div className="field-label">纸纹</div>
        <div className="seg">
          {([['plain', '空白'], ['ruled', '横线'], ['grid', '方格'], ['dots', '点阵']] as const).map(([p, name]) => (
            <button key={p} className={paper === p ? 'active' : ''} onClick={() => setPaper(p)}>{name}</button>
          ))}
        </div>
        <div className="field-label">方向</div>
        <div className="seg">
          <button className={landscape ? 'active' : ''} onClick={() => setLandscape(true)}>横版</button>
          <button className={!landscape ? 'active' : ''} onClick={() => setLandscape(false)}>竖版</button>
        </div>
        <button className="wide-btn primary" onClick={() => onAdd(paper, landscape)}>添加</button>
      </div>
    </div>
  )
}

function GraphEditor({ graph, onClose, onSave }: {
  graph: Graph; onClose: () => void; onSave: (g: Graph) => void
}) {
  const [draft, setDraft] = useState(graph)
  const previewRef = useRef<HTMLCanvasElement>(null)
  const { error } = useMemo(() => tryCompile(draft.expr), [draft.expr])
  useEffect(() => {
    const cv = previewRef.current
    if (!cv) return
    cv.width = 520; cv.height = 380
    drawGraph(cv.getContext('2d')!, { ...draft, x: 0, y: 0, w: 520, h: 380 })
  }, [draft])
  const num = (label: string, key: 'xMin' | 'xMax' | 'yMin' | 'yMax') => (
    <label className="num-field">{label}
      <input type="number" step="any" value={draft[key]}
        onChange={(e) => setDraft({ ...draft, [key]: Number(e.target.value) })} />
    </label>
  )
  return (
    <div className="panel-backdrop" onClick={onClose}>
      <div className="panel wide" onClick={(e) => e.stopPropagation()}>
        <button className="panel-close" onClick={onClose}><X size={18} /></button>
        <h3>函数图像</h3>
        <label className="field-label">y =</label>
        <input className="expr-input" value={draft.expr} autoFocus
          onChange={(e) => setDraft({ ...draft, expr: e.target.value })}
          placeholder="如 x^2-2x+1、sin(x)、1/x、sqrt(x)、2^x、log2(x)" />
        {error ? <p className="error-text">{error}</p>
          : <p className="hint">支持 + - * / ^ 括号、隐式乘法（2x）、sin/cos/tan/ln/log2/sqrt/abs、pi、e。</p>}
        <canvas ref={previewRef} className="graph-preview" />
        <div className="num-grid">
          {num('x 最小', 'xMin')}{num('x 最大', 'xMax')}{num('y 最小', 'yMin')}{num('y 最大', 'yMax')}
        </div>
        <div className="swatches">
          {COLORS.slice(0, 6).map((color) => (
            <button key={color} style={{ background: color }}
              className={draft.color === color ? 'active' : ''}
              onClick={() => setDraft({ ...draft, color })} />
          ))}
        </div>
        <label className="row-check">
          <input type="checkbox" checked={draft.showRoots}
            onChange={(e) => setDraft({ ...draft, showRoots: e.target.checked })} />
          标注零点
        </label>
        <div className="modal-actions">
          <button onClick={onClose}>取消</button>
          <button className="primary" disabled={!!error} onClick={() => onSave(draft)}>保存</button>
        </div>
      </div>
    </div>
  )
}
function TextEditor({ box, onClose, onSave }: {
  box: TextBox; onClose: () => void; onSave: (t: TextBox) => void
}) {
  const [draft, setDraft] = useState(box)
  return (
    <div className="panel-backdrop" onClick={onClose}>
      <div className="panel" onClick={(e) => e.stopPropagation()}>
        <button className="panel-close" onClick={onClose}><X size={18} /></button>
        <h3>文本框</h3>
        <textarea className="text-input" rows={4} value={draft.text} autoFocus
          onChange={(e) => setDraft({ ...draft, text: e.target.value })} />
        <label className="slider-row">字号 {draft.size}
          <input type="range" min={14} max={64} value={draft.size}
            onChange={(e) => setDraft({ ...draft, size: Number(e.target.value) })} />
        </label>
        <div className="swatches">
          {COLORS.slice(0, 6).map((color) => (
            <button key={color} style={{ background: color }}
              className={draft.color === color ? 'active' : ''}
              onClick={() => setDraft({ ...draft, color })} />
          ))}
        </div>
        <div className="modal-actions">
          <button onClick={onClose}>取消</button>
          <button className="primary" onClick={() => onSave({
            ...draft, h: Math.max(50, draft.text.split('\n').length * draft.size * 1.4),
          })}>保存</button>
        </div>
      </div>
    </div>
  )
}
function PromptModal({ title, value, ok, onClose }: {
  title: string; value: string; ok: (v: string) => void; onClose: () => void
}) {
  const [v, setV] = useState(value)
  return (
    <div className="panel-backdrop" onClick={onClose}>
      <div className="panel small" onClick={(e) => e.stopPropagation()}>
        <h3>{title}</h3>
        <input className="expr-input" value={v} autoFocus
          onChange={(e) => setV(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Enter') { ok(v); onClose() } }} />
        <div className="modal-actions">
          <button onClick={onClose}>取消</button>
          <button className="primary" onClick={() => { ok(v); onClose() }}>确定</button>
        </div>
      </div>
    </div>
  )
}

function Library({ notes, currentId, onClose, onOpen, onNew, onImport, onModify, onDeleteForever, askName }: {
  notes: NoteMeta[]; currentId: string
  onClose: () => void; onOpen: (m: NoteMeta) => void
  onNew: (folder: string) => void; onImport: (folder: string) => void
  onModify: (m: NoteMeta, changes: Partial<Note>) => void
  onDeleteForever: (m: NoteMeta) => void
  askName: (title: string, value: string, ok: (v: string) => void) => void
}) {
  const [query, setQuery] = useState('')
  const [folder, setFolder] = useState('全部')
  const [trash, setTrash] = useState(false)
  const folders = useMemo(
    () => ['全部', ...new Set(notes.filter((n) => !n.trashed).map((n) => n.folder))], [notes])
  const visible = notes.filter((n) =>
    n.trashed === trash &&
    (folder === '全部' || n.folder === folder) &&
    n.title.toLowerCase().includes(query.toLowerCase()))
  const targetFolder = folder === '全部' ? '我的讲义' : folder
  return (
    <div className="library">
      <header>
        <h1>知墨数学 · 笔记库</h1>
        <div className="library-search">
          <Search size={17} />
          <input placeholder="搜索笔记" value={query} onChange={(e) => setQuery(e.target.value)} />
        </div>
        <button className="action" onClick={() => askName('新建笔记所在文件夹', targetFolder, (f) => onNew(f.trim() || '我的讲义'))}>
          <Plus size={17} />新建笔记
        </button>
        <button className="action primary" onClick={() => onImport(targetFolder)}>
          <FileUp size={17} />导入 PDF 讲义
        </button>
        <button className="action" onClick={onClose}>返回当前笔记</button>
      </header>
      <div className="folder-row">
        {folders.map((f) => (
          <button key={f} className={!trash && folder === f ? 'active' : ''}
            onClick={() => { setFolder(f); setTrash(false) }}>{f}</button>
        ))}
        <button className={trash ? 'active' : ''} onClick={() => setTrash(true)}>
          <Trash2 size={15} />回收站
        </button>
      </div>
      <div className="note-grid">
        {visible.map((meta) => (
          <article key={meta.id} className={'note-card' + (meta.id === currentId ? ' current' : '')}>
            <button className="note-open" onClick={() => !trash && onOpen(meta)}>
              <span className="note-cover">{meta.title.slice(0, 1)}</span>
              <strong>{meta.title}</strong>
              <small>{meta.folder} · {meta.pages} 页 · {new Date(meta.updated).toLocaleDateString()}</small>
            </button>
            <div className="note-actions">
              {!trash && (
                <>
                  <button title="收藏" onClick={() => onModify(meta, { favorite: !meta.favorite })}>
                    <Star size={16} fill={meta.favorite ? 'currentColor' : 'none'} />
                  </button>
                  <button title="重命名" onClick={() => askName('笔记名称', meta.title,
                    (v) => v.trim() && onModify(meta, { title: v.trim() }))}>重命名</button>
                  <button title="移动到文件夹" onClick={() => askName('文件夹名称', meta.folder,
                    (v) => v.trim() && onModify(meta, { folder: v.trim() }))}>移动</button>
                  <button title="删除" onClick={() => onModify(meta, { trashed: true })}><Trash2 size={16} /></button>
                </>
              )}
              {trash && (
                <>
                  <button onClick={() => onModify(meta, { trashed: false })}>恢复</button>
                  <button className="danger" onClick={() => onDeleteForever(meta)}>永久删除</button>
                </>
              )}
            </div>
          </article>
        ))}
        {!visible.length && <p className="empty">这里还没有笔记。</p>}
      </div>
      <footer className="library-foot">
        <Minus size={14} /> 数据保存在本机，停笔后自动保存。
      </footer>
    </div>
  )
}
