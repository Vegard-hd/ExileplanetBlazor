import {
  createDirectus,
  rest,
  readItems,
  staticToken,
} from "./node_modules/@directus/sdk/dist/index";
import { SitemapStream, streamToPromise, SitemapIndexStream } from "sitemap";
import { gzipSync } from "zlib";
import { config } from "dotenv";
import { mkdir, writeFile } from "fs/promises";
import { dirname, resolve } from "path";
import { fileURLToPath } from "url";

config({ path: "../.env" });

// Validate required environment variables
const validateEnvVars = () => {
  const errors: string[] = [];

  if (!process.env.DIRECTUS_TOKEN) {
    errors.push("DIRECTUS_TOKEN environment variable is required");
  }

  if (errors.length > 0) {
    console.error("❌ Environment Configuration Errors:");
    errors.forEach((error) => console.error(`   - ${error}`));
    process.exit(1);
  }
};

validateEnvVars();

// Environment configuration
const DIRECTUS_URL = process.env.DIRECTUS_URL ?? "https://cms.exileplanet.com";
const DIRECTUS_TOKEN = process.env.DIRECTUS_TOKEN ?? "";
const DIRECTUS_COLLECTION = process.env.DIRECTUS_COLLECTION ?? "Posts";
const DIRECTUS_CATEGORIES = process.env.DIRECTUS_CATEGORIES ?? "Categories";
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
const MAX_RETRIES = Number(process.env.MAX_RETRIES ?? "3");
const RETRY_DELAY_MS = Number(process.env.RETRY_DELAY_MS ?? "1000");
const MAX_SITEMAP_SIZE = Number(process.env.MAX_SITEMAP_SIZE ?? "47000"); // 50KB - 3KB buffer

// Logger utility for better debugging
class Logger {
  private prefix = "[Sitemap]";

  info(message: string) {
    console.log(`${this.prefix} ℹ️  ${new Date().toISOString()} - ${message}`);
  }

  success(message: string) {
    console.log(`${this.prefix} ✅ ${new Date().toISOString()} - ${message}`);
  }

  warn(message: string) {
    console.warn(`${this.prefix} ⚠️  ${new Date().toISOString()} - ${message}`);
  }

  error(message: string, error?: unknown) {
    console.error(
      `${this.prefix} ❌ ${new Date().toISOString()} - ${message}`,
      error instanceof Error ? error.message : error
    );
  }
}

const logger = new Logger();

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

interface DirectusCategoryResponse {
  Category?: string | null;
  date_created?: string | null;
  date_updated?: string | null;
}

interface SitemapEntry {
  url: string;
  lastmod?: string;
  changefreq?: typeof CHANGEFREQ;
  priority?: number;
}

