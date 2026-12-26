export type Point = { x: number; y: number }
export type Pen = 'ball' | 'fountain' | 'highlighter'
export type Dash = 'solid' | 'dash' | 'dot'
export type Style = { color: string; width: number; opacity: number; dash: Dash }
export type ShapeKind =
  | 'line' | 'arrow' | 'rect' | 'ellipse' | 'triangle' | 'rightTriangle' | 'diamond'
  | 'pentagon' | 'hexagon'
  | 'axes' | 'grid' | 'numberLine' | 'angle' | 'arc' | 'cube' | 'cylinder' | 'cone'
  | 'sphere' | 'pyramid' | 'sine' | 'cosine' | 'point'
  | 'bezier' | 'parabola' | 'circleArc'
export type Paper = 'plain' | 'ruled' | 'grid' | 'dots'

export type Ink = { id: string; kind: 'ink'; pen: Pen; points: Point[]; style: Style }
export type Shape = {
  id: string; kind: 'shape'; shape: ShapeKind; a: Point; b: Point
  style: Style; fill?: string; marker?: boolean
  // vertices: 任意三角形三顶点 / 贝塞尔控制点 [p0,c1,c2,p3]（>4 点为光滑曲线采样）/
  // 抛物线·正弦·余弦拟合采样点 / 圆弧 [圆心,起点,弧上点,终点] / 旋转矩形四顶点
  vertices?: Point[]
  rotation?: number
}
export type Graph = {
  id: string; kind: 'graph'; x: number; y: number; w: number; h: number
  expr: string; color: string; xMin: number; xMax: number; yMin: number; yMax: number
  showRoots: boolean; rotation?: number
}
export type TextBox = {
  id: string; kind: 'text'; x: number; y: number; w: number; h: number
  text: string; size: number; color: string; rotation?: number
}
export type ImageBox = { id: string; kind: 'image'; x: number; y: number; w: number; h: number; src: string; rotation?: number }
export type Tape = { id: string; kind: 'tape'; x: number; y: number; w: number; h: number; hidden: boolean; color: string; rotation?: number }
export type Item = Ink | Shape | Graph | TextBox | ImageBox | Tape

export type Sheet = {
  id: string; w: number; h: number; paper: Paper
  pdfIndex?: number; marked?: boolean; items: Item[]
}
export type Note = {
  id: string; title: string; folder: string; favorite: boolean; trashed: boolean
  created: number; updated: number; index: number; pdfId?: string; sheets: Sheet[]
}
export type NoteMeta = Omit<Note, 'sheets'> & { pages: number }

export type Tool = Pen | 'hand' | 'eraser' | 'select' | 'shape' | 'laser' | 'tape' | 'screenshot'
export const uid = (): string => crypto.randomUUID()
export const pt = (x: number, y: number): Point => ({ x, y })
export const clamp = (v: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, v))
export const isMarker = (i: Item) =>
  (i.kind === 'ink' && i.pen === 'highlighter') || (i.kind === 'shape' && !!i.marker)
export const COLORS = ['#1c2436', '#2464e9', '#ed4049', '#19a469', '#f49a23', '#9659e8', '#ffdb30', '#ffffff']
export function blankSheet(paper: Paper = 'grid', landscape = true): Sheet {
  return landscape
    ? { id: uid(), w: 1120, h: 760, paper, items: [] }
    : { id: uid(), w: 760, h: 1120, paper, items: [] }
}
export function createNote(title = '未命名笔记', folder = '我的讲义'): Note {
  const now = Date.now()
  return {
    id: uid(), title, folder, favorite: false, trashed: false,
    created: now, updated: now, index: 0, sheets: [blankSheet()],
  }
}
