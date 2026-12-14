"use client";

// /app/excel-ai — Excel AI Analysis: a chat assistant over the factory's own
// data and uploaded Excel/CSV sheets. Everything comes from /api/excel-ai/**,
// which enforces permissions, factory scope and the factory's role switches.

import ExcelAiShell from "@/components/excel-ai/ExcelAiShell";

export default function ExcelAiPage() {
  return <ExcelAiShell />;
}
