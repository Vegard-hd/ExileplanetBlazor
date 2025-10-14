import {
  createDirectus,
  rest,
  readItems,
  staticToken,
} from "./node_modules/@directus/sdk/dist/index";
import { SitemapStream, streamToPromise } from "sitemap";
import { gzipSync } from "zlib";
import { config } from "dotenv";
import { mkdir, writeFile } from "fs/promises";
import { dirname, resolve } from "path";
import { fileURLToPath } from "url";

config({ path: "../.env" });

const DIRECTUS_URL = process.env.DIRECTUS_URL ?? "https://cms.exileplanet.com";
const DIRECTUS_COLLECTION = process.env.DIRECTUS_COLLECTION ?? "Posts";
const SITE_HOSTNAME = process.env.SITE_HOSTNAME ?? "https://exileplanet.com";
const PAGE_SIZE = Number(process.env.DIRECTUS_PAGE_SIZE ?? "200");
const CHANGEFREQ = (process.env.SITEMAP_CHANGEFREQ ?? "weekly") as
  | "always"
  | "hourly"
  | "daily"
  | "weekly"
  | "monthly"
  | "yearly"
  | "never";
const PRIORITY = Number(process.env.SITEMAP_PRIORITY ?? "0.6");
const parseStaticRoutes = (value?: string | null): SitemapEntry[] => {
  const fallback: SitemapEntry[] = [
    { url: "/", priority: 0.8, changefreq: CHANGEFREQ },
    { url: "/articles", priority: 0.8, changefreq: CHANGEFREQ },
  ];

  if (!value) {
    return fallback;
  }

  const trimmed = value.trim();
  if (!trimmed) {
    return fallback;
  }

  try {
    if (trimmed.startsWith("[")) {
      const parsed = JSON.parse(trimmed) as Array<
        Record<string, unknown> | string
      >;
      return parsed
        .map((entry) => (typeof entry === "string" ? { url: entry } : entry))
        .map((entry) => ({
          url:
            typeof entry === "string"
              ? entry
              : (entry.loc as string) ?? (entry.url as string) ?? "",
          changefreq:
            typeof entry === "string"
              ? CHANGEFREQ
              : (entry.changefreq as typeof CHANGEFREQ | undefined),
          priority:
            typeof entry === "string"
              ? undefined
              : Number(entry.priority) ?? undefined,
          lastmod:
            typeof entry === "string"
              ? undefined
              : (entry.lastmod as string | undefined),
        }))
        .filter((entry) => !!entry.url);
    }

    if (trimmed.startsWith("{")) {
      const single = JSON.parse(trimmed) as Record<string, unknown>;
      const url = (single.loc as string) ?? (single.url as string) ?? "";
      if (!url) {
        return fallback;
      }
      return [
        {
          url,
          changefreq: single.changefreq as typeof CHANGEFREQ | undefined,
          priority: Number(single.priority) ?? undefined,
          lastmod: single.lastmod as string | undefined,
        },
      ];
    }
  } catch (error) {
    console.warn(
      "Failed to parse SITEMAP_STATIC_URLS as JSON. Falling back to CSV.",
      error
    );
  }

  const entries = trimmed
    .split(",")
    .map((route) => route.trim())
    .filter(Boolean)
    .map((url) => ({ url }));

  return entries.length ? entries : fallback;
};

const STATIC_ROUTES = parseStaticRoutes(process.env.SITEMAP_STATIC_URLS);

interface DirectusPostResponse {
  Slug?: string | null;
  date_created?: string | null;
  date_updated?: string | null;
  status?: string | null;
}

interface SitemapEntry {
  url: string;
  lastmod?: string;
  changefreq?: typeof CHANGEFREQ;
  priority?: number;
}

class DirectusService {
  private readonly directusToken: string;
  private readonly directus;

  constructor() {
    this.directusToken = process.env.DIRECTUS_TOKEN ?? "";
    if (!this.directusToken) {
      throw new Error("Directus API token must be provided");
    }

    this.directus = createDirectus(DIRECTUS_URL)
      .with(staticToken(this.directusToken))
      .with(rest());
  }

  private normaliseRoute(route: string): string {
    if (route.startsWith("http://") || route.startsWith("https://")) {
      return route;
    }
    return route.startsWith("/") ? route : `/${route}`;
  }

  private toIsoString(value?: string | null): string | undefined {
    if (!value) {
      return undefined;
    }

    const date = new Date(value);
    if (Number.isNaN(date.getTime())) {
      return undefined;
    }
    return date.toISOString();
  }

