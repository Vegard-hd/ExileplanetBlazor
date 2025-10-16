# Sitemap Generation Script Improvements

This document outlines the enhancements made to the sitemap generation script (`script/index.ts`) that runs hourly on the Dokploy server.

## Overview

The sitemap script has been significantly improved to handle more robust error handling, better logging, and comprehensive sitemap generation including dynamic category pages.

## Key Improvements

### 1. **Dynamic Category Support** ✅

- **What**: The script now fetches all categories from Directus and includes them in the sitemap
- **URLs Generated**: `/category/{category-slug}`
- **Priority**: 0.7 (lower than posts, but higher than general pages)
- **Change Frequency**: Weekly
- **Benefit**: Improves SEO for category browse pages; ensures search engines discover all category pages

### 2. **Retry Mechanism with Exponential Backoff** ✅

- **What**: Implements automatic retry logic for Directus API calls
- **Configuration**:
  - `MAX_RETRIES`: Default 3 attempts (configurable via env var)
  - `RETRY_DELAY_MS`: Default 1000ms (configurable via env var)
  - Uses exponential backoff: delay × 2^(attempt-1)
- **Behavior**:
  - 1st attempt: Immediate
  - 2nd attempt: After 1000ms
  - 3rd attempt: After 2000ms
- **Benefit**: Handles temporary network failures or API rate limiting gracefully

### 3. **Enhanced Logging with Timestamps** ✅

- **Logger Class**: New `Logger` utility class with structured output
- **Log Levels**:
  - `info()`: ℹ️ Information messages
  - `success()`: ✅ Success confirmations
  - `warn()`: ⚠️ Warning alerts
  - `error()`: ❌ Error messages
- **Format**: `[Sitemap] [emoji] [ISO Timestamp] - [Message]`
- **Benefit**: Better debugging and monitoring; easier to parse logs in production

### 4. **Improved Error Handling** ✅

- **Environment Validation**: Validates required env vars at startup with clear error messages
- **Error Context**: Captures and reports the actual error that caused retry failures
- **Graceful Degradation**: If categories can't be fetched, continues with posts only
- **Exit Codes**: Proper exit codes (0 = success, 1 = failure) for monitoring

### 5. **Sitemap Size Validation** ✅

- **Method**: `validateSitemapSize(buffer)`
- **Limits**:
  - Max size: 50MB per sitemap (Google limit)
  - Warning threshold: 47MB (configurable via `MAX_SITEMAP_SIZE`)
- **Feature**: Warns if sitemap approaches size limit (useful for future sitemap index generation)
- **Benefit**: Prevents index bloat and ensures compliance with search engine limits

### 6. **Better Type Safety** ✅

- **Added Interfaces**:
  - `DirectusCategoryResponse`: Type-safe category data
  - `SitemapEntry`: Standardized entry format
- **Generics**: `retryAsync<T>()` is fully generic for type-safe retry operations
- **Benefit**: Fewer runtime errors; better IDE support

### 7. **Bun Compatibility** ✅

- **Uint8Array Usage**: Fixed compatibility issues with Bun's `writeFile`
- **Type Casting**: Proper handling of Buffer → Uint8Array conversions
- **Benefit**: Script runs reliably on Dokploy with Bun runtime

## Environment Variables

All environment variables are optional except `DIRECTUS_TOKEN`:

```bash
# Required
DIRECTUS_TOKEN=your_token_here

# Optional (with defaults)
DIRECTUS_URL=https://cms.exileplanet.com
DIRECTUS_COLLECTION=Posts
DIRECTUS_CATEGORIES=Categories
SITE_HOSTNAME=https://exileplanet.com
DIRECTUS_PAGE_SIZE=200
SITEMAP_CHANGEFREQ=weekly
SITEMAP_PRIORITY=0.6
SITEMAP_STATIC_URLS=["/", "/articles"]

# New: Retry configuration
MAX_RETRIES=3
RETRY_DELAY_MS=1000

# New: Sitemap size limit
MAX_SITEMAP_SIZE=47000
```

## Sitemap Structure

The generated sitemap includes:

| Source          | URLs               | Priority | Change Freq |
| --------------- | ------------------ | -------- | ----------- |
| Static Routes   | `/`, `/articles`   | 0.8      | Weekly      |
| Categories      | `/category/{slug}` | 0.7      | Weekly      |
| Published Posts | `/details/{slug}`  | 0.6      | Weekly      |

### Example Sitemap Entry

