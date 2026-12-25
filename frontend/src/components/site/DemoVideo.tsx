"use client";

import { useState } from "react";
import { Play } from "lucide-react";
import { LimeButton } from "@/components/v2/ui";

/**
 * The homepage demo video, in the dark/lime homepage style. Shows YouTube's
 * thumbnail with a play button and loads the player (youtube-nocookie.com)
 * only after a click, so the page stays fast and nothing is sent to YouTube
 * until the visitor asks for it. Without a video it shows a placeholder that
 * offers a live demo instead.
 */
export function DemoVideo({ videoId, title }: { videoId?: string | null; title?: string | null }) {
  const [playing, setPlaying] = useState(false);
  const label = title || "BunonBrain product demo";

  if (!videoId) {
    return (
      <div className="v2-grid relative flex aspect-video w-full flex-col items-center justify-center bg-site-alt px-6 text-center text-site-fg">
        <span aria-hidden className="v2-bg-lime inline-flex size-14 items-center justify-center">
          <Play size={22} className="ml-0.5" fill="currentColor" />
        </span>
        <p className="mt-6 text-[1.35rem] font-light">The demo video is on its way.</p>
        <p className="mt-2 max-w-[30rem] text-[0.95rem] text-site-fg/60">Until then, we&apos;ll walk you through BunonBrain live on a running garment plant.</p>
        <LimeButton href="/demo" className="mt-7">
          Request a live demo
        </LimeButton>
      </div>
    );
  }

  if (playing) {
    return (
      <div className="relative aspect-video w-full overflow-hidden bg-black">
        <iframe
          className="absolute inset-0 size-full"
          src={`https://www.youtube-nocookie.com/embed/${videoId}?autoplay=1&rel=0&modestbranding=1&playsinline=1`}
          title={label}
          allow="accelerometer; autoplay; clipboard-write; encrypted-media; gyroscope; picture-in-picture; web-share"
          referrerPolicy="strict-origin-when-cross-origin"
          allowFullScreen
        />
      </div>
    );
  }

  return (
    <button
      type="button"
      onClick={() => setPlaying(true)}
      aria-label={`Play video: ${label}`}
      className="group relative block aspect-video w-full overflow-hidden bg-black"
    >
      {/* YouTube's own thumbnail; next/image isn't configured for remote hosts. */}
      {/* eslint-disable-next-line @next/next/no-img-element */}
      <img
        src={`https://i.ytimg.com/vi/${videoId}/hqdefault.jpg`}
        alt=""
        loading="lazy"
        className="absolute inset-0 size-full object-cover opacity-80 transition-[opacity,transform] duration-500 group-hover:scale-[1.02] group-hover:opacity-100"
      />
      <span aria-hidden className="absolute inset-0 bg-gradient-to-t from-black/85 via-black/20 to-transparent" />
      <span aria-hidden className="v2-bg-lime absolute left-1/2 top-1/2 inline-flex size-16 -translate-x-1/2 -translate-y-1/2 items-center justify-center transition-transform group-hover:scale-105 sm:size-20">
        <Play size={26} className="ml-1" fill="currentColor" />
      </span>
      <span className="absolute inset-x-0 bottom-0 flex items-center justify-between gap-4 p-5 text-left sm:p-6">
        <span className="text-[1.05rem] font-light text-white sm:text-[1.25rem]">{label}</span>
        <span className="v2-mono hidden text-[0.6rem] text-white/60 sm:inline">▶ Watch</span>
      </span>
    </button>
  );
}
