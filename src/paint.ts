import { compile, findRoots } from './expr'
import {
  clamp, isMarker, pt, uid, type Graph, type Ink, type Item, type Point, type Shape, type Sheet, type Style,
} from './types'

type Ctx = CanvasRenderingContext2D
export const dist = (a: Point, b: Point) => Math.hypot(a.x - b.x, a.y - b.y)
const mix = (a: Point, b: Point, t: number) => pt(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t)

const images = new Map<string, HTMLImageElement>()
export async function prepareImages(items: Item[]) {
  await Promise.all(items.map(async (i) => {
    if (i.kind !== 'image') return
    let img = images.get(i.src)
    if (!img) { img = new Image(); img.src = i.src; images.set(i.src, img) }
    if (!img.complete || !img.naturalWidth) await img.decode().catch(() => {})
  }))
}

function dashPattern(style: Style): number[] {
  if (style.dash === 'dot') return [0.01, Math.max(3, style.width * 2.5)]
  if (style.dash === 'dash') return [Math.max(6, style.width * 3), Math.max(4, style.width * 2)]
  return []
}
function setup(c: Ctx, style: Style) {
  c.strokeStyle = c.fillStyle = style.color
  c.globalAlpha = Math.max(0, Math.min(1, style.opacity))
  c.lineWidth = style.width
  c.lineJoin = c.lineCap = 'round'
  c.setLineDash(dashPattern(style))
}

// 笔画绘制：钢笔用斜置椭圆笔尖（坐标变换），其余圆头平滑折线。
export function drawInk(c: Ctx, ink: Ink) {
  const { points, style, pen } = ink
  if (!points.length) return
  c.save()
  setup(c, style)
  if (pen === 'highlighter') c.globalCompositeOperation = 'multiply'
  const angle = pen === 'fountain' ? Math.PI / 4 : 0
  const aspect = pen === 'fountain' ? 0.72 : 1
  const cos = Math.cos(angle), sin = Math.sin(angle)
  if (pen === 'fountain') { c.rotate(angle); c.scale(1, aspect) }
  const u = (p: Point) => p.x * cos + p.y * sin
  const v = (p: Point) => (p.y * cos - p.x * sin) / aspect
  const first = points[0]
  c.beginPath()
  if (points.every((p) => p.x === first.x && p.y === first.y)) {
    c.arc(u(first), v(first), style.width / 2, 0, Math.PI * 2); c.fill(); c.restore(); return
  }
  c.moveTo(u(first), v(first))
  for (let i = 1; i < points.length - 1; i++) {
    const prev = points[i - 1], cur = points[i], next = points[i + 1]
    const before = dist(prev, cur), after = dist(cur, next)
    if (before > 8) { const s = mix(cur, prev, 4 / before); c.lineTo(u(s), v(s)) }
    const end = mix(cur, next, after > 8 ? 4 / after : 0.5)
    c.quadraticCurveTo(u(cur), v(cur), u(end), v(end))
  }
  const last = points[points.length - 1]
  c.lineTo(u(last), v(last))
  c.stroke()
  c.restore()
}

