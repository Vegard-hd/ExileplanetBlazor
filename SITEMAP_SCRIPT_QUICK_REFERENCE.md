# Sitemap Script - Quick Reference

## What Was Improved

Your sitemap generation script that runs hourly on Dokploy has been significantly enhanced with 6 major improvements:

### ✅ 1. Dynamic Category Support

**Before**: Only included home, articles, and individual posts  
**After**: Now also includes all `/category/{slug}` pages from your Directus CMS  
**Impact**: +8 to 15 additional URLs in sitemap (depending on your categories)

### ✅ 2. Retry Logic with Exponential Backoff

**Before**: Failed on first API error  
**After**: Automatically retries up to 3 times with increasing delays (1s, 2s, 4s)  
**Impact**: Handles temporary network glitches; more reliable execution

### ✅ 3. Enhanced Logging

**Before**: Basic console.log output  
**After**: Color-coded emojis, ISO timestamps, structured format  
**Example**: `[Sitemap] ✅ 2025-10-16T14:00:01.200Z - Fetched 42 published posts`  
**Impact**: Easier debugging and monitoring in production

### ✅ 4. Better Error Handling

**Before**: Generic error messages  
**After**: Validates env vars at startup, graceful degradation, detailed error context  
**Impact**: Faster troubleshooting; script continues even if one data source fails

### ✅ 5. Sitemap Size Validation

**Before**: No size checks  
**After**: Warns if approaching 50MB limit; prepares for future sitemap splitting  
**Impact**: Prevents index bloat; future-proofs as your content grows

### ✅ 6. Bun Compatibility Fixes

**Before**: Buffer/Uint8Array type conflicts  
**After**: Proper type conversions for Bun runtime  
**Impact**: Reliable execution in Dokploy's Bun environment

---

## How to Configure

### In Dokploy Environment Variables

Add these **optional** variables to control the script:

```bash
# Retry settings (defaults work fine)
MAX_RETRIES=3
RETRY_DELAY_MS=1000

# Sitemap size limit (in bytes, default 47KB)
MAX_SITEMAP_SIZE=47000

# Other existing settings remain the same
DIRECTUS_TOKEN=your_token
DIRECTUS_URL=https://cms.exileplanet.com
```

### In `.env` File (Local Testing)

```bash
DIRECTUS_TOKEN=your_token_here
DIRECTUS_CATEGORIES=Categories
```

---

## Expected Output

When running hourly, you should see logs like:

```
[Sitemap] ℹ️  2025-10-16T14:00:00.000Z - Starting sitemap generation...
[Sitemap] ℹ️  2025-10-16T14:00:00.100Z - Fetch published posts (attempt 1/3)
[Sitemap] ✅ 2025-10-16T14:00:01.200Z - Fetched 42 published posts
[Sitemap] ℹ️  2025-10-16T14:00:01.300Z - Fetch categories (attempt 1/3)
[Sitemap] ✅ 2025-10-16T14:00:01.400Z - Fetched 8 categories
[Sitemap] ✅ 2025-10-16T14:00:01.600Z - Sitemap (2.34KB) written to /app/wwwroot/sitemap.xml
[Sitemap] ✅ 2025-10-16T14:00:01.700Z - Sitemap generation complete!
```

---

## Troubleshooting

| Problem                   | Check                                                 | Fix                                                |
| ------------------------- | ----------------------------------------------------- | -------------------------------------------------- |
| Script fails immediately  | Logs show "DIRECTUS_TOKEN required"                   | Set `DIRECTUS_TOKEN` in Dokploy env vars           |
| Categories not in sitemap | Logs show "Fetch categories (attempt 3/3)" then fails | Verify Directus CMS is accessible; check API token |
| Retries keep failing      | "Fetch failed after 3 attempts"                       | Increase `MAX_RETRIES` or `RETRY_DELAY_MS`         |
| Script runs but no files  | Check `/app/wwwroot/` directory exists                | Ensure proper volume mapping in Dokploy            |

---

## Files Changed

### Modified

- `script/index.ts` - Main script with all improvements

### Created

- `SITEMAP_IMPROVEMENTS.md` - Detailed technical documentation
- `SITEMAP_SCRIPT_QUICK_REFERENCE.md` - This file

---

## What to Monitor

✅ **Script Exit Code**: Should be `0` (success)  
✅ **File Generation**: `sitemap.xml` and `sitemap.xml.gz` should update hourly  
✅ **Log Patterns**: Should see consistent "Sitemap generation complete!" messages  
✅ **File Sizes**: Monitor that sitemap doesn't exceed 50KB (your current size ~2KB is healthy)

---

## For Your Google Search Console

The improved sitemap now includes:

| Type                 | URLs             | Count   | Priority |
| -------------------- | ---------------- | ------- | -------- |
| Static               | `/`, `/articles` | 2       | 0.8      |
| **Categories** (NEW) | `/category/*`    | ~8-15   | 0.7      |
| Posts                | `/details/*`     | ~40-100 | 0.6      |

This should help Google discover your category pages more efficiently, improving your category page SEO!

---

## Next Steps (Optional Future Enhancements)

1. **Sitemap Index** - When >50MB, split into multiple sitemaps
2. **Google News** - Separate sitemap for recent articles
3. **Notifications** - Alert to Slack when generation fails
4. **Metrics** - Export generation time to monitoring dashboard
5. **Video Support** - Include video metadata in sitemap

---

For detailed technical info, see `SITEMAP_IMPROVEMENTS.md`
