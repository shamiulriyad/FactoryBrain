import type { Metadata } from "next";
import { DemoGuide } from "@/components/demo/DemoGuide";

export const metadata: Metadata = {
  title: "Demo guide",
  description: "How the demo's data works: why a day can be empty, how to look at past records, and what zero, no data and a loading error each mean.",
};

export default function DemoGuidePage() {
  return <DemoGuide />;
}
