import { dist } from './paint'
import { pt, type Ink, type Item, type Point, type ShapeKind } from './types'

// 手写修正：停笔约 0.4s 或抬笔时一次性识别。
// 判定刻意放宽（用户要求）：宁可多修正、误判可撤销，也不要修正不了。
// 保护文字笔画：包围盒最大边 < 60pt 的小笔画不修正。
// 支持：直线 / 向量箭头 / 任意三角形 / 矩形 / 圆与椭圆 / 抛物线 /
// 正弦线 / 余弦线 / 圆弧 / 贝塞尔与光滑曲线。

type Candidate = { score: number; item: Item }

function bbox(pts: Point[]) {
  let l = Infinity, t = Infinity, r = -Infinity, b = -Infinity
  for (const p of pts) {
    l = Math.min(l, p.x); t = Math.min(t, p.y); r = Math.max(r, p.x); b = Math.max(b, p.y)
  }
  return { l, t, r, b, w: r - l, h: b - t }
}
function pathLength(pts: Point[]) {
  let n = 0
  for (let i = 1; i < pts.length; i++) n += dist(pts[i - 1], pts[i])
  return n
}
// 去重 + 轻平滑（保端点），再按弧长抽稀到至多 240 点，拟合更稳也更快。
function prepare(raw: Point[]): Point[] {
  const pts: Point[] = []
  for (const p of raw) {
    if (!Number.isFinite(p.x) || !Number.isFinite(p.y)) continue
    if (!pts.length || dist(pts[pts.length - 1], p) > 0.4) pts.push(pt(p.x, p.y))
  }
  if (pts.length < 3) return pts
  let cur = pts
  for (let pass = 0; pass < 2; pass++) {
    const next = cur.map((p, i) => {
      if (i === 0 || i === cur.length - 1) return p
      const a = cur[i - 1], b = cur[i + 1]
      return pt((a.x + p.x * 2 + b.x) / 4, (a.y + p.y * 2 + b.y) / 4)
    })
    cur = next
  }
  const total = pathLength(cur)
  const maxPts = 240
  if (cur.length <= maxPts || total <= 0) return cur
  const step = total / (maxPts - 1)
  const out: Point[] = [cur[0]]
  let acc = 0
  for (let i = 1; i < cur.length; i++) {
    acc += dist(cur[i - 1], cur[i])
    if (acc >= step) { out.push(cur[i]); acc = 0 }
  }
  if (out[out.length - 1] !== cur[cur.length - 1]) out.push(cur[cur.length - 1])
  return out
}
// Ramer–Douglas–Peucker 简化，用于找角点。
function simplify(pts: Point[], eps: number): Point[] {
  if (pts.length < 3) return pts.slice()
  const keep = new Array<boolean>(pts.length).fill(false)
  keep[0] = keep[pts.length - 1] = true
  const stack: [number, number][] = [[0, pts.length - 1]]
  while (stack.length) {
    const [a, b] = stack.pop()!
    const A = pts[a], B = pts[b]
    const len = Math.max(1e-9, dist(A, B))
    let far = -1, farD = eps
    for (let i = a + 1; i < b; i++) {
      const d = Math.abs((pts[i].x - A.x) * (B.y - A.y) - (pts[i].y - A.y) * (B.x - A.x)) / len
      if (d > farD) { farD = d; far = i }
    }
    if (far > 0) { keep[far] = true; stack.push([a, far], [far, b]) }
  }
  return pts.filter((_, i) => keep[i])
}
function segDist(p: Point, a: Point, b: Point) {
  const dx = b.x - a.x, dy = b.y - a.y
  const len2 = dx * dx + dy * dy
  const t = len2 ? Math.max(0, Math.min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / len2)) : 0
  return Math.hypot(p.x - a.x - dx * t, p.y - a.y - dy * t)
}
function rmsDevFromPolyline(pts: Point[], poly: Point[], closed: boolean) {
  let sum = 0
  const n = closed ? poly.length : poly.length - 1
  for (const p of pts) {
    let best = Infinity
    for (let i = 0; i < n; i++) best = Math.min(best, segDist(p, poly[i], poly[(i + 1) % poly.length]))
    sum += best * best
  }
  return Math.sqrt(sum / Math.max(1, pts.length))
}
function rmsDevFromLine(pts: Point[], a: Point, b: Point) {
  const len = Math.max(1e-9, dist(a, b))
  let sum = 0
  for (const p of pts) {
    const d = Math.abs((p.x - a.x) * (b.y - a.y) - (p.y - a.y) * (b.x - a.x)) / len
    sum += d * d
  }
  return Math.sqrt(sum / Math.max(1, pts.length))
}
// 解 3x3 线性方程组（高斯消元），奇异返回 null
function solve3(m: number[][], v: number[]): number[] | null {
  const a = m.map((row, i) => [...row, v[i]])
  for (let col = 0; col < 3; col++) {
    let piv = col
    for (let r = col + 1; r < 3; r++) if (Math.abs(a[r][col]) > Math.abs(a[piv][col])) piv = r
    if (Math.abs(a[piv][col]) < 1e-12) return null
    ;[a[col], a[piv]] = [a[piv], a[col]]
    for (let r = 0; r < 3; r++) {
      if (r === col) continue
      const f = a[r][col] / a[col][col]
      for (let c = col; c < 4; c++) a[r][c] -= f * a[col][c]
    }
  }
  return [a[0][3] / a[0][0], a[1][3] / a[1][1], a[2][3] / a[2][2]]
}
// 最小二乘拟合 y ≈ c0·f0 + c1·f1 + c2，返回系数与 RMS 残差
function fit3(xs: number[], ys: number[], f0: (x: number) => number, f1: (x: number) => number) {
  let s00 = 0, s01 = 0, s02 = 0, s11 = 0, s12 = 0, s22 = 0, t0 = 0, t1 = 0, t2 = 0
  for (let i = 0; i < xs.length; i++) {
    const a = f0(xs[i]), b = f1(xs[i]), y = ys[i]
    s00 += a * a; s01 += a * b; s02 += a; s11 += b * b; s12 += b; s22 += 1
    t0 += a * y; t1 += b * y; t2 += y
  }
  const sol = solve3([[s00, s01, s02], [s01, s11, s12], [s02, s12, s22]], [t0, t1, t2])
  if (!sol) return null
  let sum = 0
  for (let i = 0; i < xs.length; i++) {
    const d = ys[i] - (sol[0] * f0(xs[i]) + sol[1] * f1(xs[i]) + sol[2])
    sum += d * d
  }
  return { coef: sol, rms: Math.sqrt(sum / xs.length) }
}

