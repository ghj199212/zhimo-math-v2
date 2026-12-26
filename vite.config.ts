import { cpSync } from 'node:fs'
import { resolve } from 'node:path'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// PDF.js 运行时按页面相对路径加载 cmaps/字体/wasm/icc，构建时复制到 dist 根目录。
export default defineConfig({
  base: './',
  clearScreen: false,
  server: { port: 5173, strictPort: true },
  plugins: [
    react(),
    {
      name: 'copy-pdfjs-resources',
      apply: 'build',
      closeBundle() {
        for (const dir of ['cmaps', 'standard_fonts', 'wasm', 'iccs']) {
          cpSync(resolve('node_modules/pdfjs-dist', dir), resolve('dist', dir), { recursive: true })
        }
      },
    },
  ],
})
