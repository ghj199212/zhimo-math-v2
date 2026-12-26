import {
  useEffect, useLayoutEffect, useRef, useState,
  type PointerEvent as PE, type ReactNode,
} from 'react'
import { Copy, Minus, MoveHorizontal, Pencil, Plus, RotateCcw, RotateCw, Scan, Trash2 } from 'lucide-react'
import {
  applyVertexEdit, cloneItem, cutInk, dist, drawItem, drawItems, drawPaper, editablePoints,
  groupBox, hitItem, inRect, itemBox, pageCtx, prepareImages, recolorItem, rotateItems,
  transformItem, type Rect,
} from './paint'
import type { PdfSource } from './pdf'
import { recognize } from './recognize'
import {
  COLORS, clamp, isMarker, pt, uid,
  type Item, type Pen, type Point, type Shape, type ShapeKind, type Sheet, type Style, type Tool,
} from './types'

export type Brushes = Record<Pen | 'shape', Style>
type Props = {
  sheet: Sheet
  pdf?: PdfSource
  tool: Tool
  brushes: Brushes
  shapeKind: ShapeKind
  shapeFill: boolean
  eraserMode: 'stroke' | 'part'
  eraserSize: number
  selectionMode: 'rect' | 'free'
  perfectShapes: boolean
  selection: string[]
  select: (ids: string[]) => void
  commit: (items: Item[], sheetIndex?: number) => void
  editItem: (item: Item) => void
  toolbar?: ReactNode
  author: string
  snap: boolean
  sheetIndex: number
  // 无缝连续模式：页面以固定 CSS 尺寸嵌入滚动容器，不自带缩放/工具栏
  flow?: { width: number; height: number }
  onActivate?: () => void
  onCanvasDown?: () => void
  onScreenshot?: (action: 'copy' | 'newPage' | 'thisPage', rect: Rect, sheetIndex: number) => void
  onPinchZoom?: (factor: number) => void
  onPanScroll?: (dx: number, dy: number) => void
}
type View = { zoom: number; x: number; y: number }
type Gesture = {
  mode: 'draw' | 'lasso' | 'move' | 'resize' | 'rotate' | 'erase' | 'tap' | 'pan' | 'pinch' | 'vertex' | 'shot'
  start: Point; path: Point[]; view: View; span: number
  target?: Item; selected: Item[]; result?: Item[]; draft?: Item
  incremental?: boolean; rawTime?: number; holdAt?: Point; holdSince?: number; corrected?: Item
  center?: Point; lastMouse?: Point; downTime?: number
  // 拖拽图层预览：只存变换参数，松手才烘焙坐标
  layer?: boolean; angle?: number; dx?: number; dy?: number; z?: number
  vertexIndex?: number; vertexPoints?: Point[]; vertexControl?: boolean[]
}
const RESET: View = { zoom: 1, x: 0, y: 0 }
const isPen = (t: Tool): t is Pen => t === 'ball' || t === 'fountain' || t === 'highlighter'

