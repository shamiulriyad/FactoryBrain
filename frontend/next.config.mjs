import path from 'node:path';
import { fileURLToPath } from 'node:url';
import nextEnv from '@next/env';
import { copyOrt } from './scripts/copy-ort.mjs';

// The video test's detector runtime, served from public/ort.
copyOrt();

// One .env for the whole repo: load the repo-root .env* files (one level up
// from frontend/) instead of frontend/.env*. Next.js has already called
// loadEnvConfig(frontend/) and cached it by the time this file runs, so
// forceReload (4th arg) is needed. Values in the real process env still win.
//
// BUNONBRAIN_SKIP_ROOT_ENV=1 skips the repo-root .env entirely. The
// end-to-end harness (e2e/run-e2e.mjs) sets it so test builds are configured
// only by the variables it passes, never by a developer's real .env.
const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
if (process.env.BUNONBRAIN_SKIP_ROOT_ENV !== '1') {
  nextEnv.loadEnvConfig(repoRoot, process.env.NODE_ENV !== 'production', undefined, true);
}

// ── Security headers (every response) ──────────────────────────────────────
// - No other site may frame these pages (clickjacking on login and the app).
//   YouTube embeds INSIDE our pages are unaffected (frame-src is not limited).
// - Scripts only from this origin. 'unsafe-inline' stays: Next.js writes its
//   bootstrap and page data as inline scripts. 'unsafe-eval' only in `next dev`.
//   'wasm-unsafe-eval' lets the video test's detector run as WebAssembly; it
//   does not allow eval of JavaScript.
// - Images, styles, fonts and API calls (/api, /hubs, same origin) are not
//   limited here, so nothing that loads today is blocked.
// - Camera only for this origin (Camera AI uses the viewer's webcam); no
//   microphone, location, payment or USB. Sensors stay allowed for the YouTube
//   player's own permission list.
const isDev = process.env.NODE_ENV !== 'production';
const contentSecurityPolicy = [
  "frame-ancestors 'none'",
  "base-uri 'self'",
  "object-src 'none'",
  "form-action 'self'",
  `script-src 'self' 'unsafe-inline' 'wasm-unsafe-eval'${isDev ? " 'unsafe-eval'" : ''}`,
].join('; ');

const securityHeaders = [
  { key: 'Content-Security-Policy', value: contentSecurityPolicy },
  { key: 'X-Frame-Options', value: 'DENY' },
  { key: 'X-Content-Type-Options', value: 'nosniff' },
  { key: 'Referrer-Policy', value: 'strict-origin-when-cross-origin' },
  { key: 'Permissions-Policy', value: 'camera=(self), microphone=(), geolocation=(), payment=(), usb=()' },
];

/** @type {import('next').NextConfig} */
const nextConfig = {
  reactStrictMode: true,
  async headers() {
    return [{ source: '/:path*', headers: securityHeaders }];
  },
  // The new design was previewed at /v2; it is now the homepage.
  async redirects() {
    return [
      { source: '/v2', destination: '/', permanent: true },
      { source: '/v2/brand', destination: '/brand', permanent: true },
    ];
  },
  // NEXT_DIST_DIR lets the e2e harness build into its own (git-ignored)
  // folder instead of overwriting the .next a running `next start` serves.
  distDir: process.env.NEXT_DIST_DIR || ".next",
  // The app is self-contained in frontend/. Without this, Next 15.5 sees the
  // empty package-lock.json at the repo root and traces files from there.
  outputFileTracingRoot: path.dirname(fileURLToPath(import.meta.url)),
  experimental: {
    optimizePackageImports: ["lucide-react", "recharts"]
  },

  // ── Frontend ↔ ASP.NET Core bridge ──────────────────────────────────────────
  // Every /api/* request from client components is transparently proxied to
  // the .NET 10 backend. NO frontend code change is required.
  //
  // Override the backend URL via NEXT_PUBLIC_API_URL (preferred) or
  // DOTNET_API_URL (legacy fallback). Default: http://localhost:5000.
  //
  // Legacy Next.js App Router route handlers that previously resolved /api/*
  // live under src/_legacy_api/** (outside src/app, so Next.js never mounts
  // them as routes regardless of the leading underscore).
  //
  // Exception: three route handlers stay mounted under src/app/api/**
  // (settings/llm, rag/ingest, rag/reindex). Next.js resolves filesystem
  // routes before a plain-array rewrite, so these paths hit the local
  // handler first. That handler is a server-side proxy (src/lib/adminProxy.ts)
  // which forwards to the same .NET controller and attaches the server-only
  // ADMIN_API_TOKEN as X-Admin-Token — something the browser can't do
  // through this rewrite. The .NET backend remains the owner of these routes.
  async rewrites() {
    const target =
      process.env.NEXT_PUBLIC_API_URL ||
      process.env.DOTNET_API_URL ||
      'http://localhost:5000';
    return [
      {
        source: '/api/:path*',
        destination: `${target}/api/:path*`,
      },
      // SignalR hubs (/hubs/monitoring). If a proxy in between drops the
      // WebSocket upgrade, the client falls back to Server-Sent Events or
      // long polling automatically.
      {
        source: '/hubs/:path*',
        destination: `${target}/hubs/:path*`,
      },
    ];
  },
  // `src/services/rag/vector-store.ts` (and friends) lazy-resolves
  // `node:fs` / `node:path` / `node:crypto` only on the server. The RAG
  // index is never instantiated on the client, so the browser bundle
  // shouldn't try to resolve the node: schemes. We tell webpack to leave
  // them as external imports — at runtime the calls happen only on the
  // server where Node.js supplies the modules naturally.
  webpack: (config, { isServer }) => {
    if (!isServer) {
      // Client bundle: externalize any node: scheme imports so webpack
      // doesn't try to bundle them. They're never invoked client-side.
      const externals = Array.isArray(config.externals) ? config.externals : [config.externals];
      externals.push(({ request }, callback) => {
        if (typeof request === "string" && request.startsWith("node:")) {
          return callback(null, "commonjs " + request);
        }
        callback();
      });
      config.externals = externals;
    }
    return config;
  }
};

export default nextConfig;