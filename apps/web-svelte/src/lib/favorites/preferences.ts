/** Home visibility is personal to both this browser and the signed-in profile. */
function homePreferenceKey(userId: string) {
  return `prismedia:discovery-home:${userId}`;
}

export function discoveryOnHome(userId: string): boolean {
  try {
    return localStorage.getItem(homePreferenceKey(userId)) !== "off";
  } catch {
    return true;
  }
}

export function setDiscoveryOnHome(userId: string, enabled: boolean): boolean {
  try {
    localStorage.setItem(homePreferenceKey(userId), enabled ? "on" : "off");
    return true;
  } catch {
    return false;
  }
}
