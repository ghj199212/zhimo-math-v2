import { getDocument, GlobalWorkerOptions } from 'pdfjs-dist'
import workerUrl from 'pdfjs-dist/build/pdf.worker.min.mjs?url'
import { drawItems, drawPaper, drawSignature, pageCtx, prepareImages } from './paint'
import { isMarker, type Note, type Sheet } from './types'

GlobalWorkerOptions.workerSrc = workerUrl
const resources = new URL(import.meta.env.DEV ? '/node_modules/pdfjs-dist/' : './', document.baseURI).href

export type PdfSource = {
  count: number
  size(index: number): Promise<{ w: number; h: number }>
  render(index: number, canvas: HTMLCanvasElement, width: number): Promise<void>
  close(): void
}
export async function openPdf(bytes: Uint8Array): Promise<PdfSource> {
  const task = getDocument({
    data: new Uint8Array(bytes),
    cMapUrl: resources + 'cmaps/', cMapPacked: true,
    standardFontDataUrl: resources + 'standard_fonts/',
    wasmUrl: resources + 'wasm/', iccUrl: resources + 'iccs/',
    isEvalSupported: false,
  })
  const doc = await task.promise.catch(async (e) => {
    await task.destroy()
    if (e?.name === 'PasswordException') throw new Error('请使用无需密码即可打开的 PDF')
    if (e?.name === 'InvalidPDFException') throw new Error('PDF 文件无效或已损坏')
    throw e
  })
  // 渲染缓存：同页同宽度档只渲一次。无缝模式滚动时画板反复挂载/卸载，
  // 命中缓存直接贴图，不再走 pdf.js 重渲；并发同页请求也去重。
  const cache = new Map<string, Promise<HTMLCanvasElement>>()
  const renderPage = (index: number, bucket: number): Promise<HTMLCanvasElement> => {
    const key = index + ':' + bucket
    let hit = cache.get(key)
    if (!hit) {
      hit = (async () => {
        const page = await doc.getPage(index + 1)
        try {
          const vp = page.getViewport({ scale: bucket / page.getViewport({ scale: 1 }).width })
          const canvas = document.createElement('canvas')
          canvas.width = Math.max(1, Math.round(vp.width))
          canvas.height = Math.max(1, Math.round(vp.height))
          await page.render({ canvas, viewport: vp }).promise
          return canvas
        } finally { page.cleanup() }
      })()
      cache.set(key, hit)
      hit.catch(() => cache.delete(key))
      while (cache.size > 10) cache.delete(cache.keys().next().value as string)
    }
    return hit
  }
  return {
    count: doc.numPages,
    async size(index) {
      const page = await doc.getPage(index + 1)
      const vp = page.getViewport({ scale: 1 })
      return { w: vp.width, h: vp.height }
    },
    async render(index, canvas, width) {
      const bucket = Math.min(2560, Math.max(256, Math.ceil(width / 128) * 128))
      const src = await renderPage(index, bucket)
      canvas.width = Math.max(1, Math.round(width))
      canvas.height = Math.max(1, Math.round((width * src.height) / src.width))
      canvas.getContext('2d')!.drawImage(src, 0, 0, canvas.width, canvas.height)
    },
    close() { cache.clear(); void task.destroy() },
  }
}

// 把一页（背景 + 批注）画到离屏画布，供缩略图/PNG/导出复用。
export async function renderSheet(
  sheet: Sheet, pdf: PdfSource | undefined, width: number, layer: 'all' | 'ink' | 'marker' = 'all',
  author = '',
): Promise<HTMLCanvasElement> {
  const canvas = document.createElement('canvas')
  canvas.width = Math.max(1, Math.round(width))
  canvas.height = Math.max(1, Math.round((width * sheet.h) / sheet.w))
  const c = pageCtx(canvas, sheet)
  if (layer === 'all') {
    if (sheet.pdfIndex !== undefined && pdf) {
      const bg = document.createElement('canvas')
      await pdf.render(sheet.pdfIndex, bg, canvas.width)
      c.drawImage(bg, 0, 0, sheet.w, sheet.h)
    } else drawPaper(c, sheet)
  }
  await prepareImages(sheet.items)
  if (layer === 'all') {
    drawItems(c, sheet.items, 'marker')
    drawItems(c, sheet.items, 'normal')
  } else if (layer === 'marker') drawItems(c, sheet.items, 'marker')
  else drawItems(c, sheet.items, 'normal')
  if (layer !== 'marker') drawSignature(c, sheet, author)
  return canvas
}
const pngBytes = (canvas: HTMLCanvasElement) =>
  new Promise<ArrayBuffer>((resolve, reject) =>
    canvas.toBlob((b) => (b ? b.arrayBuffer().then(resolve) : reject(new Error('画布导出失败'))), 'image/png'))