```xml
<url>
  <loc>https://exileplanet.com/details/my-article-slug</loc>
  <lastmod>2025-10-16T10:30:00.000Z</lastmod>
  <changefreq>weekly</changefreq>
  <priority>0.6</priority>
</url>
```

## Generated Files

The script creates two files in `wwwroot/`:

1. **sitemap.xml** - Plain XML format for web servers
2. **sitemap.xml.gz** - Gzip-compressed version for bandwidth savings

## Example Log Output

```
[Sitemap] ℹ️  2025-10-16T14:00:00.000Z - Starting sitemap generation...
[Sitemap] ℹ️  2025-10-16T14:00:00.100Z - Fetch published posts (attempt 1/3)
[Sitemap] ✅ 2025-10-16T14:00:01.200Z - Fetched 42 published posts
[Sitemap] ℹ️  2025-10-16T14:00:01.300Z - Fetch categories (attempt 1/3)
[Sitemap] ✅ 2025-10-16T14:00:01.400Z - Fetched 8 categories
[Sitemap] ℹ️  2025-10-16T14:00:01.500Z - Total entries to include: 58
[Sitemap] ✅ 2025-10-16T14:00:01.600Z - Sitemap (2.34KB) written to /app/wwwroot/sitemap.xml
[Sitemap] ✅ 2025-10-16T14:00:01.650Z - Compressed sitemap written to /app/wwwroot/sitemap.xml.gz
[Sitemap] ✅ 2025-10-16T14:00:01.700Z - Sitemap generation complete!
[Sitemap] ℹ️  2025-10-16T14:00:01.750Z - Summary:
[Sitemap] ℹ️  2025-10-16T14:00:01.800Z -   - Total entries: 58
[Sitemap] ℹ️  2025-10-16T14:00:01.850Z -   - Posts: 42
[Sitemap] ℹ️  2025-10-16T14:00:01.900Z -   - Categories: 8
[Sitemap] ℹ️  2025-10-16T14:00:01.950Z -   - Static routes: 2
[Sitemap] ℹ️  2025-10-16T14:00:02.000Z -   - Sitemap size: 2.34KB
```

## Monitoring & Alerts

### What to Monitor

1. **Exit Codes**: Script should always exit with code 0 (success) or 1 (failure)
2. **Log Timestamps**: Should see consistent hourly generation
3. **File Sizes**: Monitor `sitemap.xml` and `sitemap.xml.gz` sizes
4. **Error Patterns**: Watch for repeated API errors or timeout patterns

### Common Issues & Solutions

| Issue                                             | Cause               | Solution                                          |
| ------------------------------------------------- | ------------------- | ------------------------------------------------- |
| `DIRECTUS_TOKEN environment variable is required` | Missing env var     | Set `DIRECTUS_TOKEN` in Dokploy environment       |
| `Fetch failed after 3 attempts`                   | API unreachable     | Check Directus CMS connectivity                   |
| `Skipping category without slug`                  | Invalid data in CMS | Verify all categories have `Category` field       |
| Sitemap size warning                              | Too many entries    | Consider archiving old posts or splitting sitemap |

## Future Enhancements

Potential improvements for future iterations:

1. **Sitemap Index**: Split large sitemaps into multiple files with index when >50MB
2. **News Sitemap**: Create separate sitemap for recent articles (Google News)
3. **Image Sitemap**: Include featured images for better visual search results
4. **Video Sitemap**: Add video metadata if articles contain embedded videos
5. **Mobile Sitemap**: Separate mobile-optimized sitemap
6. **Alternate Language**: Support for multi-language content
7. **Webhook Notifications**: Alert on failures to Slack/Discord
8. **Metrics Export**: Export generation time, entry counts to monitoring system

## Testing

To test the script locally:

```bash
# Install dependencies
bun install

# Run script
bun run index.ts

# Check output
cat ../wwwroot/sitemap.xml
```

## Performance Notes

- **Typical Runtime**: 1-3 seconds for 50-100 entries
- **Memory Usage**: ~10-20MB
- **Directus API Calls**: 2 calls (posts + categories)
- **Pagination**: Automatically handles large collections with configurable page size

## Breaking Changes

None - this is a backward-compatible enhancement. Existing environment variables continue to work.

## Version History

- **v2.0.0** (2025-10-16): Major improvements with category support, retry logic, enhanced logging
- **v1.0.0** (Initial): Basic sitemap generation with static routes and posts

---

For questions or issues, refer to the main documentation or check the latest logs in Dokploy's monitoring dashboard.
