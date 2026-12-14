import { redirect } from "next/navigation";

// There is no sign-up: accounts are created by an administrator (Users).
// The old address goes to sign-in.
export default function RegisterPage() {
  redirect("/login");
}