type Part = { points: Point[]; closed?: boolean; fill?: string; dash?: boolean; thin?: boolean }
function arcPts(cx: number, cy: number, rx: number, ry: number, a0 = 0, a1 = Math.PI * 2): Point[] {
  const n = Math.min(360, Math.max(12, Math.ceil(Math.abs(a1 - a0) * Math.sqrt(Math.max(rx, ry) * 2))))
  return Array.from({ length: n + 1 }, (_, i) => {
    const t = a0 + ((a1 - a0) * i) / n
    return pt(cx + rx * Math.cos(t), cy + ry * Math.sin(t))
  })
}
function shapeParts(s: Shape): { parts: Part[]; labels: { text: string; at: Point; size: number }[] } {
  const { a, b, style, fill, shape } = s
  const l = Math.min(a.x, b.x), r = Math.max(a.x, b.x), t = Math.min(a.y, b.y), bo = Math.max(a.y, b.y)
  const w = r - l, h = bo - t, cx = (l + r) / 2, cy = (t + bo) / 2
  const tl = pt(l, t), tr = pt(r, t), bl = pt(l, bo), br = pt(r, bo)
  const parts: Part[] = [], labels: { text: string; at: Point; size: number }[] = []
  const line = (points: Point[], extra: Partial<Part> = {}) => parts.push({ points, ...extra })
  const poly = (points: Point[]) => parts.push({ points, closed: true, fill })
  const arrow = (from: Point, to: Point) => {
    const len = dist(from, to); if (len < 1) return
    const head = Math.min(len * 0.28, Math.max(10, style.width * 4.5))
    const base = mix(to, from, head / len)
    const dx = (to.x - base.x) * 0.42, dy = (to.y - base.y) * 0.42
    line([from, base])
    parts.push({ points: [pt(base.x - dy, base.y + dx), to, pt(base.x + dy, base.y - dx)], closed: true, fill: style.color })
  }
  if (s.vertices && s.vertices.length >= 2) {
    if (shape === 'triangle' || shape === 'rect') { poly(s.vertices); return { parts, labels } }
    // 修正生成的采样曲线：抛物线/正弦/余弦/光滑曲线（bezier 存 >4 个采样点）
    if (shape === 'parabola' || shape === 'sine' || shape === 'cosine' ||
      (shape === 'bezier' && s.vertices.length > 4)) { line(s.vertices); return { parts, labels } }
    if (shape === 'circleArc' && s.vertices.length >= 4) {
      const [c0, p0, pm, p1] = s.vertices
      const radius = dist(c0, p0)
      const a0 = Math.atan2(p0.y - c0.y, p0.x - c0.x)
      const am = Math.atan2(pm.y - c0.y, pm.x - c0.x)
      const a1 = Math.atan2(p1.y - c0.y, p1.x - c0.x)
      const norm = (x: number) => ((x % (Math.PI * 2)) + Math.PI * 2) % (Math.PI * 2)
      const ccw = norm(am - a0) < norm(a1 - a0) || norm(a1 - a0) === 0
      const sweep = ccw ? norm(a1 - a0) : -norm(a0 - a1)
      line(arcPts(c0.x, c0.y, radius, radius, a0, a0 + sweep))
      return { parts, labels }
    }
    if (shape === 'bezier' && s.vertices.length >= 4) {
      const [p0, c1, c2, p3] = s.vertices
      const pts: Point[] = []
      for (let i = 0; i <= 60; i++) {
        const u = i / 60, v = 1 - u
        pts.push(pt(
          v ** 3 * p0.x + 3 * v * v * u * c1.x + 3 * v * u * u * c2.x + u ** 3 * p3.x,
          v ** 3 * p0.y + 3 * v * v * u * c1.y + 3 * v * u * u * c2.y + u ** 3 * p3.y,
        ))
      }
      line(pts); return { parts, labels }
    }
  }
  switch (shape) {
    case 'line': line([a, b]); break
    case 'arrow': arrow(a, b); break
    case 'point': parts.push({ points: arcPts(cx, cy, Math.min(w, h) / 2, Math.min(w, h) / 2), closed: true, fill: style.color }); break
    case 'rect': poly([tl, tr, br, bl]); break
    case 'ellipse': poly(arcPts(cx, cy, w / 2, h / 2)); break
    case 'triangle': poly([pt(cx, t), br, bl]); break
    case 'rightTriangle': {
      poly([tl, bl, br])
      const m = Math.min(Math.min(w, h) * 0.22, 26)
      line([pt(l, bo - m), pt(l + m, bo - m), pt(l + m, bo)])
      break
    }
    case 'diamond': poly([pt(cx, t), pt(r, cy), pt(cx, bo), pt(l, cy)]); break
    case 'arc': line(arcPts(cx, bo, w / 2, h, Math.PI, Math.PI * 2)); break
    case 'angle': {
      line([tr, bl, br])
      const rad = Math.min(Math.min(w, h) * 0.42, 60)
      line(arcPts(l, bo, rad, rad, -Math.atan2(h, w), 0))
      break
    }
    case 'axes': case 'grid': {
      if (shape === 'grid') {
        const step = Math.max(18, Math.max(w, h) / 14)
        for (let x = cx - Math.floor(w / 2 / step) * step; x <= r; x += step) line([pt(x, t), pt(x, bo)], { thin: true })
        for (let y = cy - Math.floor(h / 2 / step) * step; y <= bo; y += step) line([pt(l, y), pt(r, y)], { thin: true })
      }
      arrow(pt(l, cy), pt(r, cy)); arrow(pt(cx, bo), pt(cx, t))
      const size = Math.min(26, Math.max(14, Math.min(w, h) / 10))
      labels.push(
        { text: 'x', at: pt(r - size * 0.4, cy + size * 0.75), size },
        { text: 'y', at: pt(cx - size * 0.75, t + size * 0.5), size },
        { text: 'O', at: pt(cx - size * 0.7, cy + size * 0.75), size },
      )
      break
    }
    case 'numberLine': {
      arrow(pt(l, cy), pt(r, cy))
      const step = Math.max(28, w / 12), tick = Math.min(12, h / 3)
      let k = 0
      for (let x = cx; x <= r - 14; x += step, k++) {
        line([pt(x, cy - tick), pt(x, cy + tick)])
        labels.push({ text: String(k), at: pt(x, cy + tick + 16), size: 15 })
        if (k > 0 && cx - k * step >= l + 4) {
          line([pt(cx - k * step, cy - tick), pt(cx - k * step, cy + tick)])
          labels.push({ text: String(-k), at: pt(cx - k * step, cy + tick + 16), size: 15 })
        }
      }
      break
    }
    case 'cube': {
      const d = Math.min(w, h) * 0.26
      poly([bl, pt(l, t + d), pt(l + d, t), tr, pt(r, bo - d), pt(r - d, bo)])
      line([pt(l, t + d), pt(r - d, t + d), pt(r - d, bo)])
      line([pt(r - d, t + d), tr])
      line([pt(l + d, t), pt(l + d, bo - d), pt(r, bo - d)], { dash: true })
      line([bl, pt(l + d, bo - d)], { dash: true })
      break
    }
    case 'pyramid': {
      const apex = pt(cx, t), front = pt(r - w * 0.24, bo), rear = pt(l + w * 0.24, bo - h * 0.2)
      poly([bl, apex, pt(r, rear.y), front])
      // 教材画法：可见棱实线（左底边 bl-rear 是左前侧面的底边，可见）；
      // 隐藏棱虚线：后底边 rear-右后顶点、apex-rear。
      line([apex, front]); line([bl, rear])
      line([rear, pt(r, rear.y)], { dash: true }); line([apex, rear], { dash: true })
      break
    }
    case 'cone': case 'cylinder': {
      // 椭圆参数角：0..π 为前半弧（屏幕下方，可见实线），π..2π 为后半弧（被遮挡，虚线）。
      const ry = Math.min(w * 0.13, h * 0.18)
      const lowerFront = arcPts(cx, bo - ry, w / 2, ry, 0, Math.PI)
      const upper = shape === 'cone' ? [pt(cx, t)] : arcPts(cx, t + ry, w / 2, ry, Math.PI, Math.PI * 2)
      // 轮廓（填充）：圆锥两条母线 / 圆柱两条竖直母线 + 顶面后半弧 + 底面前半弧
      poly([...upper, ...lowerFront])
      // 底面后半弧被侧面遮挡：虚线（圆锥/圆柱相同）
      line(arcPts(cx, bo - ry, w / 2, ry, Math.PI, Math.PI * 2), { dash: true })
      // 圆柱顶面整圈可见：补顶面前半弧实线（旧版误画成虚线且缺底面虚线）
      if (shape === 'cylinder') line(arcPts(cx, t + ry, w / 2, ry, 0, Math.PI))
      break
    }
    case 'sphere': {
      poly(arcPts(cx, cy, w / 2, h / 2))
      line(arcPts(cx, cy, w / 2, h * 0.14, 0, Math.PI))
      line(arcPts(cx, cy, w / 2, h * 0.14, Math.PI, Math.PI * 2), { dash: true })
      break
    }
    case 'pentagon': case 'hexagon': {
      const sides = shape === 'pentagon' ? 5 : 6
      const corners = Array.from({ length: sides }, (_, i) => {
        const t = (2 * Math.PI * i) / sides - (sides === 5 ? Math.PI / 2 : 0)
        return pt(Math.cos(t), Math.sin(t))
      })
      const xs = corners.map((q) => q.x), ys = corners.map((q) => q.y)
      const x0 = Math.min(...xs), y0 = Math.min(...ys)
      poly(corners.map((q) => pt(l + ((q.x - x0) * w) / (Math.max(...xs) - x0),
        t + ((q.y - y0) * h) / (Math.max(...ys) - y0))))
      break
    }
    case 'parabola': {
      const pts: Point[] = []
      for (let i = 0; i <= 80; i++) {
        const u = (i / 80) * 2 - 1
        pts.push(pt(cx + (u * w) / 2, bo - u * u * h))
      }
      line(pts)
      break
    }
    case 'bezier': {
      const pts: Point[] = []
      const p0 = pt(l, bo), c1 = pt(l + w * 0.15, t), c2 = pt(r - w * 0.15, bo), p3 = pt(r, t)
      for (let i = 0; i <= 80; i++) {
        const u = i / 80, v = 1 - u
        pts.push(pt(
          v ** 3 * p0.x + 3 * v * v * u * c1.x + 3 * v * u * u * c2.x + u ** 3 * p3.x,
          v ** 3 * p0.y + 3 * v * v * u * c1.y + 3 * v * u * u * c2.y + u ** 3 * p3.y,
        ))
      }
      line(pts)
      break
    }
    case 'circleArc': line(arcPts(cx, cy, w / 2, h / 2, Math.PI * 0.15, Math.PI * 1.35)); break
    case 'sine': case 'cosine': {
      const pts: Point[] = []
      for (let i = 0; i <= 160; i++) {
        const x = l + (w * i) / 160
        const phase = (i / 160) * Math.PI * 4
        const y = cy - (shape === 'sine' ? Math.sin(phase) : Math.cos(phase)) * (h / 2)
        pts.push(pt(x, y))
      }
      line(pts)
      break
    }
  }
  return { parts, labels }
}
export function drawShape(c: Ctx, s: Shape) {
  c.save()
  setup(c, s.style)
  if (s.marker) c.globalCompositeOperation = 'multiply'
  if (s.rotation) {
    const cx = (s.a.x + s.b.x) / 2, cy = (s.a.y + s.b.y) / 2
    c.translate(cx, cy); c.rotate(s.rotation); c.translate(-cx, -cy)
  }
  if (s.shape === 'bezier' && s.vertices && s.vertices.length === 4) {
    const [p0, c1, c2, p3] = s.vertices
    c.beginPath(); c.moveTo(p0.x, p0.y)
    c.bezierCurveTo(c1.x, c1.y, c2.x, c2.y, p3.x, p3.y)
    c.stroke(); c.restore(); return
  }
  const { parts, labels } = shapeParts(s)
  const alpha = c.globalAlpha
  for (const part of parts) {
    if (part.points.length < 2) continue
    c.beginPath()
    c.moveTo(part.points[0].x, part.points[0].y)
    for (let i = 1; i < part.points.length; i++) c.lineTo(part.points[i].x, part.points[i].y)
    if (part.closed) c.closePath()
    c.lineWidth = part.thin ? Math.max(0.7, s.style.width * 0.45) : s.style.width
    c.globalAlpha = part.thin ? alpha * 0.25 : alpha
    c.setLineDash(part.dash ? [7, 5] : dashPattern(s.style))
    if (part.fill) { c.fillStyle = part.fill; c.fill() }
    c.strokeStyle = s.style.color
    c.stroke()
  }
  c.globalAlpha = alpha
  c.fillStyle = s.style.color
  c.textAlign = 'center'; c.textBaseline = 'middle'
  for (const label of labels) {
    c.font = `italic ${label.size}px "Cambria Math", "Times New Roman", serif`
    c.fillText(label.text, label.at.x, label.at.y)
  }
  c.restore()
}

