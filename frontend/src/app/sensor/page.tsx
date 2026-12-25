import type { Metadata } from "next";
import { PhoneSensor } from "./PhoneSensor";

// A phone as a real vibration sensor: no sign-in, the device key is the identity.
export const metadata: Metadata = { title: "Phone sensor", robots: { index: false, follow: false } };

export default function SensorPage() {
  return <PhoneSensor />;
}
