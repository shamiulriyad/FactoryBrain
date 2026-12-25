import { DayStory } from "@/components/story/DayStory";
import { pageMeta } from "@/lib/site/seo";

export const metadata = pageMeta({
  title: "One day in the factory",
  description: "One order has to leave tonight. Follow it through a garment factory from the first card tap at the gate to the truck, and see what each of BunonBrain's 23 roles does along the way. In English and Bangla.",
  path: "/one-day",
});

export default function OneDayPage() {
  return <DayStory />;
}