export function drawGraph(c: Ctx, g: Graph) {
  c.save()
  c.beginPath(); c.rect(g.x, g.y, g.w, g.h); c.clip()
  c.fillStyle = '#ffffff'; c.fillRect(g.x, g.y, g.w, g.h)
  const { xMin, xMax, yMin, yMax } = g
  const X = (x: number) => g.x + ((x - xMin) / (xMax - xMin)) * g.w
  const Y = (y: number) => g.y + (1 - (y - yMin) / (yMax - yMin)) * g.h
  const niceStep = (range: number) => {
    const raw = range / 8, mag = Math.pow(10, Math.floor(Math.log10(raw)))
    for (const m of [1, 2, 5, 10]) if (raw <= m * mag) return m * mag
    return 10 * mag
  }
  const sx = niceStep(xMax - xMin), sy = niceStep(yMax - yMin)
  c.lineWidth = 1; c.strokeStyle = '#e3e9f4'; c.fillStyle = '#7a879e'
  c.font = '12px "Microsoft YaHei", sans-serif'; c.textAlign = 'center'; c.textBaseline = 'top'
  for (let x = Math.ceil(xMin / sx) * sx; x <= xMax; x += sx) {
    c.beginPath(); c.moveTo(X(x), g.y); c.lineTo(X(x), g.y + g.h); c.stroke()
    if (Math.abs(x) > 1e-9) c.fillText(String(+x.toFixed(4)), X(x), Y(0) + 3)
  }
  c.textAlign = 'right'; c.textBaseline = 'middle'
  for (let y = Math.ceil(yMin / sy) * sy; y <= yMax; y += sy) {
    c.beginPath(); c.moveTo(g.x, Y(y)); c.lineTo(g.x + g.w, Y(y)); c.stroke()
    if (Math.abs(y) > 1e-9) c.fillText(String(+y.toFixed(4)), X(0) - 4, Y(y))
  }
  c.strokeStyle = '#3c4a63'; c.lineWidth = 1.6
  c.beginPath(); c.moveTo(g.x, Y(0)); c.lineTo(g.x + g.w, Y(0)); c.stroke()
  c.beginPath(); c.moveTo(X(0), g.y); c.lineTo(X(0), g.y + g.h); c.stroke()
  c.fillStyle = '#3c4a63'; c.font = 'italic 14px "Cambria Math", serif'
  c.textAlign = 'right'; c.fillText('x', g.x + g.w - 4, Y(0) - 10)
  c.textAlign = 'left'; c.fillText('y', X(0) + 5, g.y + 8)
  let fn: ((x: number) => number) | null = null
  try { fn = compile(g.expr).eval } catch { fn = null }
  if (fn) {
    c.strokeStyle = g.color; c.lineWidth = 2.6; c.lineJoin = 'round'
    c.beginPath()
    let pen = false, prevY = NaN
    const N = 600
    for (let i = 0; i <= N; i++) {
      const x = xMin + ((xMax - xMin) * i) / N
      const y = fn(x)
      if (!Number.isFinite(y) || y < yMin - (yMax - yMin) || y > yMax + (yMax - yMin)) { pen = false; prevY = y; continue }
      if (pen && Math.abs(y - prevY) > (yMax - yMin) * 0.9) pen = false
      if (pen) c.lineTo(X(x), Y(y)); else { c.moveTo(X(x), Y(y)); pen = true }
      prevY = y
    }
    c.stroke()
    if (g.showRoots) {
      for (const root of findRoots(fn, xMin, xMax)) {
        c.beginPath(); c.arc(X(root), Y(0), 4.5, 0, Math.PI * 2)
        c.fillStyle = '#ed4049'; c.fill()
        c.fillStyle = '#b02a31'; c.font = '13px "Microsoft YaHei", sans-serif'
        c.textAlign = 'center'; c.textBaseline = 'bottom'
        c.fillText(String(+root.toFixed(3)), X(root), Y(0) - 7)
      }
    }
    c.fillStyle = g.color; c.font = '15px "Cambria Math", serif'
    c.textAlign = 'left'; c.textBaseline = 'top'
    c.fillText('y = ' + g.expr, g.x + 8, g.y + 6)
  } else {
    c.fillStyle = '#ed4049'; c.font = '15px "Microsoft YaHei", sans-serif'
    c.textAlign = 'center'; c.fillText('表达式有误，双击编辑', g.x + g.w / 2, g.y + g.h / 2)
  }
  c.restore()
  c.save(); c.strokeStyle = '#c9d4e8'; c.lineWidth = 1
  c.strokeRect(g.x, g.y, g.w, g.h); c.restore()
}

