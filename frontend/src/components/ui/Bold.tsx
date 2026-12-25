/** The answer model writes **bold**: show it as bold instead of stars. */
export function Bold({ text }: { text: string }) {
  const parts = text.split("**");
  if (parts.length < 3) return <>{text}</>;
  return <>{parts.map((p, i) => (i % 2 === 1 && i < parts.length - 1 ? <strong key={i} className="font-semibold text-fg-primary">{p}</strong> : <span key={i}>{i % 2 === 1 ? `**${p}` : p}</span>))}</>;
}