  private get priority(): number {
    if (!Number.isFinite(PRIORITY)) {
      return 0.6;
    }
    return Math.min(Math.max(PRIORITY, 0), 1);
  }

  private get pageSize(): number {
    if (Number.isFinite(PAGE_SIZE) && PAGE_SIZE > 0) {
      return Math.min(Math.floor(PAGE_SIZE), 500);
    }
    return 200;
  }

  async fetchPublishedPostEntries(): Promise<SitemapEntry[]> {
    const entries: SitemapEntry[] = [];
    let offset = 0;
    const limit = this.pageSize;

    while (true) {
      const items = (await this.directus.request(
        readItems(DIRECTUS_COLLECTION, {
          filter: { status: { _eq: "published" } },
          sort: ["-date_created"],
          fields: ["Slug", "date_created", "date_updated"],
          limit,
          offset,
        })
      )) as DirectusPostResponse[];

      if (!Array.isArray(items) || items.length === 0) {
        break;
      }

      for (const item of items) {
        const slug = item.Slug ?? undefined;
        if (!slug) {
          console.warn("Skipping item without slug", item);
          continue;
        }

        const lastModified =
          this.toIsoString(item.date_updated) ??
          this.toIsoString(item.date_created);

        entries.push({
          url: `/details/${slug}`,
          lastmod: lastModified,
          changefreq: CHANGEFREQ,
          priority: this.priority,
        });
      }

      offset += items.length;
      if (items.length < limit) {
        break;
      }
    }

    return entries;
  }

  async generateSitemap(entries: SitemapEntry[]): Promise<Buffer> {
    if (!entries.length) {
      throw new Error("No sitemap entries were generated.");
    }

    const sitemapStream = new SitemapStream({
      hostname: SITE_HOSTNAME.replace(/\/+$/u, ""),
    });

    for (const entry of entries) {
      sitemapStream.write({
        url: entry.url,
        changefreq: entry.changefreq,
        priority: entry.priority,
        lastmod: entry.lastmod,
      });
    }

    sitemapStream.end();
    const sitemapBuffer = await streamToPromise(sitemapStream);
    return Buffer.isBuffer(sitemapBuffer)
      ? sitemapBuffer
      : Buffer.from(sitemapBuffer);
  }

  async persistSitemap(sitemapBuffer: Buffer) {
    const currentDir = dirname(fileURLToPath(import.meta.url));
    const outputDir = resolve(currentDir, "../wwwroot");
    await mkdir(outputDir, { recursive: true });

    const sitemapPath = resolve(outputDir, "sitemap.xml");
    const compressedPath = `${sitemapPath}.gz`;

    await writeFile(sitemapPath, sitemapBuffer);
    await writeFile(compressedPath, gzipSync(sitemapBuffer));

    console.info(`Sitemap written to ${sitemapPath}`);
    console.info(`Compressed sitemap written to ${compressedPath}`);
  }

  async createSitemap() {
    const staticEntries: SitemapEntry[] = STATIC_ROUTES.map((entry) => ({
      url: this.normaliseRoute(entry.url),
      changefreq: entry.changefreq ?? CHANGEFREQ,
      priority: entry.priority ?? this.priority,
      lastmod: entry.lastmod,
    }));

    const postEntries = await this.fetchPublishedPostEntries();
    const dedupedEntries = new Map<string, SitemapEntry>();

    const upsertEntry = (entry: SitemapEntry) => {
      const existing = dedupedEntries.get(entry.url);
      dedupedEntries.set(entry.url, {
        url: entry.url,
        lastmod: entry.lastmod ?? existing?.lastmod,
        changefreq: entry.changefreq ?? existing?.changefreq,
        priority: entry.priority ?? existing?.priority,
      });
    };

    [...staticEntries, ...postEntries].forEach(upsertEntry);

    const allEntries = Array.from(dedupedEntries.values());

    const sitemapBuffer = await this.generateSitemap(allEntries);
    await this.persistSitemap(sitemapBuffer);

    return {
      totalEntries: allEntries.length,
      posts: postEntries.length,
      static: staticEntries.length,
    };
  }
}

try {
  const directusService = new DirectusService();
  const summary = await directusService.createSitemap();
  console.info(
    `Sitemap generation complete: ${summary.totalEntries} entries (${summary.posts} posts / ${summary.static} static)`
  );
  process.exit(0);
} catch (error) {
  console.error("Failed to generate sitemap:", error);
  process.exit(1);
}