export function drawItem(c: Ctx, item: Item) {
  if (item.kind === 'ink') return drawInk(c, item)
  if (item.kind === 'shape') return drawShape(c, item)
  if (item.kind === 'graph') return drawGraph(c, item)
  c.save()
  if (item.rotation) {
    const cx = item.x + item.w / 2, cy = item.y + item.h / 2
    c.translate(cx, cy); c.rotate(item.rotation); c.translate(-cx, -cy)
  }
  if (item.kind === 'image') {
    const img = images.get(item.src)
    if (img?.naturalWidth) c.drawImage(img, item.x, item.y, item.w, item.h)
    else { c.strokeStyle = '#b9c6de'; c.strokeRect(item.x, item.y, item.w, item.h) }
  } else if (item.kind === 'text') {
    c.fillStyle = item.color
    c.font = `${item.size}px "Microsoft YaHei", sans-serif`
    c.textBaseline = 'top'
    item.text.split('\n').forEach((line, i) => c.fillText(line, item.x, item.y + i * item.size * 1.35, item.w))
  } else if (item.kind === 'tape') {
    c.beginPath(); c.roundRect(item.x, item.y, item.w, item.h, Math.min(7, item.h / 3))
    if (item.hidden) {
      c.fillStyle = item.color; c.fill(); c.clip()
      c.lineWidth = 6; c.strokeStyle = 'rgba(255,255,255,.18)'
      c.beginPath()
      for (let n = -item.h; n < item.w; n += 19) { c.moveTo(item.x + n, item.y); c.lineTo(item.x + n + item.h, item.y + item.h) }
      c.stroke()
    } else {
      c.setLineDash([6, 5]); c.lineWidth = 1.6; c.strokeStyle = item.color; c.stroke()
    }
  }
  c.restore()
}
export function drawItems(c: Ctx, items: Item[], layer: 'all' | 'marker' | 'normal' = 'all') {
  for (const i of items) {
    if (layer === 'marker' && !isMarker(i)) continue
    if (layer === 'normal' && isMarker(i)) continue
    if (i.kind !== 'tape') drawItem(c, i)
  }
  for (const i of items) if (i.kind === 'tape' && layer !== 'marker') drawItem(c, i)
}