export default function Board(p: Props) {
  const { sheet, pdf, tool, selection } = p
  const commit = (items: Item[]) => p.commit(items, p.sheetIndex)
  const host = useRef<HTMLDivElement>(null)
  const bg = useRef<HTMLCanvasElement>(null)
  const markers = useRef<HTMLCanvasElement>(null)
  const base = useRef<HTMLCanvasElement>(null)
  const overlay = useRef<HTMLCanvasElement>(null)
  // 拖拽图层：选中元素单独渲染，旋转/移动/缩放只做 CSS transform（GPU 合成）
  const dragMarkers = useRef<HTMLCanvasElement>(null)
  const dragBase = useRef<HTMLCanvasElement>(null)
  const selBox = useRef<HTMLDivElement>(null)
  const [size, setSize] = useState({ w: 1, h: 1 })
  const [view, setView] = useState<View>(RESET)
  const [error, setError] = useState('')
  const [dragging, setDragging] = useState(false)
  const [shot, setShot] = useState<Rect | null>(null) // 截图框选完成、等待选择去向
  const painted = useRef<Item[] | null>(null)
  const pointers = useRef(new Map<number, Point>())
  const active = useRef<Gesture | null>(null)
  const overlayDirty = useRef(false)
  const rectCache = useRef<DOMRect | null>(null)
  const frame = useRef(0)
  const pending = useRef<(() => void) | null>(null)
  const laserTimer = useRef(0)
  const holdTimer = useRef(0)
  const flashTimer = useRef(0)
  const lastTap = useRef({ id: '', time: 0 })

  // 无缝模式直接用槽位尺寸定标，不依赖 ResizeObserver 量到的 stage 高度
  // （flow 下 stage 是 flex 子项，高度可能塌陷，导致 fit≈0、PDF 看不见）。
  const displaySize = p.flow ? { w: p.flow.width, h: p.flow.height } : size
  const fit = p.flow ? p.flow.width / sheet.w : Math.min(size.w / sheet.w, size.h / sheet.h)
  const zoom = p.flow ? 1 : clamp(view.zoom, 0.4, 8)
  const scale = fit * zoom
  const width = scale * sheet.w, height = scale * sheet.h
  const left = p.flow ? 0
    : (size.w - width) / 2 + clamp(view.x, -Math.max(0, (width - size.w) / 2), Math.max(0, (width - size.w) / 2))
  const top = p.flow ? 0
    : (size.h - height) / 2 + clamp(view.y, -Math.max(0, (height - size.h) / 2), Math.max(0, (height - size.h) / 2))
  // 与面板一致的像素比，禁止强制超采样；分辨率跟随停稳后的缩放。
  const pixelRatio = clamp(window.devicePixelRatio || 1, 1, 1.5)
  const [raster, setRaster] = useState(1)
  useEffect(() => {
    if (Math.abs(Math.log(zoom / raster)) < 0.1) return
    let timer = 0
    const settle = () => {
      if (active.current) timer = window.setTimeout(settle, 140)
      else setRaster(zoom)
    }
    timer = window.setTimeout(settle, 140)
    return () => window.clearTimeout(timer)
  }, [zoom, raster])
  const density = Math.min(
    fit * raster * pixelRatio,
    Math.sqrt(6_000_000 / (sheet.w * sheet.h)),
    8192 / Math.max(sheet.w, sheet.h),
  )
  const res = {
    width: Math.max(1, Math.round(sheet.w * density)),
    height: Math.max(1, Math.round(sheet.h * density)),
  }
  const items = sheet.items
  const chosen = items.filter((i) => selection.includes(i.id))
  const box: Rect | null = chosen.length ? groupBox(chosen) : null
  const hasMarkers = items.some(isMarker)

  useLayoutEffect(() => {
    const el = host.current!
    const resize = () => { rectCache.current = null; setSize({ w: el.clientWidth, h: el.clientHeight }) }
    resize()
    const obs = new ResizeObserver(resize)
    obs.observe(el)
    return () => obs.disconnect()
  }, [])

  // 背景层：纸纹或 PDF 整页，只在页/分辨率变化时重绘。
  // PDF 走 pdf.ts 的渲染缓存（同页同宽档去重），无缝滚动反复挂载不重渲。
  useEffect(() => {
    if (displaySize.w <= 1) return
    let canceled = false
    ;(async () => {
      try {
        if (!bg.current) return
        if (sheet.pdfIndex !== undefined) {
          if (!pdf) throw new Error('PDF 未加载')
          const off = document.createElement('canvas')
          await pdf.render(sheet.pdfIndex, off, res.width)
          if (canceled || !bg.current) return
          bg.current.width = res.width; bg.current.height = res.height
          bg.current.getContext('2d')!.drawImage(off, 0, 0, res.width, res.height)
        } else {
          bg.current.width = res.width; bg.current.height = res.height
          drawPaper(pageCtx(bg.current, sheet), sheet)
        }
        if (!canceled) setError('')
      } catch (e) {
        if (!canceled) setError('页面加载失败：' + (e instanceof Error ? e.message : String(e)))
      }
    })()
    return () => { canceled = true }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sheet.id, sheet.pdfIndex, sheet.paper, pdf, res.width, res.height, displaySize.w])

  function renderBase(list: Item[]) {
    painted.current = null
    if (!base.current) return
    drawItems(pageCtx(base.current, sheet), list, 'normal')
    if (markers.current) drawItems(pageCtx(markers.current, sheet), list, 'marker')
  }
  useLayoutEffect(() => { painted.current = null }, [res.width, res.height])
  useLayoutEffect(() => {
    const prev = painted.current
    if (prev === items) return
    const last = items[items.length - 1]
    // 常规书写只追加一笔：直接画到现有位图，不全量重绘。
    if (
      prev && prev.length + 1 === items.length && last?.kind === 'ink' && !isMarker(last) &&
      prev.every((it, i) => it === items[i])
    ) {
      drawItem(pageCtx(base.current!, sheet, false), last)
      painted.current = items
      return
    }
    let canceled = false
    renderBase(items)
    if (items.some((i) => i.kind === 'image')) {
      prepareImages(items).then(() => {
        if (!canceled) { renderBase(items); painted.current = items }
      })
    } else painted.current = items
    return () => { canceled = true }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [items, res.width, res.height, hasMarkers])

  function previewCtx(append = false) {
    const cv = overlay.current!
    if (cv.style.visibility === 'hidden') cv.style.visibility = ''
    const c = pageCtx(cv, sheet, overlayDirty.current && !append)
    overlayDirty.current = true
    return c
  }
  function hideDragLayer() {
    for (const cv of [dragMarkers.current, dragBase.current]) {
      if (!cv) continue
      cv.style.visibility = 'hidden'
      cv.style.transform = ''
      cv.style.transformOrigin = ''
    }
    if (selBox.current) { selBox.current.style.transform = ''; selBox.current.style.transformOrigin = '' }
  }
  // 拖拽开始：底图重绘为「不含选中元素」一次，选中元素渲染到拖拽图层一次；
  // 之后每帧只改 CSS transform，不再全量重绘。showSelected=false 用于顶点编辑
  // （原形状隐藏、草稿画在 overlay 上）。
  function beginDragLayer(selected: Item[], showSelected = true) {
    const ids = new Set(selected.map((i) => i.id))
    renderBase(items.filter((i) => !ids.has(i.id)))
    if (dragMarkers.current) {
      const c = pageCtx(dragMarkers.current, sheet)
      if (showSelected) drawItems(c, selected, 'marker')
      dragMarkers.current.style.visibility = showSelected ? '' : 'hidden'
    }
    if (dragBase.current) {
      const c = pageCtx(dragBase.current, sheet)
      if (showSelected) drawItems(c, selected, 'normal')
      dragBase.current.style.visibility = showSelected ? '' : 'hidden'
    }
  }
  function setLayerTransform(transform: string, origin: string) {
    for (const cv of [dragMarkers.current, dragBase.current]) {
      if (!cv) continue
      cv.style.transformOrigin = origin
      cv.style.transform = transform
    }
  }
  function clearOverlay() {
    window.clearTimeout(laserTimer.current)
    window.clearTimeout(holdTimer.current)
    window.clearTimeout(flashTimer.current)
    cancelAnimationFrame(frame.current); frame.current = 0; pending.current = null
    if (overlay.current && overlayDirty.current) pageCtx(overlay.current, sheet)
    if (overlay.current) overlay.current.style.visibility = 'hidden'
    overlayDirty.current = false
    hideDragLayer()
  }
  // 全量预览（荧光笔/虚线/图形/橡皮等）合并到每帧一次；增量笔画即时绘制。
  function schedule(run: () => void) {
    pending.current = run
    if (frame.current) return
    frame.current = requestAnimationFrame(() => {
      frame.current = 0
      const next = pending.current; pending.current = null; next?.()
    })
  }
  function flushPending() {
    cancelAnimationFrame(frame.current); frame.current = 0
    const next = pending.current; pending.current = null; next?.()
  }
  useLayoutEffect(() => {
    active.current = null; pointers.current.clear(); clearOverlay(); setDragging(false); setShot(null)
    renderBase(items) // 拖拽中途切工具时底图可能缺选中元素，恢复完整底图
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [tool, p.selectionMode, sheet.id])
  // 截图框选/菜单打开时 Esc 取消
  useEffect(() => {
    if (tool !== 'screenshot') return
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return
      active.current = null; pointers.current.clear(); setShot(null); clearOverlay()
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [tool])

  const client = (x: number, y: number) => {
    const rect = (rectCache.current ??= host.current!.getBoundingClientRect())
    return pt(x - rect.left, y - rect.top)
  }
  const toPage = (m: Point) => pt((m.x - left) / scale, (m.y - top) / scale)
  function magnify(target: number, center = pt(size.w / 2, size.h / 2), to = center,
    initial: View = { zoom, x: left + (width - size.w) / 2, y: top + (height - size.h) / 2 }) {
    const z = clamp(target, 0.4, 8)
    const x = to.x - size.w / 2 - ((center.x - size.w / 2 - initial.x) * z) / initial.zoom
    const y = to.y - size.h / 2 - ((center.y - size.h / 2 - initial.y) * z) / initial.zoom
    const maxX = Math.max(0, (sheet.w * fit * z - size.w) / 2)
    const maxY = Math.max(0, (sheet.h * fit * z - size.h) / 2)
    setView({ zoom: z, x: clamp(x, -maxX, maxX), y: clamp(y, -maxY, maxY) })
  }
  const pinchInfo = () => {
    const [a, b] = [...pointers.current.values()]
    return { center: pt((a.x + b.x) / 2, (a.y + b.y) / 2), span: Math.max(1, dist(a, b)) }
  }
  function eraseAt(list: Item[], a: Point, b: Point): Item[] {
    const radius = p.eraserSize / 2
    return list.flatMap((item): Item[] => {
      if (item.kind === 'ink' && p.eraserMode === 'part') return cutInk(item, a, b, radius)
      if (item.kind !== 'ink' && item.kind !== 'shape') return [item]
      const steps = Math.max(1, Math.ceil(dist(a, b) / Math.max(2, radius / 2)))
      for (let i = 0; i <= steps; i++) {
        if (hitItem(item, pt(a.x + ((b.x - a.x) * i) / steps, a.y + ((b.y - a.y) * i) / steps), radius)) return []
      }
      return [item]
    })
  }
  function snapped(a: Point, b: Point, kind: ShapeKind, force: boolean): Point {
    if (!p.snap && !force) return b
    const dx = b.x - a.x, dy = b.y - a.y
    if (kind === 'line' || kind === 'arrow' || kind === 'numberLine') {
      const angle = Math.atan2(dy, dx)
      const target = (Math.round((angle * 4) / Math.PI) * Math.PI) / 4
      if (force || Math.abs(angle - target) < 0.07)
        return pt(a.x + Math.cos(target) * dist(a, b), a.y + Math.sin(target) * dist(a, b))
    } else if (force || Math.abs(Math.abs(dx) - Math.abs(dy)) < Math.max(Math.abs(dx), Math.abs(dy)) * 0.09) {
      const side = Math.max(Math.abs(dx), Math.abs(dy))
      return pt(a.x + side * Math.sign(dx || 1), a.y + side * Math.sign(dy || 1))
    }
    return b
  }

  function down(e: PE) {
    if (e.button !== 0 && e.button !== 1) return
    e.preventDefault()
    p.onActivate?.()
    p.onCanvasDown?.()
    rectCache.current = host.current!.getBoundingClientRect()
    host.current!.setPointerCapture(e.pointerId)
    const mouse = client(e.clientX, e.clientY)
    const pos = toPage(mouse)
    pointers.current.set(e.pointerId, mouse)
    clearOverlay(); setShot(null)
    const g: Gesture = {
      mode: 'draw', start: pos, path: [pos], span: 1,
      view: { zoom, x: left + (width - size.w) / 2, y: top + (height - size.h) / 2 },
      selected: chosen,
    }
    if (pointers.current.size >= 2) {
      const pinch = pinchInfo()
      renderBase(items)
      active.current = { ...g, mode: 'pinch', start: pinch.center, span: pinch.span }
      setDragging(false)
      return
    }
    if (tool === 'screenshot') {
      const start = pt(clamp(pos.x, 0, sheet.w), clamp(pos.y, 0, sheet.h))
      active.current = { ...g, mode: 'shot', start, path: [start] }
      preview(active.current, start, e.shiftKey)
      return
    }
    // 顶点编辑：单选贝塞尔/三角形时，顶点手柄优先于移动/缩放/旋转
    if (tool === 'select' && chosen.length === 1 && chosen[0].kind === 'shape') {
      const ep = editablePoints(chosen[0])
      const vi = ep ? ep.points.findIndex((q) => dist(pos, q) < 18 / scale) : -1
      if (ep && vi >= 0) {
        active.current = {
          ...g, mode: 'vertex', target: chosen[0],
          vertexIndex: vi, vertexPoints: ep.points, vertexControl: ep.control,
          draft: applyVertexEdit(chosen[0], ep.points),
        }
        return
      }
    }
    const resizeHit = box && dist(pos, pt(box.x + box.w + 4 / scale, box.y + box.h + 4 / scale)) < 18 / scale
    const rotateHit = box && dist(pos, pt(box.x + box.w / 2, box.y - 30 / scale)) < 18 / scale
    if (tool === 'select' && box && (rotateHit || resizeHit || inRect(box, pos, 6 / scale))) {
      // 双击文本/函数图重新编辑（已选中时第二次点按走这里，不能被移动吞掉）
      if (!rotateHit && !resizeHit && chosen.length === 1 &&
        (chosen[0].kind === 'text' || chosen[0].kind === 'graph')) {
        const now = performance.now()
        if (lastTap.current.id === chosen[0].id && now - lastTap.current.time < 450) {
          lastTap.current = { id: '', time: 0 }
          p.editItem(chosen[0])
          active.current = { ...g, mode: 'tap' }
          return
        }
        lastTap.current = { id: chosen[0].id, time: now }
      }
      active.current = {
        ...g,
        mode: rotateHit ? 'rotate' : resizeHit ? 'resize' : 'move',
        center: pt(box.x + box.w / 2, box.y + box.h / 2),
        downTime: performance.now(),
      }
      return
    }
    if (!inRect({ x: 0, y: 0, w: sheet.w, h: sheet.h }, pos)) {
      p.select([])
      active.current = { ...g, mode: 'pan', start: mouse }
      return
    }
    const tape = [...items].reverse().find((i) => i.kind === 'tape' && inRect(itemBox(i), pos))
    if (tape && tool !== 'select' && tool !== 'eraser' && tool !== 'laser') {
      active.current = { ...g, mode: 'tap', target: tape }
      return
    }
    if (tool === 'hand' || e.button === 1) {
      active.current = { ...g, mode: 'pan', start: mouse }
      return
    }
    if (tool === 'select') {
      p.select([])
      active.current = { ...g, mode: 'lasso' }
      return
    }
    if (tool === 'eraser') g.mode = 'erase'
    else if (isPen(tool)) {
      const brush = p.brushes[tool]
      g.draft = { id: uid(), kind: 'ink', pen: tool, points: g.path, style: { ...brush } }
      g.incremental = tool !== 'highlighter' && brush.dash === 'solid' && brush.opacity >= 0.99
    } else if (tool === 'shape') {
      const style = p.brushes.shape
      g.draft = {
        id: uid(), kind: 'shape', shape: p.shapeKind, a: pos, b: pos,
        style: { ...style }, fill: p.shapeFill ? style.color + '30' : undefined,
      }
    } else if (tool === 'tape') {
      g.draft = { id: uid(), kind: 'tape', x: pos.x, y: pos.y, w: 0, h: 0, hidden: true, color: '#5477d5' }
    }
    active.current = g
    preview(g, pos, e.shiftKey)
  }

  function preview(g: Gesture, pos: Point, shift: boolean, final = false) {
    const c = previewCtx()
    const prev = g.path[g.path.length - 1]
    if (dist(prev, pos) > 0.1) g.path.push(pos)
    if (g.mode === 'erase') {
      g.result = eraseAt(g.result ?? items, prev, pos)
      renderBase(g.result)
      c.beginPath(); c.arc(pos.x, pos.y, p.eraserSize / 2, 0, Math.PI * 2)
      c.fillStyle = 'rgba(255,255,255,.65)'; c.fill()
      c.lineWidth = 1.5 / scale; c.strokeStyle = '#7e8ba2'; c.stroke()
    } else if (g.mode === 'rotate' && g.center) {
      let angle = Math.atan2(pos.y - g.center.y, pos.x - g.center.x) -
        Math.atan2(g.start.y - g.center.y, g.start.x - g.center.x)
      if (p.snap !== shift) angle = Math.round(angle / (Math.PI / 12)) * (Math.PI / 12)
      g.angle = angle
      if (!g.layer) { beginDragLayer(g.selected); g.layer = true; setDragging(true) }
      // 只做 CSS transform（GPU 合成），选框同步旋转；松手（final）才烘焙坐标
      setLayerTransform(`rotate(${angle}rad)`, `${g.center.x * fit}px ${g.center.y * fit}px`)
      if (selBox.current && box) {
        selBox.current.style.transformOrigin = `${(box.w * scale) / 2 + 4}px ${(box.h * scale) / 2 + 4}px`
        selBox.current.style.transform = `rotate(${angle}rad)`
      }
      if (final) {
        const rotated = new Map(rotateItems(g.selected, g.center, angle).map((i) => [i.id, i]))
        g.result = items.map((i) => rotated.get(i.id) ?? i)
      }
    } else if (g.mode === 'move' || g.mode === 'resize') {
      if (dist(g.start, pos) < 2 / scale && !g.layer && !final) return
      const b = groupBox(g.selected)
      const z = g.mode === 'resize'
        ? clamp(dist(pt(b.x, b.y), pos) / Math.max(0.01, dist(pt(b.x, b.y), g.start)), 0.08, 8)
        : 1
      const dx = g.mode === 'resize' ? 0 : clamp(pos.x - g.start.x, -b.x, sheet.w - b.x - b.w)
      const dy = g.mode === 'resize' ? 0 : clamp(pos.y - g.start.y, -b.y, sheet.h - b.y - b.h)
      g.dx = dx; g.dy = dy; g.z = z
      if (!g.layer) { beginDragLayer(g.selected); g.layer = true; setDragging(true) }
      if (g.mode === 'move') {
        setLayerTransform(`translate(${dx * fit}px, ${dy * fit}px)`, '0 0')
        if (selBox.current) {
          selBox.current.style.transformOrigin = '0 0'
          selBox.current.style.transform = `translate(${dx * scale}px, ${dy * scale}px)`
        }
      } else {
        setLayerTransform(`scale(${z})`, `${b.x * fit}px ${b.y * fit}px`)
        if (selBox.current) {
          selBox.current.style.transformOrigin = '4px 4px'
          selBox.current.style.transform = `scale(${z})`
        }
      }
      if (final)
        g.result = items.map((i) => (g.selected.includes(i) ? transformItem(i, dx, dy, z, pt(b.x, b.y)) : i))
    } else if (g.mode === 'vertex' && g.target?.kind === 'shape' && g.vertexPoints && g.vertexIndex !== undefined) {
      let q = pt(clamp(pos.x, 0, sheet.w), clamp(pos.y, 0, sheet.h))
      if (p.snap) { // 磁吸纸面网格（步长与 grid 纸纹一致），靠近才吸
        const step = sheet.w / 28
        const gx = Math.round(q.x / step) * step, gy = Math.round(q.y / step) * step
        if (Math.abs(gx - q.x) < 10 / scale) q = pt(gx, q.y)
        if (Math.abs(gy - q.y) < 10 / scale) q = pt(q.x, gy)
      }
      const points = g.vertexPoints.map((v, i) => (i === g.vertexIndex ? q : v))
      g.draft = applyVertexEdit(g.target as Shape, points)
      if (!g.layer && dist(g.start, pos) > 2 / scale) {
        beginDragLayer([g.target], false) // 隐藏原形状，草稿画在 overlay
        g.layer = true; setDragging(true)
      }
      drawItem(c, g.draft)
      // 贝塞尔辅助线 + 顶点手柄（overlay 绘制，不走 React 状态）
      const ctrl = g.vertexControl ?? []
      c.save()
      c.lineWidth = 1.4 / scale; c.strokeStyle = '#3467ed'; c.setLineDash([5 / scale, 4 / scale])
      c.beginPath()
      if (points.length === 4 && ctrl.some(Boolean)) {
        c.moveTo(points[0].x, points[0].y); c.lineTo(points[1].x, points[1].y)
        c.moveTo(points[3].x, points[3].y); c.lineTo(points[2].x, points[2].y)
      }
      c.stroke(); c.setLineDash([])
      points.forEach((v, i) => {
        const rad = (ctrl[i] ? 6 : 7.5) / scale
        c.beginPath()
        if (ctrl[i]) c.rect(v.x - rad, v.y - rad, rad * 2, rad * 2)
        else c.arc(v.x, v.y, rad, 0, Math.PI * 2)
        c.fillStyle = i === g.vertexIndex ? '#3467ed' : '#fff'; c.fill()
        c.lineWidth = 2 / scale; c.stroke()
      })
      c.restore()
    } else if (g.mode === 'shot') {
      // 半透明遮罩 + 选框，只画 overlay，不重绘全页
      const q = pt(clamp(pos.x, 0, sheet.w), clamp(pos.y, 0, sheet.h))
      const rect = {
        x: Math.min(g.start.x, q.x), y: Math.min(g.start.y, q.y),
        w: Math.abs(q.x - g.start.x), h: Math.abs(q.y - g.start.y),
      }
      c.save()
      c.beginPath()
      c.rect(0, 0, sheet.w, sheet.h)
      c.rect(rect.x, rect.y, rect.w, rect.h)
      c.fillStyle = 'rgba(18,28,48,.45)'
      c.fill('evenodd')
      c.lineWidth = 2 / scale; c.strokeStyle = '#3467ed'
      c.strokeRect(rect.x, rect.y, rect.w, rect.h)
      const hs = 5 / scale
      c.fillStyle = '#fff'
      for (const [hx, hy] of [[rect.x, rect.y], [rect.x + rect.w, rect.y],
        [rect.x, rect.y + rect.h], [rect.x + rect.w, rect.y + rect.h]])
        c.fillRect(hx - hs, hy - hs, hs * 2, hs * 2)
      if (rect.w > 30 && rect.h > 20) {
        c.font = `${13 / scale}px "Microsoft YaHei", sans-serif`
        c.textAlign = 'left'; c.textBaseline = 'bottom'
        const label = `${Math.round(rect.w)} × ${Math.round(rect.h)}`
        const tw = c.measureText(label).width
        c.fillStyle = 'rgba(18,28,48,.8)'
        c.fillRect(rect.x, rect.y - 20 / scale, tw + 12 / scale, 18 / scale)
        c.fillStyle = '#fff'
        c.fillText(label, rect.x + 6 / scale, rect.y - 4 / scale)
      }
      c.restore()
    } else if (g.mode === 'lasso' || tool === 'laser') {
      const laser = tool === 'laser'
      c.lineWidth = (laser ? 4 : 1.8) / scale
      c.strokeStyle = laser ? '#ff3045' : '#3467ed'
      c.lineJoin = c.lineCap = 'round'
      if (laser) { c.shadowBlur = 8; c.shadowColor = '#ff102d' } else c.setLineDash([5 / scale, 4 / scale])
      c.beginPath()
      if (!laser && p.selectionMode === 'rect') c.rect(g.start.x, g.start.y, pos.x - g.start.x, pos.y - g.start.y)
      else g.path.forEach((d, i) => (i ? c.lineTo(d.x, d.y) : c.moveTo(d.x, d.y)))
      if (!laser) { c.closePath(); c.fillStyle = 'rgba(53,108,229,.09)'; c.fill() }
      c.stroke()
      c.shadowBlur = 0; c.setLineDash([])
    } else if (g.draft) {
      const d = g.draft
      if (d.kind === 'shape') { d.a = g.start; d.b = snapped(g.start, pos, d.shape, shift) }
      if (d.kind === 'tape') {
        d.x = Math.min(g.start.x, pos.x); d.y = Math.min(g.start.y, pos.y)
        d.w = Math.abs(pos.x - g.start.x); d.h = Math.abs(pos.y - g.start.y)
      }
      drawItem(c, d)
    }
  }
  // 修正结果高亮描边，让用户一眼看到「已修正」
  function drawCorrected(item: Item) {
    const c = previewCtx()
    if (item.kind === 'shape') {
      drawItem(c, {
        ...item,
        style: { ...item.style, color: '#2464e9', width: item.style.width + 6, opacity: 0.32 },
      })
    }
    drawItem(c, item)
  }
  function flashCorrected(item: Item) {
    drawCorrected(item)
    window.clearTimeout(flashTimer.current)
    flashTimer.current = window.setTimeout(clearOverlay, 450)
  }
  // 停笔修正：笔不离屏停稳满 0.5s 才识别（锚点半径 16 屏幕像素内视为停顿，
  // 容忍触控笔微抖、不重置计时；继续移动取消计时）。抬笔不识别，写字不被改。
  function waitHold(g: Gesture, pos: Point) {
    if (!p.perfectShapes || g.draft?.kind !== 'ink') return
    if (g.holdAt && dist(g.holdAt, pos) * scale < 16) return
    window.clearTimeout(holdTimer.current)
    g.corrected = undefined
    g.holdAt = pos
    g.holdSince = performance.now()
    const draft = g.draft
    const snapshot = draft.points.slice()
    holdTimer.current = window.setTimeout(() => {
      if (active.current !== g) return
      const result = recognize({ ...draft, points: snapshot })
      if (!result) return
      g.corrected = result
      g.holdAt = snapshot[snapshot.length - 1]
      drawCorrected(result)
    }, 500)
  }
  function move(e: PointerEvent) {
    const g = active.current
    if (!g || !pointers.current.has(e.pointerId)) return
    if (g.rawTime !== undefined && e.type === 'pointermove' && e.timeStamp <= g.rawTime) return
    const rect = (rectCache.current ??= host.current!.getBoundingClientRect())
    const mouse = pt(e.clientX - rect.left, e.clientY - rect.top)
    pointers.current.set(e.pointerId, mouse)
    if (g.mode === 'pinch') {
      if (pointers.current.size >= 2) {
        const { span, center } = pinchInfo()
        if (p.flow) { p.onPinchZoom?.(span / g.span); g.span = span }
        else magnify((g.view.zoom * span) / g.span, g.start, center, g.view)
      }
      return
    }
    if (g.mode === 'pan') {
      if (p.flow) {
        const last = g.lastMouse ?? mouse
        p.onPanScroll?.(mouse.x - last.x, mouse.y - last.y)
        g.lastMouse = mouse
      } else magnify(g.view.zoom, g.start, mouse, g.view)
      return
    }
    if (g.mode === 'tap') return
    const pos = toPage(mouse)
    if (g.corrected && g.holdAt) {
      if (dist(g.holdAt, pos) * scale < 20) return // 停在修正区内，抖动忽略
      // 继续画：撤销修正预览，清掉高亮残影后整笔重绘
      g.corrected = undefined
      clearOverlay()
      const draft = g.draft
      if (draft?.kind === 'ink') schedule(() => { if (active.current === g) drawItem(previewCtx(), draft) })
    }
    if (g.draft?.kind === 'ink') {
      // 停顿锚点内的小抖动不写入笔画，避免污染识别、也不重置计时
      if (p.perfectShapes && g.holdAt && g.holdSince &&
        dist(g.holdAt, pos) * scale < 16 && performance.now() - g.holdSince > 90) return
      const from = g.path.length - 1
      for (const ev of e.getCoalescedEvents?.() ?? []) {
        if (g.rawTime !== undefined && ev.timeStamp <= g.rawTime) continue
        const q = toPage(pt(ev.clientX - rect.left, ev.clientY - rect.top))
        if (dist(g.path[g.path.length - 1], q) * scale > 0.9) g.path.push(q)
      }
      if (e.type === 'pointerrawupdate') g.rawTime = e.timeStamp
      if (dist(g.path[g.path.length - 1], pos) * scale > 0.9) g.path.push(pos)
      if (g.path.length === from + 1) return
      if (g.incremental && !g.corrected) {
        drawItem(previewCtx(true), { ...g.draft, points: g.path.slice(from) })
      } else {
        const draft = g.draft
        schedule(() => { if (active.current === g) drawItem(previewCtx(), draft) })
      }
      waitHold(g, pos)
    } else {
      const shift = e.shiftKey
      schedule(() => { if (active.current === g) preview(g, pos, shift) })
    }
  }
  useLayoutEffect(() => {
    const el = host.current!
    const raw = (ev: Event) => {
      if (active.current?.incremental && ev instanceof PointerEvent && ev.pointerType !== 'mouse') move(ev)
    }
    el.addEventListener('pointerrawupdate', raw, { passive: true })
    return () => el.removeEventListener('pointerrawupdate', raw)
  })
  function findSelection(path: Point[]): string[] {
    if (p.selectionMode === 'rect') {
      const a = path[0], b = path[path.length - 1]
      const rect = { x: Math.min(a.x, b.x), y: Math.min(a.y, b.y), w: Math.abs(a.x - b.x), h: Math.abs(a.y - b.y) }
      return items.filter((i) => {
        const ib = itemBox(i)
        return inRect(rect, pt(ib.x + ib.w / 2, ib.y + ib.h / 2))
      }).map((i) => i.id)
    }
    const inside = (q: Point) => {
      let flag = false
      for (let i = 0, j = path.length - 1; i < path.length; j = i++) {
        const a = path[i], b = path[j]
        if (a.y > q.y !== b.y > q.y && q.x < ((b.x - a.x) * (q.y - a.y)) / (b.y - a.y) + a.x) flag = !flag
      }
      return flag
    }
    return items.filter((i) => {
      const ib = itemBox(i)
      return inside(pt(ib.x + ib.w / 2, ib.y + ib.h / 2)) ||
        (i.kind === 'ink' && i.points.some((q) => inside(q)))
    }).map((i) => i.id)
  }
  function up(e: PE) {
    flushPending()
    const g = active.current
    if (!pointers.current.delete(e.pointerId) || !g) return
    if (g.mode === 'pinch' && pointers.current.size) return
    active.current = null
    setDragging(false)
    const pos = toPage(client(e.clientX, e.clientY))
    if (e.type === 'pointercancel' || e.type === 'lostpointercapture') {
      clearOverlay(); renderBase(items); return
    }
    if (g.mode === 'tap' && dist(g.start, pos) < 10 / scale) {
      commit(items.map((i) => (i === g.target && i.kind === 'tape' ? { ...i, hidden: !i.hidden } : i)))
    } else if (g.mode === 'lasso') {
      g.path.push(pos)
      const tap = g.path.every((q) => dist(g.start, q) < 7 / scale)
      if (tap) {
        const item = [...items].reverse().find((i) => hitItem(i, g.start, 7 / scale))
        const now = performance.now()
        if (item && (item.kind === 'text' || item.kind === 'graph') &&
          lastTap.current.id === item.id && now - lastTap.current.time < 450) p.editItem(item)
        lastTap.current = { id: item?.id ?? '', time: now }
        p.select(item ? [item.id] : [])
      } else p.select(findSelection(g.path))
    } else if (g.mode === 'shot') {
      preview(g, pos, e.shiftKey, true)
      const q = pt(clamp(pos.x, 0, sheet.w), clamp(pos.y, 0, sheet.h))
      const rect = {
        x: Math.min(g.start.x, q.x), y: Math.min(g.start.y, q.y),
        w: Math.abs(q.x - g.start.x), h: Math.abs(q.y - g.start.y),
      }
      if (rect.w < 12 || rect.h < 12) { clearOverlay(); return }
      setShot(rect) // 遮罩保留，弹出小菜单选去向
      return
    } else if (g.mode === 'vertex') {
      preview(g, pos, e.shiftKey, true)
      // 真正拖动过才提交（点一下手柄不把采样曲线/包围盒三角形转成顶点存储）
      if (g.layer && g.draft && g.target)
        commit(items.map((i) => (i.id === g.target!.id ? g.draft! : i)))
      else if (g.layer) renderBase(items)
    } else if (g.mode === 'draw' && tool === 'laser') {
      laserTimer.current = window.setTimeout(clearOverlay, 950)
      return
    } else if (g.draft?.kind === 'ink') {
      window.clearTimeout(holdTimer.current)
      if (dist(g.path[g.path.length - 1], pos) * scale > 0.1) g.path.push(pos)
      // 只用停稳 0.5s 已触发的修正结果；未停满就抬笔，笔画原样保留不识别。
      // 修正走普通 commit，撤销按钮可恢复原笔画。
      const result = g.corrected && g.holdAt && dist(g.holdAt, pos) * scale < 26
        ? g.corrected
        : null
      commit([...items, result ?? g.draft])
      if (result) { flashCorrected(result); return }
    } else if (g.draft) {
      preview(g, pos, e.shiftKey)
      if (g.draft.kind === 'tape' && Math.min(g.draft.w, g.draft.h) < 6 / scale) {
        g.draft.w = Math.min(sheet.w, 150 / scale); g.draft.h = Math.min(sheet.h, 38 / scale)
        g.draft.x = clamp(pos.x - g.draft.w / 2, 0, sheet.w - g.draft.w)
        g.draft.y = clamp(pos.y - g.draft.h / 2, 0, sheet.h - g.draft.h)
      }
      if (g.draft.kind !== 'shape' || dist(g.start, pos) > 4 / scale) commit([...items, g.draft])
    } else {
      if (g.mode === 'move' || g.mode === 'resize' || g.mode === 'rotate') preview(g, pos, e.shiftKey, true)
      if (g.result && (g.result.length !== items.length || g.result.some((v, i) => v !== items[i])))
        commit(g.result)
      else if (g.mode === 'move' || g.mode === 'resize' || g.mode === 'rotate') renderBase(items)
    }
    clearOverlay()
  }
  const bx = left + (box?.x ?? 0) * scale, by = top + (box?.y ?? 0) * scale
  const bw = (box?.w ?? 0) * scale, bh = (box?.h ?? 0) * scale
  const editable = chosen.length === 1 && (chosen[0].kind === 'text' || chosen[0].kind === 'graph')
  const vertexEdit = tool === 'select' && !dragging && chosen.length === 1 && chosen[0].kind === 'shape'
    ? editablePoints(chosen[0]) : null
  return (
    <div className={'work' + (p.flow ? ' flow' : '')}>
      <div
        className={'stage ' + tool + (p.flow ? ' flow' : '')}
        style={p.flow ? {
          width: p.flow.width, height: p.flow.height,
          touchAction: tool === 'hand' ? 'pan-y' : 'none',
        } : undefined}
        ref={host}
        onPointerDown={down}
        onPointerMove={(e) => move(e.nativeEvent)}
        onPointerUp={up}
        onPointerCancel={up}
        onLostPointerCapture={up}
        onContextMenu={(e) => e.preventDefault()}
        onWheel={(e) => {
          if (p.flow) {
            if (e.ctrlKey || e.metaKey) p.onPinchZoom?.(Math.exp(-e.deltaY * 0.002))
            return // 普通滚轮走容器原生滚动
          }
          if (e.ctrlKey || e.metaKey) magnify(zoom * Math.exp(-e.deltaY * 0.002), client(e.clientX, e.clientY))
          else magnify(zoom, pt(0, 0), pt(-e.deltaX, -e.deltaY))
        }}
      >
        <div
          className="sheet"
          style={{
            width: sheet.w * fit, height: sheet.h * fit,
            transform: `translate(${left}px, ${top}px) scale(${zoom})`,
          }}
        >
          <canvas ref={bg} {...res} />
          {hasMarkers && <canvas ref={markers} {...res} style={{ mixBlendMode: 'multiply' }} />}
          <canvas ref={base} {...res} />
          <canvas ref={dragMarkers} {...res} className="drag-layer" style={{ mixBlendMode: 'multiply', visibility: 'hidden' }} />
          <canvas ref={dragBase} {...res} className="drag-layer" style={{ visibility: 'hidden' }} />
          <canvas
            ref={overlay} {...res}
            style={{ mixBlendMode: tool === 'highlighter' ? 'multiply' : 'normal' }}
            aria-label="书写画布"
          />
          {p.author.trim() && (
            <div className="signature" style={{ fontSize: Math.max(11, fit * 13) }}>
              作者&nbsp;&nbsp;{p.author.trim()}
            </div>
          )}
        </div>
        {vertexEdit && (
          <>
            <svg className="vertex-lines" aria-hidden="true">
              {vertexEdit.points.length === 4 && vertexEdit.control.some(Boolean) && (
                <>
                  <line x1={left + vertexEdit.points[0].x * scale} y1={top + vertexEdit.points[0].y * scale}
                    x2={left + vertexEdit.points[1].x * scale} y2={top + vertexEdit.points[1].y * scale} />
                  <line x1={left + vertexEdit.points[3].x * scale} y1={top + vertexEdit.points[3].y * scale}
                    x2={left + vertexEdit.points[2].x * scale} y2={top + vertexEdit.points[2].y * scale} />
                </>
              )}
            </svg>
            {vertexEdit.points.map((q, i) => (
              <i key={i} title={vertexEdit.control[i] ? '拖拽控制点' : '拖拽顶点'}
                className={'vertex-handle' + (vertexEdit.control[i] ? ' control' : '')}
                style={{ left: left + q.x * scale, top: top + q.y * scale }} />
            ))}
          </>
        )}
        {box && (
          <>
            <div ref={selBox} className="selection" style={{ left: bx - 4, top: by - 4, width: bw + 8, height: bh + 8 }}>
              <i className="handle-resize" />
              <i className="handle-stem" />
              <i className="handle-rotate" title="拖拽旋转" />
            </div>
            {!dragging && (
            <div
              className="sel-menu"
              style={{
                left: clamp(bx, 4, Math.max(4, displaySize.w - 420)),
                // 旋转手柄在选框上方（约 by-46..by-24）；菜单底边锚在 by-58，
                // 与手柄留 12px 间距，菜单多高都不遮挡。靠顶部时翻到选框下方。
                ...(by >= 116
                  ? { top: by - 58, transform: 'translateY(-100%)' }
                  : { top: clamp(by + bh + 14, 4, Math.max(4, displaySize.h - 56)) }),
              }}
              onPointerDown={(e) => e.stopPropagation()}
              onPointerUp={(e) => e.stopPropagation()}
            >
              {editable && <button title="编辑（双击元素也可）" onClick={() => p.editItem(chosen[0])}><Pencil size={17} /></button>}
              <button title="复制 Ctrl+D" onClick={() => {
                const copies = chosen.map((i) => cloneItem(i))
                commit([...items, ...copies]); p.select(copies.map((i) => i.id))
              }}><Copy size={17} /></button>
              <button title="逆时针旋转 15°" onClick={() => {
                if (!box) return
                const center = pt(box.x + box.w / 2, box.y + box.h / 2)
                const rotated = new Map(rotateItems(chosen, center, -Math.PI / 12).map((i) => [i.id, i]))
                commit(items.map((i) => rotated.get(i.id) ?? i))
              }}><RotateCcw size={17} /></button>
              <button title="顺时针旋转 15°" onClick={() => {
                if (!box) return
                const center = pt(box.x + box.w / 2, box.y + box.h / 2)
                const rotated = new Map(rotateItems(chosen, center, Math.PI / 12).map((i) => [i.id, i]))
                commit(items.map((i) => rotated.get(i.id) ?? i))
              }}><RotateCw size={17} /></button>
              <span className="sel-colors">
                {COLORS.slice(0, 6).map((color) => (
                  <button key={color} title="改色" style={{ background: color }}
                    onClick={() => commit(items.map((i) => (selection.includes(i.id) ? recolorItem(i, color) : i)))} />
                ))}
              </span>
              <button title="删除 Delete" onClick={() => { commit(items.filter((i) => !selection.includes(i.id))); p.select([]) }}>
                <Trash2 size={17} />
              </button>
            </div>
            )}
          </>
        )}
        {shot && (
          <div
            className="shot-menu"
            style={{
              left: clamp(left + shot.x * scale, 4, Math.max(4, displaySize.w - 330)),
              top: top + (shot.y + shot.h) * scale + 10 < displaySize.h - 56
                ? top + (shot.y + shot.h) * scale + 10
                : Math.max(4, top + shot.y * scale - 58),
            }}
            onPointerDown={(e) => e.stopPropagation()}
            onPointerUp={(e) => e.stopPropagation()}
          >
            {([['copy', '复制到剪贴板'], ['newPage', '插入到新页'], ['thisPage', '插入到本页']] as const).map(([action, label]) => (
              <button key={action} onClick={() => {
                const rect = shot
                setShot(null); clearOverlay()
                p.onScreenshot?.(action, rect, p.sheetIndex)
              }}>{label}</button>
            ))}
            <button className="shot-cancel" title="取消 Esc"
              onClick={() => { setShot(null); clearOverlay() }}>取消</button>
          </div>
        )}
        {error && <span className="board-error">{error}</span>}
      </div>
      {!p.flow && (
      <div className="board-bottom">
        {p.toolbar}
        <div className="zoom-controls">
          <button title="缩小" onClick={() => magnify(zoom / 1.2)}><Minus size={17} /></button>
          <button title="适合整页" className="ratio" onClick={() => setView(RESET)}>{Math.round(zoom * 100)}%</button>
          <button title="放大" onClick={() => magnify(zoom * 1.2)}><Plus size={17} /></button>
          <button title="适合宽度" onClick={() => setView({
            zoom: size.w / sheet.w / fit, x: 0,
            y: Math.max(0, ((size.w * sheet.h) / sheet.w - size.h) / 2),
          })}><MoveHorizontal size={17} /></button>
          <button title="适合整页" onClick={() => setView(RESET)}><Scan size={17} /></button>
        </div>
      </div>
      )}
    </div>
  )
}
