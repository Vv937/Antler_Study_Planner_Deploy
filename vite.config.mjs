import { defineConfig } from "vite";
import { resolve } from "node:path";

export default defineConfig({
  base: "/",
  build: {
    outDir: "wwwroot/ai",
    emptyOutDir: true,
    rollupOptions: {
      input: resolve("src/ai-assistant.js"),
      output: {
        entryFileNames: "ai-assistant.bundle.js",
        chunkFileNames: "chunks/[name]-[hash].js",
        assetFileNames: "assets/[name]-[hash][extname]"
      }
    }
  }
});
