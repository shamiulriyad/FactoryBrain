"use client";

import { useId, useState, type FormEvent } from "react";
import { ArrowRight } from "lucide-react";
import { submitInquiry } from "@/lib/site/inquiry";
import { Corners } from "./ui";

const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/** One field: a work email. Sent as a demo request through the same API as every site form. */
export function RequestForm() {
  const id = useId();
  const [state, setState] = useState<"idle" | "sending" | "sent">("idle");
  const [error, setError] = useState<string | null>(null);

  const onSubmit = async (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const data = new FormData(e.currentTarget);
    const email = String(data.get("email") ?? "").trim();
    if (String(data.get("website") ?? "")) return;
    if (!EMAIL.test(email)) {
      setError("Enter a work email address.");
      return;
    }
    setError(null);
    setState("sending");
    const res = await submitInquiry({
      kind: "demo",
      name: email,
      email,
      message: "Demo requested from the homepage (one-field form).",
      sourcePath: "/",
    });
    if (res.ok) setState("sent");
    else {
      setState("idle");
      setError(res.message);
    }
  };

  if (state === "sent") {
    return (
      <p role="status" className="relative border border-site-accent/40 p-4 text-[0.92rem]">
        <Corners />
        Thank you. We&apos;ll write to you to set up the demo.
      </p>
    );
  }

  return (
    <form onSubmit={onSubmit} noValidate className="relative">
      <label htmlFor={`${id}-email`} className="sr-only">
        Work email
      </label>
      <div className="relative flex border border-site-fg/15 bg-site-fg/[0.04] p-1.5">
        <Corners />
        <input
          id={`${id}-email`}
          name="email"
          type="email"
          autoComplete="email"
          placeholder="name@yourfactory.com"
          aria-invalid={Boolean(error)}
          aria-describedby={error ? `${id}-err` : undefined}
          className="min-h-11 min-w-0 flex-1 bg-transparent px-3 text-[0.92rem] text-site-fg placeholder:text-site-fg/35 focus:outline-none"
        />
        <input name="website" tabIndex={-1} autoComplete="off" className="hidden" aria-hidden />
        <button type="submit" disabled={state === "sending"} className="v2-bg-lime inline-flex min-h-11 items-center gap-2 px-4 text-[0.85rem] font-medium disabled:opacity-60">
          {state === "sending" ? "Sending…" : "Request a demo"}
          <ArrowRight size={15} aria-hidden />
        </button>
      </div>
      {error && (
        <p id={`${id}-err`} role="alert" className="mt-2 text-[0.82rem] text-[#FCA5A5] light:text-[var(--risk-high)]">
          {error}
        </p>
      )}
    </form>
  );
}