export function recognize(ink: Ink): Item | null {
  const pts = prepare(ink.points)
  if (pts.length < 4) return null
  const start = pts[0], end = pts[pts.length - 1]
  const box = bbox(pts)
  const { w, h } = box
  const diag = Math.max(1, Math.hypot(w, h))
  // 小字保护：写字笔画不修正
  if (Math.max(w, h) < 60) return null
  const length = pathLength(pts)
  if (length < 55) return null
  const chord = dist(start, end)
  const closedish = chord < diag * 0.5
  const style = ink.style
  const mk = (shape: ShapeKind, a: Point, b: Point, vertices?: Point[]): Item => ({
    id: ink.id, kind: 'shape', shape, a, b, style, vertices,
    marker: ink.pen === 'highlighter' || undefined,
  })
  const boxA = pt(box.l, box.t), boxB = pt(box.r, box.b)
  const candidates: Candidate[] = []
  const add = (score: number, item: Item) => candidates.push({ score, item })

  let area = 0
  for (let i = 1; i < pts.length; i++) area += pts[i - 1].x * pts[i].y - pts[i].x * pts[i - 1].y
  const fill = Math.abs(area / 2) / Math.max(1, w * h)

  // ---- 闭合图形：任意三角形 / 矩形 / 圆与椭圆 ----
  if (closedish) {
    const simple = simplify(pts, Math.max(2, diag * 0.022))
    const corners: Point[] = []
    for (const p of simple) {
      const near = corners.findIndex((q) => dist(q, p) < diag * 0.07)
      if (near < 0) corners.push(p)
    }
    if (corners.length > 1 && dist(corners[0], corners[corners.length - 1]) < diag * 0.1)
      corners.pop()
    // 去掉近共线点（转角太小不算顶点）
    const sharp = corners.filter((p, i) => {
      if (corners.length < 4) return true
      const a = corners[(i + corners.length - 1) % corners.length]
      const b = corners[(i + 1) % corners.length]
      const v1 = pt(p.x - a.x, p.y - a.y), v2 = pt(b.x - p.x, b.y - p.y)
      const cos = (v1.x * v2.x + v1.y * v2.y) /
        Math.max(1e-9, Math.hypot(v1.x, v1.y) * Math.hypot(v2.x, v2.y))
      return cos < 0.92
    })
    // 任意三角形：3~6 个角点里选最佳三顶点（保留实际顶点位置）
    if (sharp.length >= 3 && sharp.length <= 6 && fill > 0.1) {
      let best: { dev: number; tri: Point[] } | null = null
      const n = sharp.length
      for (let i = 0; i < n; i++) for (let j = i + 1; j < n; j++) for (let k = j + 1; k < n; k++) {
        const tri = [sharp[i], sharp[j], sharp[k]]
        const triArea = Math.abs(
          (tri[1].x - tri[0].x) * (tri[2].y - tri[0].y) -
          (tri[2].x - tri[0].x) * (tri[1].y - tri[0].y)) / 2
        if (triArea < w * h * 0.08) continue
        const dev = rmsDevFromPolyline(pts, tri, true)
        if (!best || dev < best.dev) best = { dev, tri }
      }
      if (best && best.dev < Math.max(9, diag * 0.085))
        add(best.dev / diag, mk('triangle', boxA, boxB, best.tri))
    }
    // 矩形：四角点（含旋转）或贴合包围盒
    if (sharp.length === 4 && fill > 0.5) {
      const dev = rmsDevFromPolyline(pts, sharp, true)
      if (dev < Math.max(9, diag * 0.085)) {
        const axisAligned = sharp.every((q) =>
          Math.min(Math.abs(q.x - box.l), Math.abs(q.x - box.r)) < diag * 0.09 &&
          Math.min(Math.abs(q.y - box.t), Math.abs(q.y - box.b)) < diag * 0.09)
        add(dev / diag, axisAligned ? mk('rect', boxA, boxB) : mk('rect', boxA, boxB, sharp))
      }
    }
    if (fill > 0.6) {
      const dev = rmsDevFromPolyline(pts,
        [pt(box.l, box.t), pt(box.r, box.t), pt(box.r, box.b), pt(box.l, box.b)], true)
      if (dev < Math.max(9, diag * 0.085)) add(dev / diag + 0.004, mk('rect', boxA, boxB))
    }
    // 圆/椭圆：归一化径向残差放宽
    if (fill > 0.34 && fill < 0.99 && w > 40 && h > 40) {
      const cx = (box.l + box.r) / 2, cy = (box.t + box.b) / 2
      let sum = 0
      for (const p of pts) {
        const q = Math.sqrt(((p.x - cx) / (w / 2)) ** 2 + ((p.y - cy) / (h / 2)) ** 2)
        sum += (q - 1) ** 2
      }
      const rms = Math.sqrt(sum / pts.length)
      if (rms < 0.24) add(rms * 0.45 + 0.006, mk('ellipse', boxA, boxB))
    }
  }

  // ---- 向量箭头：尖端为距起点最远点，其后回折画翼 ----
  {
    let tipIdx = 0, tipDist = 0
    pts.forEach((p) => { tipDist = Math.max(tipDist, dist(start, p)) })
    // 取首次到达尖端的位置（画翼时会再次回到尖端，不能把翼算进箭杆）
    tipIdx = pts.findIndex((p) => dist(start, p) >= tipDist * 0.97)
    if (tipIdx >= 3 && tipIdx < pts.length - 2 && tipDist > 55 && dist(end, pts[tipIdx]) > 12) {
      const tip = pts[tipIdx]
      const shaft = pts.slice(0, tipIdx + 1)
      const shaftDev = rmsDevFromLine(shaft, start, tip)
      let shaftMax = 0
      for (const p of shaft) shaftMax = Math.max(shaftMax, segDist(p, start, tip))
      const wingLen = pathLength(pts.slice(tipIdx))
      if (shaftDev < Math.max(9, tipDist * 0.09) &&
        shaftMax < Math.max(16, tipDist * 0.075) && wingLen < tipDist * 1.25)
        add(shaftDev / diag - 0.02, mk('arrow', start, tip))
    }
  }
  // ---- 直线 ----
  if (chord > 55 && length < chord * 1.5) {
    const dev = rmsDevFromLine(pts, start, end)
    if (dev < Math.max(8, chord * 0.08)) add(dev / diag, mk('line', start, end))
  }

  // ---- 正弦 / 余弦线：y = A·sin(ωx+φ)+c 网格搜 ω 后最小二乘 ----
  // 横向与纵向波形都试；多峰波形优先于抛物线/贝塞尔（分数加成）。
  for (const swap of [false, true]) {
    const X = (p: Point) => (swap ? p.y : p.x)
    const Y = (p: Point) => (swap ? p.x : p.y)
    const rangeX = swap ? h : w, rangeY = swap ? w : h
    if (rangeX < 95 || rangeY < 34 || rangeX < rangeY * 0.95) continue
    // 主方向应大体单调（波形是函数图象，不是乱画）
    let pos = 0, neg = 0
    for (let i = 1; i < pts.length; i++) {
      const d = X(pts[i]) - X(pts[i - 1])
      if (d > 0) pos += d; else neg -= d
    }
    if (Math.max(pos, neg) / Math.max(1, pos + neg) < 0.7) continue
    const x0 = Math.min(...pts.map(X))
    const xs = pts.map((p) => X(p) - x0), ys = pts.map(Y)
    let best: { rms: number; coef: number[]; omega: number; cycles: number } | null = null
    for (let cycles = 0.6; cycles <= 4.6; cycles += 0.05) {
      const omega = (2 * Math.PI * cycles) / rangeX
      const fit = fit3(xs, ys, (x) => Math.sin(omega * x), (x) => Math.cos(omega * x))
      if (!fit) continue
      const score = fit.rms + cycles * 0.35 // 周期越多越要扣分，防过拟合
      if (!best || score < best.rms + best.cycles * 0.35)
        best = { rms: fit.rms, coef: fit.coef, omega, cycles }
    }
    if (!best) continue
    const [cs, cc, c0] = best.coef
    const amp = Math.hypot(cs, cc)
    if (amp < Math.max(13, rangeY * 0.2)) continue
    if (best.rms > Math.max(13, amp * 0.45)) continue
    // 数波峰波谷：相对中线 c0 的极值个数
    let extrema = 0, lastSign = 0
    for (let i = 2; i < pts.length - 2; i++) {
      const d = Y(pts[i + 2]) - Y(pts[i - 2])
      const sign = Math.abs(d) < 0.6 ? 0 : Math.sign(d)
      if (sign && lastSign && sign !== lastSign && Math.abs(Y(pts[i]) - c0) > amp * 0.42) extrema++
      if (sign) lastSign = sign
    }
    if (extrema < 2) {
      // 一周期余弦只有一个波谷/波峰，与抛物线形状接近；靠端点斜率区分：
      // 余弦两端平坦，抛物线两端陡峭。
      const k = Math.max(2, Math.floor(pts.length * 0.08))
      const slope = (a: Point, b: Point) =>
        Math.abs(Y(b) - Y(a)) / Math.max(1, Math.abs(X(b) - X(a)))
      const endSlope = Math.max(
        slope(pts[0], pts[k]), slope(pts[pts.length - 1 - k], pts[pts.length - 1]))
      const flatEnds = endSlope < amp * best.omega * 0.6
      if (!(best.cycles >= 0.8 && best.rms < amp * 0.32 && flatEnds)) continue
    }
    // 起点在中线附近→正弦，起点在峰/谷→余弦
    const startVal = (Y(start) - c0) / amp
    const shape: ShapeKind = Math.abs(startVal) < 0.55 ? 'sine' : 'cosine'
    const sampled: Point[] = []
    const xa = X(start), xb = X(end)
    for (let i = 0; i <= 140; i++) {
      const x = xa + ((xb - xa) * i) / 140
      const y = cs * Math.sin(best.omega * (x - x0)) + cc * Math.cos(best.omega * (x - x0)) + c0
      sampled.push(swap ? pt(y, x) : pt(x, y))
    }
    const sb = bbox(sampled)
    add(best.rms / diag - 0.018,
      mk(shape, pt(sb.l, sb.t), pt(sb.r, sb.b), sampled))
  }

  // ---- 抛物线：归一化坐标二次拟合（横/竖两种开口） ----
  for (const swap of [false, true]) {
    const X = (p: Point) => (swap ? p.y : p.x)
    const Y = (p: Point) => (swap ? p.x : p.y)
    const rangeX = swap ? h : w, rangeY = swap ? w : h
    if (rangeX < 55 || rangeY < 26) continue
    const mid = (Math.min(...pts.map(X)) + Math.max(...pts.map(X))) / 2
    const half = rangeX / 2
    const us = pts.map((p) => (X(p) - mid) / half)
    const fit = fit3(us, pts.map(Y), (u) => u * u, (u) => u)
    if (!fit) continue
    const [alpha, beta] = fit.coef
    // 开口须明显：顶点到端点的落差占总高一定比例
    if (Math.abs(alpha) < rangeY * 0.16 || Math.abs(alpha) > rangeY * 2.6) continue
    const vertexU = -beta / (2 * alpha)
    if (vertexU < -1.4 || vertexU > 1.4) continue
    if (fit.rms > Math.max(12, diag * 0.09)) continue
    const sampled: Point[] = []
    const xa = X(start), xb = X(end)
    for (let i = 0; i <= 90; i++) {
      const x = xa + ((xb - xa) * i) / 90
      const u = (x - mid) / half
      const y = fit.coef[0] * u * u + fit.coef[1] * u + fit.coef[2]
      sampled.push(swap ? pt(y, x) : pt(x, y))
    }
    const sb = bbox(sampled)
    add(fit.rms / diag + 0.004, mk('parabola', pt(sb.l, sb.t), pt(sb.r, sb.b), sampled))
  }

  // ---- 圆弧：代数圆拟合（归一化坐标，数值更稳） ----
  {
    const cx0 = (box.l + box.r) / 2, cy0 = (box.t + box.b) / 2
    const s = Math.max(w, h) / 2
    const q = pts.map((p) => pt((p.x - cx0) / s, (p.y - cy0) / s))
    let sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0, sxz = 0, syz = 0, sz = 0
    for (const p of q) {
      const z = p.x * p.x + p.y * p.y
      sx += p.x; sy += p.y; sxx += p.x * p.x; syy += p.y * p.y; sxy += p.x * p.y
      sxz += p.x * z; syz += p.y * z; sz += z
    }
    const sol = solve3([[sxx, sxy, sx], [sxy, syy, sy], [sx, sy, q.length]], [sxz, syz, sz])
    if (sol) {
      const cx = cx0 + (sol[0] / 2) * s, cy = cy0 + (sol[1] / 2) * s
      const radius = Math.sqrt(Math.max(0, sol[2] + (sol[0] / 2) ** 2 + (sol[1] / 2) ** 2)) * s
      if (radius > diag * 0.16 && radius < diag * 3.2) {
        let sum = 0
        for (const p of pts) sum += (dist(p, pt(cx, cy)) - radius) ** 2
        const rms = Math.sqrt(sum / pts.length)
        const ang = (p: Point) => Math.atan2(p.y - cy, p.x - cx)
        let sweep = 0
        for (let i = 1; i < pts.length; i++) {
          let d = ang(pts[i]) - ang(pts[i - 1])
          while (d > Math.PI) d -= Math.PI * 2
          while (d < -Math.PI) d += Math.PI * 2
          sweep += d
        }
        if (rms < Math.max(11, diag * 0.09) && Math.abs(sweep) > 0.32 && Math.abs(sweep) < Math.PI * 1.92) {
          const midPt = pts[Math.floor(pts.length / 2)]
          add(rms / diag + 0.012,
            mk('circleArc', boxA, boxB, [pt(cx, cy), start, midPt, end]))
        }
      }
    }
  }

  // ---- 贝塞尔：弦长参数化三次拟合 ----
  if (!closedish && chord > 40) {
    const cum = [0]
    for (let i = 1; i < pts.length; i++) cum.push(cum[i - 1] + dist(pts[i - 1], pts[i]))
    const total = cum[cum.length - 1] || 1
    let a11 = 0, a12 = 0, a22 = 0, bx1 = 0, bx2 = 0, by1 = 0, by2 = 0
    pts.forEach((p, i) => {
      const u = cum[i] / total, v = 1 - u
      const b1 = 3 * v * v * u, b2 = 3 * v * u * u
      const rx = p.x - (v ** 3 * start.x + u ** 3 * end.x)
      const ry = p.y - (v ** 3 * start.y + u ** 3 * end.y)
      a11 += b1 * b1; a12 += b1 * b2; a22 += b2 * b2
      bx1 += b1 * rx; bx2 += b2 * rx; by1 += b1 * ry; by2 += b2 * ry
    })
    const det = a11 * a22 - a12 * a12
    if (Math.abs(det) > 1e-9) {
      const c1 = pt((bx1 * a22 - bx2 * a12) / det, (by1 * a22 - by2 * a12) / det)
      const c2 = pt((a11 * bx2 - a12 * bx1) / det, (a11 * by2 - a12 * by1) / det)
      let sum = 0
      pts.forEach((p, i) => {
        const u = cum[i] / total, v = 1 - u
        const x = v ** 3 * start.x + 3 * v * v * u * c1.x + 3 * v * u * u * c2.x + u ** 3 * end.x
        const y = v ** 3 * start.y + 3 * v * v * u * c1.y + 3 * v * u * u * c2.y + u ** 3 * end.y
        sum += (p.x - x) ** 2 + (p.y - y) ** 2
      })
      const rms = Math.sqrt(sum / pts.length)
      const bend = Math.max(dist(c1, start), dist(c2, end))
      if (rms < Math.max(11, diag * 0.09) && length > chord * 1.03 && bend > diag * 0.1)
        add(rms / diag + 0.03, mk('bezier', boxA, boxB, [start, c1, c2, end]))
    }
  }

  if (candidates.length) {
    candidates.sort((a, b) => a.score - b.score)
    return candidates[0].item
  }

  // ---- 光滑曲线兜底：没有标准图形命中时，顺滑的大曲线修正为平滑样条 ----
  // 用急转弯数与自交数挡住大字/乱画。
  if (length > 90 && length < Math.max(chord, diag) * 2.8) {
    let sharpTurns = 0
    const step = Math.max(1, Math.floor(pts.length / 60))
    let prevAngle: number | null = null
    for (let i = step; i < pts.length; i += step) {
      const a = pts[i - step], b = pts[i]
      if (dist(a, b) < 4) continue
      const angle = Math.atan2(b.y - a.y, b.x - a.x)
      if (prevAngle !== null) {
        let d = Math.abs(angle - prevAngle)
        if (d > Math.PI) d = Math.PI * 2 - d
        if (d > 1.25) sharpTurns++
      }
      prevAngle = angle
    }
    if (sharpTurns <= 2) {
      // Chaikin 切角平滑两轮，采样点存 vertices（>4 点时按折线绘制）
      let curve = pts
      for (let pass = 0; pass < 2; pass++) {
        const next: Point[] = [curve[0]]
        for (let i = 1; i < curve.length; i++) {
          const a = curve[i - 1], b = curve[i]
          next.push(pt(a.x * 0.75 + b.x * 0.25, a.y * 0.75 + b.y * 0.25))
          next.push(pt(a.x * 0.25 + b.x * 0.75, a.y * 0.25 + b.y * 0.75))
        }
        next.push(curve[curve.length - 1])
        curve = next
      }
      if (curve.length > 180) {
        const stride = Math.ceil(curve.length / 180)
        curve = curve.filter((_, i) => i % stride === 0 || i === curve.length - 1)
      }
      const cb = bbox(curve)
      return mk('bezier', pt(cb.l, cb.t), pt(cb.r, cb.b), curve)
    }
  }
  return null
}
