import { fileURLToPath } from "node:url";
import adapter from "@sveltejs/adapter-static";
import { vitePreprocess } from "@sveltejs/vite-plugin-svelte";
import { sveltekit } from "@sveltejs/kit/vite";
import tailwindcss from "@tailwindcss/vite";
import { defineConfig } from "vite";

export default defineConfig({
  plugins: [
    tailwindcss(),
    sveltekit({
      preprocess: vitePreprocess(),
      compilerOptions: { runes: true },
      adapter: adapter({ fallback: "index.html", strict: false }),
    }),
  ],
  envPrefix: ["VITE_", "PUBLIC_API_URL"],
  resolve: { alias: { "$lib": fileURLToPath(new URL("./src/lib", import.meta.url)) } },
  server: {
    port: 5173,
    strictPort: false,
    hmr: {
      clientPort: 5173,
    },
    proxy: {
      "/api": {
        target: "http://localhost:8008",
        changeOrigin: true,
      },
      "/assets": {
        target: "http://localhost:8008",
        changeOrigin: true,
      },
    },
  },
  optimizeDeps: {
    exclude: ["jassub"],
  },
  ssr: {
    noExternal: [],
    external: ["jassub", "jsdom"],
  },
  define: {
    "process.env.PUBLIC_API_URL": JSON.stringify(""),
    "process.env.API_URL": JSON.stringify(""),
  },
});
