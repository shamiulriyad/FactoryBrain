// Copies the ONNX runtime (onnxruntime-web) from node_modules to public/ort,
// where the video test's web worker loads it. Called by next.config.mjs, so
// every way of building or starting the site has the files; they are not in git.

import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const FILES = [
  "ort.webgpu.min.mjs", "ort-wasm-simd-threaded.asyncify.mjs", "ort-wasm-simd-threaded.asyncify.wasm",
  "ort.wasm.min.mjs", "ort-wasm-simd-threaded.mjs", "ort-wasm-simd-threaded.wasm"
];

export function copyOrt() {
  const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
  const from = path.join(root, "node_modules/onnxruntime-web/dist"), to = path.join(root, "public/ort");
  fs.mkdirSync(to, { recursive: true });
  for (const f of FILES) {
    const src = path.join(from, f), dst = path.join(to, f);
    const s = fs.statSync(src), d = fs.statSync(dst, { throwIfNoEntry: false });
    if (d?.size !== s.size || d.mtimeMs < s.mtimeMs) fs.copyFileSync(src, dst);
  }
}
