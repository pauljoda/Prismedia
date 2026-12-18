/** Keep the original local route through sign-in, rejecting URL separators normalized by browsers. */
export function loginDestination(url: URL): string {
  const value = url.searchParams.get("returnTo");
  if (!value?.startsWith("/") || value.startsWith("//") || /[\\\r\n\t]/.test(value)) return "/";
  const target = new URL(value, url.origin);
  return target.origin === url.origin && !target.pathname.startsWith("//") ? value : "/";
}