export function drawPaper(c: Ctx, sheet: Sheet) {
  c.save()
  c.fillStyle = '#fff'; c.fillRect(0, 0, sheet.w, sheet.h)
  if (sheet.paper !== 'plain') {
    const step = sheet.w / 28
    c.strokeStyle = '#d7e2f2'; c.fillStyle = '#c3d2ea'; c.lineWidth = Math.max(0.7, sheet.w / 1400)
    c.beginPath()
    for (let y = step; y < sheet.h; y += step) {
      if (sheet.paper === 'dots') {
        for (let x = step; x < sheet.w; x += step) c.fillRect(x - 1.2, y - 1.2, 2.4, 2.4)
      } else { c.moveTo(0, y); c.lineTo(sheet.w, y) }
    }
    if (sheet.paper === 'grid') for (let x = step; x < sheet.w; x += step) { c.moveTo(x, 0); c.lineTo(x, sheet.h) }
    c.stroke()
  }
  c.restore()
}
export function pageCtx(canvas: HTMLCanvasElement, sheet: Sheet, clear = true): Ctx {
  const c = canvas.getContext('2d')!
  c.resetTransform()
  if (clear) c.clearRect(0, 0, canvas.width, canvas.height)
  c.scale(canvas.width / sheet.w, canvas.height / sheet.h)
  return c
}

