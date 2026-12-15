"use client";

// Every /onboarding URL (welcome, profile and the older steps) now goes
// straight to /app. People sign in to work, so there is no demo welcome screen
// in front of the app; the URLs stay only so old links and bookmarks still work.
// completeOnboarding() keeps the guided tour, which waits for that flag.

import { redirect } from "next/navigation";
import { businessService } from "@/services/business.service";

export default function LegacyOnboardingRedirect() {
  if (!businessService.isOnboarded()) {
    businessService.completeOnboarding();
  }
  redirect("/app");
}