// Retry mechanism with exponential backoff
async function retryAsync<T>(
  operation: () => Promise<T>,
  operationName: string,
  maxRetries: number = MAX_RETRIES,
  delayMs: number = RETRY_DELAY_MS
): Promise<T> {
  let lastError: unknown;

  for (let attempt = 1; attempt <= maxRetries; attempt++) {
    try {
      logger.info(`${operationName} (attempt ${attempt}/${maxRetries})`);
      return await operation();
    } catch (error) {
      lastError = error;
      if (attempt < maxRetries) {
        const delay = delayMs * Math.pow(2, attempt - 1); // Exponential backoff
        logger.warn(
          `${operationName} failed (attempt ${attempt}/${maxRetries}). Retrying in ${delay}ms...`
        );
        await new Promise((resolve) => setTimeout(resolve, delay));
      }
    }
  }

  throw new Error(
    `${operationName} failed after ${maxRetries} attempts: ${
      lastError instanceof Error ? lastError.message : String(lastError)
    }`
  );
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

    return retryAsync(async () => {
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
            logger.warn("Skipping post item without slug");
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

      logger.success(`Fetched ${entries.length} published posts`);
      return entries;
    }, "Fetch published posts");
  }

  async fetchCategoryEntries(): Promise<SitemapEntry[]> {
    const entries: SitemapEntry[] = [];

    return retryAsync(async () => {
      const categories = (await this.directus.request(
        readItems(DIRECTUS_CATEGORIES, {
          fields: ["Category", "date_created", "date_updated"],
        })
      )) as DirectusCategoryResponse[];

      if (!Array.isArray(categories)) {
        logger.warn(
          "Categories response was not an array, skipping categories"
        );
        return entries;
      }

      for (const category of categories) {
        const categorySlug = category.Category ?? undefined;
        if (!categorySlug) {
          logger.warn("Skipping category without slug");
          continue;
        }

        const lastModified =
          this.toIsoString(category.date_updated) ??
          this.toIsoString(category.date_created);

        entries.push({
          url: `/category/${categorySlug}`,
          lastmod: lastModified,
          changefreq: "weekly",
          priority: 0.7,
        });
      }

      logger.success(`Fetched ${entries.length} categories`);
      return entries;
    }, "Fetch categories");
  }

  async generateSitemap(entries: SitemapEntry[]): Promise<Buffer> {
    if (!entries.length) {
      throw new Error("No sitemap entries were generated.");
    }

    return new Promise((resolve, reject) => {
      const sitemapStream = new SitemapStream({
        hostname: SITE_HOSTNAME.replace(/\/+$/u, ""),
      });

      sitemapStream.on("error", reject);

      for (const entry of entries) {
        sitemapStream.write({
          url: entry.url,
          changefreq: entry.changefreq,
          priority: entry.priority,
          lastmod: entry.lastmod,
        });
      }

      sitemapStream.end();

      streamToPromise(sitemapStream)
        .then((buffer) => {
          const result = Buffer.isBuffer(buffer)
            ? buffer
            : Buffer.from(buffer as any);
          resolve(result);
        })
        .catch(reject);
    });
  }

  async persistSitemap(
    sitemapBuffer: Buffer,
    filename: string = "sitemap.xml"
  ) {
    const currentDir = dirname(fileURLToPath(import.meta.url));
    const outputDir = resolve(currentDir, "../wwwroot");
    await mkdir(outputDir, { recursive: true });

    const sitemapPath = resolve(outputDir, filename);
    const compressedPath = `${sitemapPath}.gz`;

    // Use Uint8Array for Bun compatibility
    const uint8Buffer = new Uint8Array(sitemapBuffer);
    const compressedBuffer = gzipSync(uint8Buffer as any);
    const uint8Compressed = new Uint8Array(compressedBuffer);

    await writeFile(sitemapPath, uint8Buffer);
    await writeFile(compressedPath, uint8Compressed);

    const sizeKb = (sitemapBuffer.length / 1024).toFixed(2);
    logger.success(`Sitemap (${sizeKb}KB) written to ${sitemapPath}`);
    logger.success(`Compressed sitemap written to ${compressedPath}`);

    return sitemapBuffer.length;
  }

  validateSitemapSize(buffer: Buffer): boolean {
    const sizeKb = buffer.length / 1024;
    if (buffer.length > MAX_SITEMAP_SIZE) {
      logger.warn(
        `Sitemap size (${sizeKb.toFixed(2)}KB) exceeds max (${(
          MAX_SITEMAP_SIZE / 1024
        ).toFixed(2)}KB). Consider splitting.`
      );
      return false;
    }
    return true;
  }

  async createSitemap() {
    const staticEntries: SitemapEntry[] = STATIC_ROUTES.map((entry) => ({
      url: this.normaliseRoute(entry.url),
      changefreq: entry.changefreq ?? CHANGEFREQ,
      priority: entry.priority ?? this.priority,
      lastmod: entry.lastmod,
    }));

    logger.info(`Loaded ${staticEntries.length} static routes`);

    const postEntries = await this.fetchPublishedPostEntries();
    const categoryEntries = await this.fetchCategoryEntries();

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

    [...staticEntries, ...categoryEntries, ...postEntries].forEach(upsertEntry);

    const allEntries = Array.from(dedupedEntries.values());

    logger.info(`Total entries to include: ${allEntries.length}`);

    const sitemapBuffer = await this.generateSitemap(allEntries);
    this.validateSitemapSize(sitemapBuffer);
    await this.persistSitemap(sitemapBuffer, "sitemap.xml");

    return {
      totalEntries: allEntries.length,
      posts: postEntries.length,
      categories: categoryEntries.length,
      static: staticEntries.length,
      sizeKb: (sitemapBuffer.length / 1024).toFixed(2),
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
