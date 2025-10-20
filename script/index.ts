import { createDirectus, rest, readItems, staticToken } from "@directus/sdk";
import { config } from "dotenv";
import { mkdir, writeFile, stat } from "fs/promises";
import { SitemapStream, streamToPromise } from "sitemap";
import { gzipSync } from "zlib";
import { dirname, resolve } from "path";
import { fileURLToPath } from "url";

const __filename = fileURLToPath(import.meta.url);
const __dirname = dirname(__filename);

config({ path: resolve(__dirname, "../.env") });

type ChangeFrequency =
  | "always"
  | "hourly"
  | "daily"
  | "weekly"
  | "monthly"
  | "yearly"
  | "never";

interface StaticRouteInput {
  url: string;
  priority?: number;
  changefreq?: ChangeFrequency;
  filePath?: string;
}

interface SitemapEntry {
  url: string;
  lastmod?: string;
  changefreq?: ChangeFrequency;
  priority?: number;
}

interface DirectusPostResponse {
  Slug?: string | null;
  date_created?: string | null;
  date_updated?: string | null;
}

const DEFAULT_HOSTNAME = "https://exileplanet.com";
const DEFAULT_COLLECTION = "Posts";
const DEFAULT_CHANGEFREQ: ChangeFrequency = "weekly";
const DEFAULT_PRIORITY = 0.6;

const DIRECTUS_URL = process.env.DIRECTUS_URL ?? "https://cms.exileplanet.com";
const DIRECTUS_COLLECTION =
  process.env.DIRECTUS_COLLECTION ?? DEFAULT_COLLECTION;
const SITE_HOSTNAME = (process.env.SITE_HOSTNAME ?? DEFAULT_HOSTNAME).replace(
  /\/+$|^\s+|\s+$/gu,
  ""
);
const PAGE_SIZE = Math.min(
  Math.max(
    Number.parseInt(process.env.DIRECTUS_PAGE_SIZE ?? "200", 10) || 200,
    1
  ),
  500
);
const CHANGEFREQ =
  (process.env.SITEMAP_CHANGEFREQ as ChangeFrequency) ?? DEFAULT_CHANGEFREQ;
const PRIORITY = Number.parseFloat(
  process.env.SITEMAP_PRIORITY ?? `${DEFAULT_PRIORITY}`
);

const STATIC_PAGE_FILES: StaticRouteInput[] = [
  { url: "/", priority: 1, changefreq: "daily" },
  { url: "/articles", priority: 0.8, changefreq: "daily" },
  {
    url: "/about",
    priority: 0.7,
    changefreq: "monthly",
    filePath: resolve(__dirname, "../Components/Pages/About.razor"),
  },
  {
    url: "/contact",
    priority: 0.7,
    changefreq: "monthly",
    filePath: resolve(__dirname, "../Components/Pages/Contact.razor"),
  },
  {
    url: "/privacy-policy",
    priority: 0.6,
    changefreq: "monthly",
    filePath: resolve(__dirname, "../Components/Pages/PrivacyPolicy.razor"),
  },
];

const parseStaticRoutes = (value?: string | null): StaticRouteInput[] => {
  if (!value) {
    return [];
  }

  const trimmed = value.trim();
  if (!trimmed) {
    return [];
  }

  try {
    if (trimmed.startsWith("[")) {
      const parsed = JSON.parse(trimmed) as Array<
        Record<string, unknown> | string
      >;
      return parsed
        .map((entry) => (typeof entry === "string" ? { url: entry } : entry))
        .map<StaticRouteInput>((entry) => ({
          url:
            typeof entry === "string"
              ? entry
              : (entry.loc as string | undefined) ??
                (entry.url as string | undefined) ??
                "",
          changefreq:
            typeof entry === "string"
              ? undefined
              : (entry.changefreq as ChangeFrequency | undefined),
          priority:
            typeof entry === "string"
              ? undefined
              : (entry.priority as number | undefined),
        }))
        .filter((entry) => !!entry.url);
    }

    if (trimmed.startsWith("{")) {
      const single = JSON.parse(trimmed) as Record<string, unknown>;
      const url =
        (single.loc as string | undefined) ??
        (single.url as string | undefined);
      if (!url) {
        return [];
      }
      return [
        {
          url,
          changefreq: single.changefreq as ChangeFrequency | undefined,
          priority: single.priority as number | undefined,
        },
      ];
    }
  } catch (error) {
    console.warn(
      "Failed to parse SITEMAP_STATIC_URLS. Falling back to CSV list.",
      error
    );
  }

  return trimmed
    .split(",")
    .map((route) => route.trim())
    .filter(Boolean)
    .map<StaticRouteInput>((url) => ({ url }));
};

const ENV_STATIC_ROUTES = parseStaticRoutes(process.env.SITEMAP_STATIC_URLS);

const normaliseRoute = (route: string): string => {
  if (!route) {
    throw new Error("Empty route provided.");
  }
  if (route.startsWith("http://") || route.startsWith("https://")) {
    return route;
  }
  return route.startsWith("/") ? route : `/${route}`;
};

const toIsoString = (value?: string | null): string | undefined => {
  if (!value) {
    return undefined;
  }
  const date = new Date(value);
  // Skip invalid dates silently to keep sitemap clean.
  return Number.isNaN(date.getTime()) ? undefined : date.toISOString();
};

const clampPriority = (value: number | undefined): number | undefined => {
  if (typeof value !== "number" || Number.isNaN(value)) {
    return undefined;
  }
  return Math.min(Math.max(value, 0), 1);
};

const getFileLastModified = async (
  filePath?: string
): Promise<string | undefined> => {
  if (!filePath) {
    return undefined;
  }
  try {
    const info = await stat(filePath);
    return info.mtime.toISOString();
  } catch (error) {
    console.warn(`Could not read last modified date for ${filePath}:`, error);
    return undefined;
  }
};

