import { colors } from "../tokens/colors";

export const appShellSections = [
  {
    id: "overview",
    kicker: "Overview",
    accent: colors.materialSpectrum.red,
    items: [
      { label: "Home", href: "/", icon: "house" },
      { label: "Favorites", href: "/favorites", icon: "heart" },
      { label: "Search", href: "/search", icon: "search" },
      { label: "Assistant", href: "/assistant", icon: "sparkles" },
      { label: "Stats", href: "/stats", icon: "chart-no-axes-combined" },
    ],
  },
  {
    id: "video",
    kicker: "Video",
    accent: colors.materialSpectrum.orange,
    items: [
      { label: "Movies", href: "/movies", icon: "clapperboard" },
      { label: "Series", href: "/series", icon: "folder" },
      { label: "Videos", href: "/videos", icon: "film" },
    ],
  },
  {
    id: "images",
    kicker: "Images",
    accent: colors.materialSpectrum.yellow,
    items: [
      { label: "Photos", href: "/photos", icon: "camera" },
      { label: "Galleries", href: "/galleries", icon: "images" },
      { label: "Images", href: "/images", icon: "image" },
    ],
  },
  {
    id: "audio",
    kicker: "Audio",
    accent: colors.materialSpectrum.green,
    items: [
      { label: "Albums", href: "/audio", icon: "music" },
      { label: "Artists", href: "/artists", icon: "mic-vocal" },
      { label: "Tracks", href: "/tracks", icon: "layout-list" },
      { label: "Playlists", href: "/playlists", icon: "list-music" },
    ],
  },
  {
    id: "books",
    kicker: "Books",
    accent: colors.materialSpectrum.cyan,
    items: [
      { label: "Authors", href: "/authors", icon: "feather" },
      { label: "Books", href: "/books", icon: "book-open" },
      { label: "Comics", href: "/comics", icon: "book-copy" },
      { label: "eBooks", href: "/ebooks", icon: "book-marked" },
    ],
  },
  {
    id: "browse",
    kicker: "Browse",
    accent: colors.materialSpectrum.blue,
    items: [
      { label: "People", href: "/people", icon: "users" },
      { label: "Studios", href: "/studios", icon: "building" },
      { label: "Tags", href: "/tags", icon: "tags" },
      { label: "Collections", href: "/collections", icon: "folder" },
    ],
  },
  {
    id: "operate",
    kicker: "Operate",
    accent: colors.materialSpectrum.violet,
    items: [
      { label: "Files", href: "/files", icon: "folder-tree" },
      { label: "Identify", href: "/identify", icon: "scan-search" },
      { label: "Needs attention", href: "/attention", icon: "list-checks" },
      { label: "Request", href: "/request", icon: "send" },
      { label: "Downloads", href: "/downloads", icon: "hard-drive-download" },
      { label: "Calendar", href: "/calendar", icon: "calendar-days" },
      { label: "Plugins", href: "/plugins", icon: "puzzle" },
      { label: "Jobs", href: "/jobs", icon: "activity" },
      { label: "Settings", href: "/settings", icon: "settings" },
    ],
  },
] as const;

export type NavSection = (typeof appShellSections)[number];
export type NavItem = NavSection["items"][number];
