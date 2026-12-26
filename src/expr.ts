// 安全表达式解析器：递归下降，无 eval。支持 + - * / ^ 括号、隐式乘法、
// 常用函数与常数 pi/e，变量 x。解析失败抛中文错误。
type Tok = { t: 'num' | 'id' | 'op' | 'end'; v: string; n?: number }
const FUNCS: Record<string, (a: number) => number> = {
  sin: Math.sin, cos: Math.cos, tan: Math.tan,
  asin: Math.asin, acos: Math.acos, atan: Math.atan,
  sinh: Math.sinh, cosh: Math.cosh, tanh: Math.tanh,
  ln: Math.log, log: Math.log10, log2: Math.log2, log10: Math.log10,
  sqrt: Math.sqrt, abs: Math.abs, exp: Math.exp,
  floor: Math.floor, ceil: Math.ceil, round: Math.round,
}
function tokenize(src: string): Tok[] {
  const s = src.replace(/π/g, 'pi').replace(/×/g, '*').replace(/÷/g, '/').replace(/−/g, '-')
  const toks: Tok[] = []
  let i = 0
  while (i < s.length) {
    const c = s[i]
    if (/\s/.test(c)) { i++; continue }
    if (/[0-9.]/.test(c)) {
      let j = i
      while (j < s.length && /[0-9.]/.test(s[j])) j++
      const text = s.slice(i, j)
      const n = Number(text)
      if (!Number.isFinite(n)) throw new Error('数字格式不正确：' + text)
      toks.push({ t: 'num', v: text, n }); i = j; continue
    }
    if (/[a-zA-Z]/.test(c)) {
      let j = i
      while (j < s.length && /[a-zA-Z0-9]/.test(s[j])) j++
      toks.push({ t: 'id', v: s.slice(i, j).toLowerCase() }); i = j; continue
    }
    if ('+-*/^(),'.includes(c)) { toks.push({ t: 'op', v: c }); i++; continue }
    throw new Error('不支持的字符：' + c)
  }
  toks.push({ t: 'end', v: '' })
  return toks
}

export type Compiled = { eval: (x: number) => number; source: string }
export function compile(src: string): Compiled {
  const toks = tokenize(src)
  let pos = 0
  const peek = () => toks[pos]
  const next = () => toks[pos++]
  const expect = (v: string) => {
    if (next().v !== v) throw new Error('缺少 ' + v)
  }
  type Fn = (x: number) => number
  function parseExpr(): Fn {
    let left = parseTerm()
    while (peek().v === '+' || peek().v === '-') {
      const op = next().v; const right = parseTerm(); const l = left
      left = op === '+' ? (x) => l(x) + right(x) : (x) => l(x) - right(x)
    }
    return left
  }
  function startsAtom(t: Tok) {
    return t.t === 'num' || t.t === 'id' || t.v === '('
  }
  function parseTerm(): Fn {
    let left = parseFactor()
    for (;;) {
      if (peek().v === '*' || peek().v === '/') {
        const op = next().v; const right = parseFactor(); const l = left
        left = op === '*' ? (x) => l(x) * right(x) : (x) => l(x) / right(x)
      } else if (startsAtom(peek())) {
        const right = parseFactor(); const l = left
        left = (x) => l(x) * right(x)
      } else return left
    }
  }
  function parseFactor(): Fn {
    if (peek().v === '-') { next(); const f = parseFactor(); return (x) => -f(x) }
    if (peek().v === '+') { next(); return parseFactor() }
    const base = parseAtom()
    if (peek().v === '^') {
      next(); const exp = parseFactor()
      return (x) => Math.pow(base(x), exp(x))
    }
    return base
  }
  function parseAtom(): Fn {
    const t = next()
    if (t.t === 'num') { const n = t.n!; return () => n }
    if (t.v === '(') { const f = parseExpr(); expect(')'); return f }
    if (t.t === 'id') {
      if (t.v === 'x') return (x) => x
      if (t.v === 'pi') return () => Math.PI
      if (t.v === 'e') return () => Math.E
      const fn = FUNCS[t.v]
      if (fn) {
        if (peek().v === '(') { next(); const arg = parseExpr(); expect(')'); return (x) => fn(arg(x)) }
        const arg = parseAtom(); return (x) => fn(arg(x))
      }
      throw new Error('未知名称：' + t.v)
    }
    throw new Error('表达式不完整')
  }
  const f = parseExpr()
  if (peek().t !== 'end') throw new Error('表达式有多余内容：' + peek().v)
  return { eval: f, source: src }
}
export function tryCompile(src: string): { fn?: Compiled; error?: string } {
  try { return { fn: compile(src) } } catch (e) { return { error: e instanceof Error ? e.message : String(e) } }
}
// 扫描 + 二分求零点（区间内），忽略不连续跳变。
export function findRoots(f: (x: number) => number, xMin: number, xMax: number): number[] {
  const roots: number[] = []
  const N = 800
  let px = xMin, py = f(px)
  for (let i = 1; i <= N; i++) {
    const x = xMin + ((xMax - xMin) * i) / N
    const y = f(x)
    if (Number.isFinite(py) && Number.isFinite(y)) {
      if (py === 0) roots.push(px)
      else if (py * y < 0 && Math.abs(y - py) < 1e4) {
        let a = px, b = x, fa = py
        for (let k = 0; k < 60; k++) {
          const m = (a + b) / 2, fm = f(m)
          if (!Number.isFinite(fm)) break
          if (fa * fm <= 0) b = m; else { a = m; fa = fm }
        }
        roots.push((a + b) / 2)
      }
    }
    px = x; py = y
  }
  return roots.filter((r, i) => i === 0 || Math.abs(r - roots[i - 1]) > (xMax - xMin) / 200)
}
