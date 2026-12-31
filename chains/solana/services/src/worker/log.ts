const URL_PATTERN = /https?:\/\/[^\s"'\\<>]+/g;

export function logLine(
  event: unknown,
  secrets: readonly (string | undefined)[],
): string {
  let line = JSON.stringify(event);
  for (const secret of secrets) {
    if (!secret || secret.length < 4) continue;
    for (const form of new Set([secret, JSON.stringify(secret).slice(1, -1)]))
      line = line.split(form).join("[redacted]");
  }
  return line.replace(URL_PATTERN, (url) => {
    try {
      return new URL(url).host;
    } catch {
      return "[redacted]";
    }
  });
}