const buildStaticEntries = async (): Promise<SitemapEntry[]> => {
  const combined = new Map<string, StaticRouteInput>();

  for (const entry of [...STATIC_PAGE_FILES, ...ENV_STATIC_ROUTES]) {
    const key = normaliseRoute(entry.url);
    const existing = combined.get(key);
    combined.set(key, {
      url: key,
      priority: entry.priority ?? existing?.priority,
      changefreq: entry.changefreq ?? existing?.changefreq,
      filePath: entry.filePath ?? existing?.filePath,
    });
  }

  const routes = Array.from(combined.values());
  const timestamps = await Promise.all(
    routes.map((entry) => getFileLastModified(entry.filePath))
  );

  return routes.map((entry, index) => ({
    url: entry.url,
    changefreq: entry.changefreq ?? CHANGEFREQ,
    priority: clampPriority(entry.priority) ?? clampPriority(PRIORITY),
    lastmod: timestamps[index],
  }));
};

class DirectusService {
  private readonly directusToken: string;
  private readonly client;
  private readonly pageSize: number;
  private readonly priority: number;

  constructor() {
    this.directusToken = process.env.DIRECTUS_TOKEN ?? "";
    if (!this.directusToken) {
      throw new Error("DIRECTUS_TOKEN is required to generate the sitemap.");
    }

    this.client = createDirectus(DIRECTUS_URL)
      .with(staticToken(this.directusToken))
      .with(rest());
    this.pageSize = PAGE_SIZE;
    this.priority = clampPriority(PRIORITY) ?? DEFAULT_PRIORITY;
  }

  private async *iteratePublishedPosts(): AsyncGenerator<SitemapEntry> {
    let offset = 0;

    while (true) {
      const items = (await this.client.request(
        readItems(DIRECTUS_COLLECTION, {
          filter: { status: { _eq: "published" } },
          sort: ["-date_updated", "-date_created"],
          fields: ["Slug", "date_created", "date_updated"],
          limit: this.pageSize,
          offset,
        })
      )) as DirectusPostResponse[];

      if (!Array.isArray(items) || items.length === 0) {
        return;
      }

      for (const item of items) {
        const slug = item.Slug ?? undefined;
        if (!slug) {
          console.warn("Skipping Directus item without a slug", item);
          continue;
        }

        yield {
          url: normaliseRoute(`/details/${slug}`),
          lastmod:
            toIsoString(item.date_updated) ?? toIsoString(item.date_created),
          changefreq: CHANGEFREQ,
          priority: this.priority,
        };
      }

      offset += items.length;
      if (items.length < this.pageSize) {
        return;
      }
    }
  }

  async getPostEntries(): Promise<SitemapEntry[]> {
    const entries: SitemapEntry[] = [];
    for await (const entry of this.iteratePublishedPosts()) {
      entries.push(entry);
    }
    return entries;
  }
}

const buildSitemapBuffer = async (
  entries: Iterable<SitemapEntry>
): Promise<Buffer> => {
  const stream = new SitemapStream({ hostname: SITE_HOSTNAME });
  for (const entry of entries) {
    stream.write(entry);
  }
  stream.end();
  const raw = await streamToPromise(stream);
  return Buffer.isBuffer(raw) ? raw : Buffer.from(raw);
};

const bufferToUint8Array = (buffer: Buffer): Uint8Array =>
  new Uint8Array(buffer.buffer, buffer.byteOffset, buffer.byteLength);

const persistSitemap = async (sitemapBuffer: Buffer) => {
  const outputDir = resolve(__dirname, "../wwwroot");
  await mkdir(outputDir, { recursive: true });

  const sitemapPath = resolve(outputDir, "sitemap.xml");
  const compressedPath = `${sitemapPath}.gz`;

  await writeFile(sitemapPath, bufferToUint8Array(sitemapBuffer));
  const gzBuffer = gzipSync(bufferToUint8Array(sitemapBuffer));
  await writeFile(compressedPath, bufferToUint8Array(gzBuffer));

  console.info(`Sitemap written to ${sitemapPath}`);
  console.info(`Sitemap (gzip) written to ${compressedPath}`);
};

const mergeEntries = (entries: SitemapEntry[]): SitemapEntry[] => {
  const map = new Map<string, SitemapEntry>();

  for (const entry of entries) {
    const key = normaliseRoute(entry.url);
    const existing = map.get(key);
    map.set(key, {
      url: key,
      changefreq: entry.changefreq ?? existing?.changefreq,
      priority:
        clampPriority(entry.priority ?? existing?.priority ?? PRIORITY) ??
        DEFAULT_PRIORITY,
      lastmod: entry.lastmod ?? existing?.lastmod,
    });
  }

  return Array.from(map.values());
};

const main = async () => {
  console.info("Starting sitemap generation...");

  const [staticEntries, directusService] = await Promise.all([
    buildStaticEntries(),
    Promise.resolve(new DirectusService()),
  ]);

  const postEntries = await directusService.getPostEntries();
  const allEntries = mergeEntries([...staticEntries, ...postEntries]);

  if (allEntries.length === 0) {
    throw new Error("No entries generated for the sitemap.");
  }

  const sitemapBuffer = await buildSitemapBuffer(allEntries);
  await persistSitemap(sitemapBuffer);

  console.info(
    `Sitemap generation complete: ${allEntries.length} entries (${postEntries.length} posts / ${staticEntries.length} static)`
  );
};

main()
  .then(() => process.exit(0))
  .catch((error) => {
    console.error("Failed to generate sitemap:", error);
    process.exit(1);
  });