// ---- 几何工具：包围盒 / 命中 / 变换 / 局部擦除 ----
export type Rect = { x: number; y: number; w: number; h: number }
export const rotatePoint = (p: Point, center: Point, angle: number): Point => {
  const cos = Math.cos(angle), sin = Math.sin(angle)
  const dx = p.x - center.x, dy = p.y - center.y
  return pt(center.x + dx * cos - dy * sin, center.y + dx * sin + dy * cos)
}
function rotatedBox(box: Rect, angle: number): Rect {
  const center = pt(box.x + box.w / 2, box.y + box.h / 2)
  const corners = [
    pt(box.x, box.y), pt(box.x + box.w, box.y),
    pt(box.x + box.w, box.y + box.h), pt(box.x, box.y + box.h),
  ].map((q) => rotatePoint(q, center, angle))
  const xs = corners.map((q) => q.x), ys = corners.map((q) => q.y)
  return {
    x: Math.min(...xs), y: Math.min(...ys),
    w: Math.max(...xs) - Math.min(...xs), h: Math.max(...ys) - Math.min(...ys),
  }
}
export function itemBox(i: Item): Rect {
  if (i.kind === 'ink') {
    let l = Infinity, t = Infinity, r = -Infinity, b = -Infinity
    for (const p of i.points) { l = Math.min(l, p.x); t = Math.min(t, p.y); r = Math.max(r, p.x); b = Math.max(b, p.y) }
    const pad = i.style.width / 2
    return { x: l - pad, y: t - pad, w: r - l + pad * 2, h: b - t + pad * 2 }
  }
  if (i.kind === 'shape') {
    if (i.vertices && i.shape !== 'circleArc' && !(i.shape === 'bezier' && i.vertices.length === 4)) {
      let l = Infinity, t = Infinity, r = -Infinity, b = -Infinity
      for (const q of i.vertices) { l = Math.min(l, q.x); t = Math.min(t, q.y); r = Math.max(r, q.x); b = Math.max(b, q.y) }
      return { x: l, y: t, w: r - l, h: b - t }
    }
    const box = {
      x: Math.min(i.a.x, i.b.x), y: Math.min(i.a.y, i.b.y),
      w: Math.abs(i.a.x - i.b.x), h: Math.abs(i.a.y - i.b.y),
    }
    return i.rotation ? rotatedBox(box, i.rotation) : box
  }
  const box = { x: i.x, y: i.y, w: i.w, h: i.h }
  return i.rotation ? rotatedBox(box, i.rotation) : box
}
export function groupBox(items: Item[]): Rect {
  const boxes = items.map(itemBox)
  const x = Math.min(...boxes.map((b) => b.x)), y = Math.min(...boxes.map((b) => b.y))
  return { x, y, w: Math.max(...boxes.map((b) => b.x + b.w)) - x, h: Math.max(...boxes.map((b) => b.y + b.h)) - y }
}
export const inRect = (r: Rect, p: Point, pad = 0) =>
  p.x >= r.x - pad && p.x <= r.x + r.w + pad && p.y >= r.y - pad && p.y <= r.y + r.h + pad
