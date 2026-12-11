"use client";

import { useContext, useRef, type ComponentType, type ReactNode } from "react";
import { LayoutRouterContext } from "next/dist/shared/lib/app-router-context.shared-runtime";

/**
 * React 19 style provider: the context object itself. The App Router always
 * renders with Next's bundled React 19, but on the server Next 15.5 loads this
 * module with the project's own react@18, whose `.Provider` React 19 rejects
 * ("Element type is invalid ... got: object"). A context object is accepted as
 * a provider by React 19 whichever React created it; in the browser it is the
 * same thing as `.Provider`.
 */
const LayoutRouterProvider = LayoutRouterContext as unknown as ComponentType<{
  value: unknown;
  children: ReactNode;
}>;

/**
 * Freezes the router context so the exiting page keeps rendering its OWN
 * content during an exit animation, instead of flashing the next route's
 * data mid-swap. Required by the App Router + AnimatePresence exit pattern.
 */
export function FrozenRouter({ children }: { children: ReactNode }) {
  const context = useContext(LayoutRouterContext);
  const frozen = useRef(context).current;
  return <LayoutRouterProvider value={frozen}>{children}</LayoutRouterProvider>;
}
