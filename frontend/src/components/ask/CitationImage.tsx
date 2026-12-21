"use client";

// The picture behind an Ask citation that was read from a table, chart,
// diagram or scanned page of a PDF. Fetched with the bearer token (an <img src>
// can't carry it) and shown from an object URL; a click opens it full size.

import { useEffect, useState } from "react";
import { ImageOff } from "lucide-react";
import { Skeleton } from "@/components/ui/Skeleton";
import { isAbort } from "@/lib/api";
import { fetchInspectionImage } from "@/services/qc.api";
import type { AskCitationKind } from "@/services/contracts";

export const CITATION_KIND_LABEL: Record<AskCitationKind, string> = {
  text: "Text",
  table: "Table",
  chart: "Chart",
  diagram: "Diagram",
  image: "Picture",
  figure: "Figure",
  page_scan: "Scanned page"
};

export function CitationImage({ url, alt }: { url: string; alt: string }) {
  const [src, setSrc] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    const ctrl = new AbortController();
    let objectUrl: string | null = null;
    setSrc(null);
    setFailed(false);
    fetchInspectionImage(url, ctrl.signal)
      .then((u) => {
        objectUrl = u;
        setSrc(u);
      })
      .catch((e) => {
        if (!isAbort(e)) setFailed(true);
      });
    return () => {
      ctrl.abort();
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
  }, [url]);

  if (failed) {
    return (
      <p className="mt-1.5 flex items-center gap-1 text-[11px] text-fg-tertiary" data-testid="ask-citation-image-error">
        <ImageOff size={12} aria-hidden /> The picture could not be loaded.
      </p>
    );
  }
  if (!src) return <Skeleton className="mt-1.5 h-24 w-40" />;
  return (
    <a href={src} target="_blank" rel="noopener noreferrer" className="mt-1.5 inline-block" title="Open full size">
      {/* eslint-disable-next-line @next/next/no-img-element -- object URL of an authenticated download */}
      <img
        src={src}
        alt={alt}
        className="max-h-48 max-w-full rounded-[var(--radius-control)] border border-border-subtle bg-white object-contain"
        data-testid="ask-citation-image"
      />
    </a>
  );
}