function nearSegment(a: Point, b: Point, p: Point, radius: number) {
  const dx = b.x - a.x, dy = b.y - a.y
  const len2 = dx * dx + dy * dy
  const t = len2 ? Math.max(0, Math.min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / len2)) : 0
  return Math.hypot(p.x - a.x - dx * t, p.y - a.y - dy * t) <= radius
}
export function hitItem(i: Item, p: Point, tol: number): boolean {
  if (i.kind === 'ink') {
    const radius = tol + i.style.width / 2
    if (i.points.length === 1) return dist(i.points[0], p) <= radius
    for (let k = 1; k < i.points.length; k++) if (nearSegment(i.points[k - 1], i.points[k], p, radius)) return true
    return false
  }
  if (i.kind === 'shape') {
    if (i.rotation) {
      const center = pt((i.a.x + i.b.x) / 2, (i.a.y + i.b.y) / 2)
      p = rotatePoint(p, center, -i.rotation)
    }
    const { parts } = shapeParts(i)
    const radius = tol + i.style.width / 2
    for (const part of parts) {
      for (let k = 1; k < part.points.length; k++)
        if (nearSegment(part.points[k - 1], part.points[k], p, radius)) return true
      if (part.closed && part.fill && inRect(itemBox(i), p, tol)) return true
    }
    return false
  }
  if (i.rotation) {
    const center = pt(i.x + i.w / 2, i.y + i.h / 2)
    p = rotatePoint(p, center, -i.rotation)
  }
  return inRect({ x: i.x, y: i.y, w: i.w, h: i.h }, p, tol)
}
export function transformItem(i: Item, dx: number, dy: number, scale = 1, base: Point = pt(0, 0)): Item {
  const mv = (p: Point) => pt(base.x + (p.x - base.x) * scale + dx, base.y + (p.y - base.y) * scale + dy)
  if (i.kind === 'ink') return { ...i, points: i.points.map(mv), style: { ...i.style, width: i.style.width * scale } }
  if (i.kind === 'shape') return {
    ...i, a: mv(i.a), b: mv(i.b),
    vertices: i.vertices?.map(mv),
    style: { ...i.style, width: i.style.width * scale },
  }
  const o = mv(pt(i.x, i.y))
  return { ...i, x: o.x, y: o.y, w: i.w * scale, h: i.h * scale }
}
export function recolorItem(i: Item, color: string): Item {
  if (i.kind === 'ink' || i.kind === 'shape') return { ...i, style: { ...i.style, color } }
  if (i.kind === 'graph' || i.kind === 'text' || i.kind === 'tape') return { ...i, color }
  return i
}
export function cloneItem(i: Item, dx = 24, dy = 24): Item {
  return { ...transformItem(i, dx, dy), id: uid() }
}
// 局部擦除：按采样点切分笔画（采样足够密时效果平滑）。
export function cutInk(ink: Ink, a: Point, b: Point, radius: number): Ink[] {
  const reach = radius + ink.style.width / 2
  const pieces: Ink[] = []
  let current: Point[] = []
  let changed = false
  const flush = () => {
    if (current.length > 1) pieces.push({ ...ink, id: pieces.length ? uid() : ink.id, points: current })
    else if (current.length === 1) pieces.push({ ...ink, id: pieces.length ? uid() : ink.id, points: current })
    current = []
  }
  for (const p of ink.points) {
    if (nearSegment(a, b, p, reach)) { changed = true; flush() }
    else current.push(p)
  }
  flush()
  return changed ? pieces : [ink]
}