// 导出 PDF：原 PDF 页复制后叠加批注层（荧光笔层用 Multiply 混合），空白页新生成。
export async function exportPdf(
  note: Note, pdf: PdfSource | undefined, original: Uint8Array | undefined,
  progress: (done: number, total: number) => void, author = '',
): Promise<Uint8Array> {
  const { PDFDocument, BlendMode } = await import('pdf-lib')
  const out = await PDFDocument.create()
  out.setTitle(note.title)
  if (author.trim()) out.setAuthor(author.trim())
  let copies: Awaited<ReturnType<typeof out.copyPages>> = []
  const indices = note.sheets.flatMap((s) => (s.pdfIndex === undefined ? [] : [s.pdfIndex]))
  if (indices.length) {
    if (!original) throw new Error('找不到原始 PDF')
    const src = await PDFDocument.load(original)
    copies = await out.copyPages(src, indices)
  }
  let copyIdx = 0
  for (const [i, sheet] of note.sheets.entries()) {
    const width = Math.min(2200, Math.round(sheet.w * 2.4))
    if (sheet.pdfIndex !== undefined) {
      const page = out.addPage(copies[copyIdx++])
      const { width: pw, height: ph } = page.getSize()
      for (const layer of ['marker', 'ink'] as const) {
        const has = sheet.items.some((it) => isMarker(it) === (layer === 'marker'))
        if (!has) continue
        const canvas = await renderSheet(sheet, pdf, width, layer, layer === 'ink' ? author : '')
        const img = await out.embedPng(await pngBytes(canvas))
        page.drawImage(img, {
          x: 0, y: 0, width: pw, height: ph,
          blendMode: layer === 'marker' ? BlendMode.Multiply : undefined,
        })
      }
    } else {
      const page = out.addPage([sheet.w, sheet.h])
      const canvas = await renderSheet(sheet, pdf, width, 'all', author)
      const img = await out.embedPng(await pngBytes(canvas))
      page.drawImage(img, { x: 0, y: 0, width: sheet.w, height: sheet.h })
    }
    progress(i + 1, note.sheets.length)
    if ((i + 1) % 4 === 0) await new Promise((r) => setTimeout(r, 0))
  }
  return out.save()
}
// 截图：复用 renderSheet 合成整页（PDF+批注+图形+文本），按框选区域裁剪。
// 分辨率 2x 以内（整页宽上限 2560），清晰且不超采样过头。
export async function captureRegion(
  sheet: Sheet, pdf: PdfSource | undefined,
  rect: { x: number; y: number; w: number; h: number }, author = '',
): Promise<HTMLCanvasElement> {
  const scale = Math.min(2, 2560 / sheet.w)
  const full = await renderSheet(sheet, pdf, sheet.w * scale, 'all', author)
  const out = document.createElement('canvas')
  out.width = Math.max(1, Math.round(rect.w * scale))
  out.height = Math.max(1, Math.round(rect.h * scale))
  out.getContext('2d')!.drawImage(
    full, rect.x * scale, rect.y * scale, rect.w * scale, rect.h * scale,
    0, 0, out.width, out.height,
  )
  return out
}
export async function exportPng(sheet: Sheet, pdf: PdfSource | undefined, author = ''): Promise<Uint8Array> {
  const canvas = await renderSheet(sheet, pdf, Math.min(3200, Math.round(sheet.w * 2.6)), 'all', author)
  return new Uint8Array(await pngBytes(canvas))
}
