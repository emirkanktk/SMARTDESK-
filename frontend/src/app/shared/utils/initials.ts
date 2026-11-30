/**
 * "AY" for "Ayşe Yılmaz": the first letters of the first and the last name, in the language's
 * capitals ("İD" for "ilker demir" in Turkish). Who's in (ADR-0063) and the floor plan's places
 * (ADR-0066) show them in a circle, instead of a photo.
 */
export function initialsOf(name: string, locale: string): string {
  const words = name.trim().split(/\s+/).filter(Boolean);
  const first = words[0]?.[0] ?? '?';
  const last = words.length > 1 ? words[words.length - 1][0] : '';
  return (first + last).toLocaleUpperCase(locale);
}