// 绕选区中心旋转一组元素：笔迹/顶点烘焙坐标，图形与盒子元素累加 rotation。
export function rotateItems(items: Item[], center: Point, angle: number): Item[] {
  if (!angle) return items
  return items.map((i): Item => {
    if (i.kind === 'ink') return { ...i, points: i.points.map((q) => rotatePoint(q, center, angle)) }
    if (i.kind === 'shape') {
      if (i.vertices) {
        const vertices = i.vertices.map((q) => rotatePoint(q, center, angle))
        const a = rotatePoint(i.a, center, angle), b = rotatePoint(i.b, center, angle)
        return { ...i, a, b, vertices }
      }
      const c0 = pt((i.a.x + i.b.x) / 2, (i.a.y + i.b.y) / 2)
      const c1 = rotatePoint(c0, center, angle)
      const dx = c1.x - c0.x, dy = c1.y - c0.y
      return {
        ...i,
        a: pt(i.a.x + dx, i.a.y + dy), b: pt(i.b.x + dx, i.b.y + dy),
        rotation: (i.rotation ?? 0) + angle,
      }
    }
    const c0 = pt(i.x + i.w / 2, i.y + i.h / 2)
    const c1 = rotatePoint(c0, center, angle)
    return { ...i, x: i.x + c1.x - c0.x, y: i.y + c1.y - c0.y, rotation: (i.rotation ?? 0) + angle }
  })
}
// ---- 顶点编辑：贝塞尔拟合 / 可编辑点提取 / 应用编辑 ----
// 把采样光滑曲线（停顿修正生成的 >4 点 bezier）拟合为三次贝塞尔控制点 [p0,c1,c2,p3]。
// 端点固定，弦长参数化，c1/c2 线性最小二乘（2x2 正规方程）。
export function fitBezier(points: Point[]): Point[] {
  const p0 = points[0], p3 = points[points.length - 1]
  let us: number[] = [0]
  let total = 0
  for (let i = 1; i < points.length; i++) { total += dist(points[i - 1], points[i]); us.push(total) }
  if (total < 1e-6) return [p0, mix(p0, p3, 1 / 3), mix(p0, p3, 2 / 3), p3]
  us = us.map((u) => u / total)
  const solve = (params: number[]): Point[] | null => {
    let a11 = 0, a12 = 0, a22 = 0, bx1 = 0, bx2 = 0, by1 = 0, by2 = 0
    for (let i = 0; i < points.length; i++) {
      const u = params[i], v = 1 - u
      const w1 = 3 * v * v * u, w2 = 3 * v * u * u
      const rx = points[i].x - v ** 3 * p0.x - u ** 3 * p3.x
      const ry = points[i].y - v ** 3 * p0.y - u ** 3 * p3.y
      a11 += w1 * w1; a12 += w1 * w2; a22 += w2 * w2
      bx1 += w1 * rx; bx2 += w2 * rx; by1 += w1 * ry; by2 += w2 * ry
    }
    const det = a11 * a22 - a12 * a12
    if (Math.abs(det) < 1e-9) return null
    return [
      pt(p0.x, p0.y),
      pt((bx1 * a22 - bx2 * a12) / det, (by1 * a22 - by2 * a12) / det),
      pt((a11 * bx2 - a12 * bx1) / det, (a11 * by2 - a12 * by1) / det),
      pt(p3.x, p3.y),
    ]
  }
  let ctrl = solve(us)
  if (!ctrl) return [p0, mix(p0, p3, 1 / 3), mix(p0, p3, 2 / 3), p3]
  // Newton 重参数化多轮：把每个采样点的参数投影到当前曲线最近处再重拟合，
  // 否则弦长参数化会让拟合曲线偏离原采样曲线数像素。
  for (let round = 0; round < 12; round++) {
    const [q0, q1, q2, q3] = ctrl
    us = us.map((u, i) => {
      if (i === 0) return 0
      if (i === us.length - 1) return 1
      let t = u
      for (let k = 0; k < 4; k++) {
        const v = 1 - t
        const bx = v ** 3 * q0.x + 3 * v * v * t * q1.x + 3 * v * t * t * q2.x + t ** 3 * q3.x
        const by = v ** 3 * q0.y + 3 * v * v * t * q1.y + 3 * v * t * t * q2.y + t ** 3 * q3.y
        const dx = 3 * v * v * (q1.x - q0.x) + 6 * v * t * (q2.x - q1.x) + 3 * t * t * (q3.x - q2.x)
        const dy = 3 * v * v * (q1.y - q0.y) + 6 * v * t * (q2.y - q1.y) + 3 * t * t * (q3.y - q2.y)
        const ddx = 6 * v * (q2.x - 2 * q1.x + q0.x) + 6 * t * (q3.x - 2 * q2.x + q1.x)
        const ddy = 6 * v * (q2.y - 2 * q1.y + q0.y) + 6 * t * (q3.y - 2 * q2.y + q1.y)
        const ex = bx - points[i].x, ey = by - points[i].y
        const denom = dx * dx + dy * dy + ex * ddx + ey * ddy
        if (Math.abs(denom) < 1e-9) break
        t = clamp(t - (ex * dx + ey * dy) / denom, 0, 1)
      }
      return t
    })
    ctrl = solve(us) ?? ctrl
  }
  return ctrl
}
// 单选元素可拖拽的顶点（页面坐标）；control[i]=true 表示贝塞尔控制点（带辅助线）。
export function editablePoints(s: Shape): { points: Point[]; control: boolean[] } | null {
  const rotate = (pts: Point[]) => {
    if (!s.rotation) return pts
    const center = pt((s.a.x + s.b.x) / 2, (s.a.y + s.b.y) / 2)
    return pts.map((q) => rotatePoint(q, center, s.rotation!))
  }
  if (s.shape === 'bezier' && s.vertices && s.vertices.length >= 4) {
    const pts = s.vertices.length === 4 ? s.vertices.map((q) => pt(q.x, q.y)) : fitBezier(s.vertices)
    return { points: rotate(pts), control: [false, true, true, false] }
  }
  if (s.shape === 'triangle' && s.vertices && s.vertices.length === 3)
    return { points: rotate(s.vertices.map((q) => pt(q.x, q.y))), control: [false, false, false] }
  if (s.shape === 'triangle' || s.shape === 'rightTriangle') {
    const l = Math.min(s.a.x, s.b.x), r = Math.max(s.a.x, s.b.x)
    const t = Math.min(s.a.y, s.b.y), bo = Math.max(s.a.y, s.b.y)
    const pts = s.shape === 'triangle'
      ? [pt((l + r) / 2, t), pt(r, bo), pt(l, bo)]
      : [pt(l, t), pt(l, bo), pt(r, bo)]
    return { points: rotate(pts), control: [false, false, false] }
  }
  return null
}
// 把编辑后的顶点写回元素：统一转 vertices 存储、烘焙旋转、a/b 同步为包围盒。
export function applyVertexEdit(s: Shape, points: Point[]): Shape {
  const xs = points.map((q) => q.x), ys = points.map((q) => q.y)
  return {
    ...s,
    shape: s.shape === 'rightTriangle' ? 'triangle' : s.shape,
    vertices: points.map((q) => pt(q.x, q.y)),
    a: pt(Math.min(...xs), Math.min(...ys)),
    b: pt(Math.max(...xs), Math.max(...ys)),
    rotation: undefined,
  }
}
export function drawSignature(c: Ctx, sheet: Sheet, author: string) {
  if (!author.trim()) return
  const size = Math.min(sheet.w, sheet.h) / 46
  c.save()
  c.font = `500 ${size}px "Microsoft YaHei", sans-serif`
  c.fillStyle = 'rgba(99,117,148,.85)'
  c.textAlign = 'right'; c.textBaseline = 'bottom'
  c.fillText('作者  ' + author.trim(), sheet.w - size * 1.2, sheet.h - size * 0.7, sheet.w * 0.42)
  c.restore()
}
