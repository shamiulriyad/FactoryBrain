/// <reference lib="webworker" />
// Runs the pose model off the page's main thread: WebGPU when the browser has
// it, otherwise the CPU (WebAssembly). The model and the runtime are files of
// this site (public/models, public/ort); no picture leaves the browser.

import type * as Ort from "onnxruntime-web";
import { GREY_H, GREY_W, INPUT_H, INPUT_W, decode, letterbox, prepare } from "./frame";
import type { Detection } from "./work";

export type ToWorker = { type: "load"; origin: string } | { type: "frame"; bitmap: ImageBitmap; t: number; reset: boolean };
export type FromWorker =
  | { type: "ready"; engine: "GPU" | "CPU" }
  | { type: "result"; t: number; ms: number; people: Detection[] }
  | { type: "error"; message: string; fatal: boolean };

const scope = self as unknown as DedicatedWorkerGlobalScope;
const post = (m: FromWorker) => scope.postMessage(m);

let ort: typeof Ort;
let session: Ort.InferenceSession | null = null;
const canvas = new OffscreenCanvas(INPUT_W, INPUT_H);
const ctx = canvas.getContext("2d", { willReadFrequently: true })!;
const input = new Float32Array(3 * INPUT_W * INPUT_H);
let grey = new Uint8Array(GREY_W * GREY_H);
let previous: Uint8Array | null = null;

async function open(origin: string, gpu: boolean) {
  ort = await import(/* webpackIgnore: true */ `${origin}/ort/${gpu ? "ort.webgpu.min.mjs" : "ort.wasm.min.mjs"}`);
  ort.env.wasm.wasmPaths = `${origin}/ort/`;
  ort.env.wasm.numThreads = scope.crossOriginIsolated ? Math.min(4, navigator.hardwareConcurrency || 1) : 1;
  const s = await ort.InferenceSession.create(`${origin}/models/yolo11n-pose-960x544.onnx`, { executionProviders: [gpu ? "webgpu" : "wasm"] });
  // A first run compiles the shaders and proves that the engine works here.
  const out = await s.run({ [s.inputNames[0]]: new ort.Tensor("float32", input, [1, 3, INPUT_H, INPUT_W]) });
  out[s.outputNames[0]].dispose();
  return s;
}

async function hasGpu() {
  const gpu = (navigator as { gpu?: { requestAdapter(): Promise<unknown> } }).gpu;
  try { return !!(gpu && (await gpu.requestAdapter())); } catch { return false; }
}

async function load(origin: string) {
  if (await hasGpu()) {
    try { session = await open(origin, true); return post({ type: "ready", engine: "GPU" }); } catch { /* use the CPU */ }
  }
  session = await open(origin, false);
  post({ type: "ready", engine: "CPU" });
}

async function frame(bitmap: ImageBitmap, t: number, reset: boolean) {
  if (!session) throw new Error("The model is not loaded.");
  const started = performance.now();
  const box = letterbox(bitmap.width, bitmap.height);
  ctx.fillStyle = "rgb(114,114,114)";
  ctx.fillRect(0, 0, INPUT_W, INPUT_H);
  ctx.drawImage(bitmap, box.x, box.y, box.w, box.h);
  bitmap.close();
  prepare(ctx.getImageData(0, 0, INPUT_W, INPUT_H).data, input, grey);
  if (reset) previous = null;
  const result = (await session.run({ [session.inputNames[0]]: new ort.Tensor("float32", input, [1, 3, INPUT_H, INPUT_W]) }))[session.outputNames[0]];
  const people = decode((await result.getData()) as Float32Array, result.dims[2], box, grey, previous);
  result.dispose();
  const spare: Uint8Array = previous ?? new Uint8Array(GREY_W * GREY_H);
  previous = grey;
  grey = spare as typeof grey;
  post({ type: "result", t, ms: Math.round(performance.now() - started), people });
}

scope.onmessage = (e: MessageEvent<ToWorker>) => {
  const m = e.data;
  const message = (x: unknown) => (x instanceof Error ? x.message : String(x));
  if (m.type === "load") load(m.origin).catch((x) => post({ type: "error", message: message(x), fatal: true }));
  else frame(m.bitmap, m.t, m.reset).catch((x) => post({ type: "error", message: message(x), fatal: false }));
};
