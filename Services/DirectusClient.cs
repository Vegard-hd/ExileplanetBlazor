namespace ExileplanetBlazor;

using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

public sealed class DirectusOptions
{
    public string BaseUrl { get; set; } = "";
    public string StaticToken { get; set; } = "";
    public string PostsCollection { get; set; } = "posts";
}

public record DirectusTags(string[] Tags);

public record DirectusCategory(string Category, string Name);

public record ContactQuery(string Name, string Email, string Message);

public record DirectusCardPost
{
    public string Id { get; init; }
    public string Title { get; init; }
    public string Slug { get; init; }
    public string Description { get; init; }
    public string Category { get; init; }
    public string Image { get; init; }
    public string[] Tags { get; set; }
    public DateTime? PublishedAt { get; init; }

    public DirectusCardPost(
      string id,
      string title,
      string slug,
      string description,
      string category,
      string image,
      string[] tags,
      DateTime? publishedAt
    )
    {
        Id = id;
        Title = title;
        Slug = slug;
        Description = description;
        Category = category;
        Image = image;
        Tags = tags;
        PublishedAt = publishedAt;
    }
}

public record DirectusPost : DirectusCardPost
{
    public string Article { get; init; }
    public string Meta_Description { get; init; }

    public string Username { get; set; }
    public string UserPicture { get; set; }
    public DirectusPost(
      string id,
      string title,
      string username,
      string userpicture,
      string slug,
      string description,
      string article,
      string category,
      string image,
      string meta_description,
      string[] tags,
      DateTime? publishedAt
    ) : base(id, title, slug, description, category, image, tags, publishedAt)
    {
        Id = id;
        Title = title;
        Username = username;
        UserPicture = userpicture;
        Slug = slug;
        Description = description;
        Article = article;
        Category = category;
        Image = image;
        Meta_Description = meta_description;
        PublishedAt = publishedAt;
    }
}

file sealed class DirectusListResponse<T>
{
    [JsonPropertyName("data")]
    public List<T>? Data { get; set; }

    [JsonPropertyName("meta")]
    public DirectusMeta? Meta { get; set; }
}

file sealed class DirectusMeta
{
    [JsonPropertyName("total_count")]
    public int? TotalCount { get; set; }
}

public interface IDirectusClient
{
    Task<IReadOnlyList<DirectusCardPost>> GetLatestPostsAsync(int limit = 10, bool forceRefresh = false, CancellationToken ct = default, int page = 1, string? tags = null);

    Task<IReadOnlyList<DirectusCardPost>> GetRelatedPosts(int limit = 5, bool forceRefresh = false, CancellationToken ct = default, string? category = null);


    Task<int> GetPostsCountAsync(string? tags = null, CancellationToken ct = default);

    Task<IReadOnlyList<DirectusPost>> GetDetailsOneArticle(string slug = "", bool forceRefresh = false, CancellationToken ct = default);

    Task<IReadOnlyList<DirectusCardPost>> GetAllCategory(string category, int page = 1, CancellationToken ct = default);

    Task<string[]> GetAllTags(CancellationToken ct = default);

    Task<IReadOnlyList<DirectusCategory>> GetAllCategories(CancellationToken ct = default);

    Task<bool> SubmitContactQuery(string name, string email, string message, CancellationToken ct = default);
    // Task<DirectusPost?> GetPostBySlugAsync(string slug, CancellationToken ct = default);
}

public sealed class DirectusClient : IDirectusClient
{
    private readonly HttpClient _http;
    private readonly DirectusOptions _opt;
    private readonly IMemoryCache _cache;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public DirectusClient(HttpClient http, IOptions<DirectusOptions> opt, IMemoryCache cache)
    {
        _http = http;
        _opt = opt.Value;
        _cache = cache;
        if (!_http.DefaultRequestHeaders.Contains("Authorization"))
            _http.DefaultRequestHeaders.Add("Authorization", $"Bearer {_opt.StaticToken}");
    }


    public async Task<IReadOnlyList<DirectusCardPost>> GetRelatedPosts(int limit = 5, bool forceRefresh = false, CancellationToken ct = default, string? category = null)
    {
        var cacheKey = $"directus_posts_{1}_{limit}_{(string.IsNullOrWhiteSpace(category) ? "all" : category)}";

        if (!forceRefresh && _cache.TryGetValue(cacheKey, out IReadOnlyList<DirectusCardPost>? cached) && cached is not null)
            return cached;

        var querySegments = new List<string>
    {
      $"limit={limit}",
      "sort=-date_created",
      "filter[status][_eq]=published",
      "fields=id,Title,Slug,Description,Category.Category,Image,Tags,date_created"
    };

        if (!string.IsNullOrWhiteSpace(category))
        {
            querySegments.Add($"filter[Category][Category][_eq]={Uri.EscapeDataString(category)}");
        }


        var url = $"{_opt.BaseUrl}/items/{_opt.PostsCollection}?{string.Join('&', querySegments)}";

        using var resp = await _http.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();

        using var stream = await resp.Content.ReadAsStreamAsync(ct);

        var root = await JsonSerializer.DeserializeAsync<DirectusListResponse<JsonElement>>(stream, JsonOpts, ct);

        var list = new List<DirectusCardPost>();

        if (root?.Data != null)
        {

            var uniqueTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);


            foreach (var el in root.Data)
            {
                string Id = el.GetProperty("id").ToString();

                string Title = el.TryGetProperty("Title", out var t) ? t.GetString() ?? "" : "";

                string Slug = el.TryGetProperty("Slug", out var s) ? s.GetString() ?? "" : "";

                string Description = el.TryGetProperty("Description", out var su) ? su.GetString() ?? "" : "";

                string Category = el.TryGetProperty("Category.Category", out var ca) ? ca.GetString() ?? "" : "";

                string Image = el.TryGetProperty("Image", out var im) ? im.GetString() ?? "" : "";

                var prop = el.GetProperty("Tags").EnumerateArray();

                foreach (var tag in prop)
                {
                    uniqueTags.Add(tag.ToString());
                }

                DateTime? PublishedAt = el.TryGetProperty("date_created", out var p) && p.ValueKind == JsonValueKind.String
                    && DateTime.TryParse(p.GetString(), out var dt) ? dt : null;


                list.Add(new DirectusCardPost(Id, Title, Slug, Description, Category, Image, [.. uniqueTags], PublishedAt));
            }
        }

        _cache.Set(cacheKey, list, TimeSpan.FromMinutes(2));

        return list;
    }

    public async Task<IReadOnlyList<DirectusCardPost>> GetLatestPostsAsync(int limit = 10, bool forceRefresh = false, CancellationToken ct = default, int page = 1, string? tags = null)
    {
        var cacheKey = $"directus_posts_{page}_{limit}_{(string.IsNullOrWhiteSpace(tags) ? "all" : tags)}";
        if (!forceRefresh && _cache.TryGetValue(cacheKey, out IReadOnlyList<DirectusCardPost>? cached) && cached is not null)
            return cached;

        bool tagsProvided = !string.IsNullOrWhiteSpace(tags);

        if (tags != null && tags.EndsWith(','))
        {
            tags = tags.TrimEnd(',');
        }

        var offset = Math.Max(0, (Math.Max(page, 1) - 1) * limit);

        var querySegments = new List<string>
    {
      $"limit={limit}",
      $"offset={offset}",
      "sort=-date_created",
      "filter[status][_eq]=published",
      "fields=id,Title,Slug,Description,Category.Category,Image,Tags,date_created"
    };

        if (tagsProvided)
        {
            var tagArray = tags!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (int i = 0; i < tagArray.Length; i++)
            {
                querySegments.Add($"filter[_or][{i}][Tags][_icontains]={Uri.EscapeDataString(tagArray[i])}");
            }
        }

        var url = $"{_opt.BaseUrl}/items/{_opt.PostsCollection}?{string.Join('&', querySegments)}";


        using var resp = await _http.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();

        using var stream = await resp.Content.ReadAsStreamAsync(ct);

        var root = await JsonSerializer.DeserializeAsync<DirectusListResponse<JsonElement>>(stream, JsonOpts, ct);

        var list = new List<DirectusCardPost>();

        if (root?.Data != null)
        {

            var uniqueTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);


            foreach (var el in root.Data)
            {
                string Id = el.GetProperty("id").ToString();

                string Title = el.TryGetProperty("Title", out var t) ? t.GetString() ?? "" : "";

                string Slug = el.TryGetProperty("Slug", out var s) ? s.GetString() ?? "" : "";

                string Description = el.TryGetProperty("Description", out var su) ? su.GetString() ?? "" : "";

                // string Article = el.TryGetProperty("Article", out var ar) ? ar.GetString() ?? "" : "";

                string Category = el.TryGetProperty("Category.Category", out var ca) ? ca.GetString() ?? "" : "";

                string Image = el.TryGetProperty("Image", out var im) ? im.GetString() ?? "" : "";


                var prop = el.GetProperty("Tags").EnumerateArray();

                foreach (var tag in prop)
                {
                    uniqueTags.Add(tag.ToString());
                }

                DateTime? PublishedAt = el.TryGetProperty("date_created", out var p) && p.ValueKind == JsonValueKind.String
                    && DateTime.TryParse(p.GetString(), out var dt) ? dt : null;


                list.Add(new DirectusCardPost(Id, Title, Slug, Description, Category, Image, [.. uniqueTags], PublishedAt));
            }
        }

        _cache.Set(cacheKey, list, TimeSpan.FromMinutes(2));

        return list;
    }

    public async Task<int> GetPostsCountAsync(string? tags = null, CancellationToken ct = default)
    {
        bool tagsProvided = !string.IsNullOrWhiteSpace(tags);

        if (tags != null && tags.EndsWith(','))
        {
            tags = tags.TrimEnd(',');
        }

        var cacheKey = $"directus_posts_count_{(tagsProvided ? tags : "all")}";
        if (_cache.TryGetValue(cacheKey, out int cachedCount))
        {
            return cachedCount;
        }

        var querySegments = new List<string>
        {
          "limit=10",
          "filter[status][_eq]=published",
          "aggregate[count]=*"
        };

        if (tagsProvided)
        {
            querySegments.Add($"filter[Tags][_contains]={Uri.EscapeDataString(tags!)}");
        }

        var url = $"{_opt.BaseUrl}/items/{_opt.PostsCollection}?{string.Join('&', querySegments)}";

        using var resp = await _http.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();

        using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        int total = 0;

        if (doc.RootElement.TryGetProperty("data", out var dataElement) &&
            dataElement.ValueKind == JsonValueKind.Array &&
            dataElement.GetArrayLength() > 0)
        {
            var first = dataElement[0];
            if (first.TryGetProperty("count", out var countElem))
            {
                if (countElem.ValueKind == JsonValueKind.Number)
                {
                    total = countElem.GetInt32();
                }
                else if (countElem.ValueKind == JsonValueKind.String && int.TryParse(countElem.GetString(), out var parsed))
                {
                    total = parsed;
                }
            }
        }

        _cache.Set(cacheKey, total, TimeSpan.FromMinutes(2));
        return total;
    }

    public async Task<IReadOnlyList<DirectusPost>> GetDetailsOneArticle(string slug, bool forceRefresh = false, CancellationToken ct = default)

    {
        var cacheKey = $"directus_details_post_{slug}";
        if (!forceRefresh && _cache.TryGetValue(cacheKey, out IReadOnlyList<DirectusPost>? cached) && cached is not null)
            return cached;

        string url = $"{_opt.BaseUrl}/items/{_opt.PostsCollection}?filter[Slug][_eq]={slug}&filter[status][_eq]=published&fields=id,Tags,Title,Article,Image,Category.Category,SEO,Description,Slug,date_created,user_created.first_name, user_created.avatar&limit=1";

        using var resp = await _http.GetAsync(url, ct);

        resp.EnsureSuccessStatusCode();

        using var stream = await resp.Content.ReadAsStreamAsync(ct);

        var root = await JsonSerializer.DeserializeAsync<DirectusListResponse<JsonElement>>(stream, JsonOpts, ct);


        var list = new List<DirectusPost>();

        if (root?.Data != null)
        {

            var uniqueTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var el in root.Data)
            {

                string meta_description = el.GetProperty("SEO").GetProperty("meta_description").ToString();


                string Id = el.GetProperty("id").ToString();

                var prop = el.GetProperty("Tags").EnumerateArray();

                foreach (var tag in prop)
                {
                    uniqueTags.Add(tag.ToString());
                }

                string Title = el.TryGetProperty("Title", out var t) ? t.GetString() ?? "" : "";

                var Username = el.GetProperty("user_created").GetProperty("first_name").ToString();

                var UserPicture = el.GetProperty("user_created").GetProperty("avatar").ToString();

                string Slug = el.TryGetProperty("Slug", out var s) ? s.GetString() ?? "" : "";

                string Description = el.TryGetProperty("Description", out var su) ? su.GetString() ?? "" : "";

                string Article = el.TryGetProperty("Article", out var ar) ? ar.GetString() ?? "" : "";

                string Category = "";
                try
                {
                    if (el.TryGetProperty("Category", out var categoryElement) &&
                      categoryElement.ValueKind == JsonValueKind.Object &&
                      categoryElement.TryGetProperty("Category", out var categoryValue))
                    {
                        Category = categoryValue.GetString() ?? "";
                    }
                }
                catch (Exception)
                {
                    Category = "Uncategorized";
                }

                if (string.IsNullOrEmpty(Category))
                {
                    Category = "Uncategorized";
                }

                string Image = el.TryGetProperty("Image", out var im) ? im.GetString() ?? "" : "";

                DateTime? PublishedAt = el.TryGetProperty("date_created", out var p) && p.ValueKind == JsonValueKind.String
                    && DateTime.TryParse(p.GetString(), out var dt) ? dt : null;

                list.Add(new DirectusPost(Id, Title, Username, UserPicture, Slug, Description, Article, Category, Image, meta_description, [.. uniqueTags], PublishedAt));
                _cache.Set(cacheKey, list, TimeSpan.FromMinutes(5));
            }
        }

        return list;

    }


    public async Task<IReadOnlyList<DirectusCardPost>> GetAllCategory(string category, int page = 1, CancellationToken ct = default)
    {
        // TODO: fetch backend [filter][category]=category || [filter][category.category]=category
        // render this category does not exist or has no posts if returns 0 items.
        const int limit = 10;
        var offset = Math.Max(0, (Math.Max(page, 1) - 1) * limit);

        string cacheKey = $"allposts_{category}_{page}";
        if (_cache.TryGetValue(cacheKey, out DirectusCardPost[]? cachedTags) && cachedTags is not null)
        {
            return cachedTags;
        }
        category = Uri.EscapeDataString(category);
        // Request only the 'Tags' field from all items to minimize data transfer.
        string url = $"{_opt.BaseUrl}/items/Posts?limit={limit}&offset={offset}&fields=id,Title,Slug,Description,Category.Category,Image,Tags,date_created&filter[Category][Category][_eq]={category}&filter[status][_eq]=published";

        using var resp = await _http.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();

        using var stream = await resp.Content.ReadAsStreamAsync(ct);
        var root = await JsonSerializer.DeserializeAsync<DirectusListResponse<JsonElement>>(stream, JsonOpts, ct);

        var list = new List<DirectusCardPost>();

        var uniqueTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (root?.Data != null)
        {
            foreach (var el in root.Data)
            {

                string Id = el.GetProperty("id").ToString();

                string Title = el.TryGetProperty("Title", out var t) ? t.GetString() ?? "" : "";

                string Slug = el.TryGetProperty("Slug", out var s) ? s.GetString() ?? "" : "";

                string Description = el.TryGetProperty("Description", out var su) ? su.GetString() ?? "" : "";

                string Category = el.TryGetProperty("Category.Category", out var ca) ? ca.GetString() ?? "" : "";

                string Image = el.TryGetProperty("Image", out var im) ? im.GetString() ?? "" : "";

                var prop = el.GetProperty("Tags").EnumerateArray();

                foreach (var tag in prop)
                {
                    uniqueTags.Add(tag.ToString());
                }

                DateTime? PublishedAt = el.TryGetProperty("date_created", out var p) && p.ValueKind == JsonValueKind.String
                    && DateTime.TryParse(p.GetString(), out var dt) ? dt : null;

                list.Add(new DirectusCardPost(Id, Title, Slug, Description, Category, Image, [.. uniqueTags], PublishedAt));

                foreach (var tag in prop)
                {
                    uniqueTags.Add(tag.ToString());
                }

            }
        }

        _cache.Set(cacheKey, list, TimeSpan.FromMinutes(5));

        return list;
    }
    public async Task<string[]> GetAllTags(CancellationToken ct = default)
    {
        const string cacheKey = "directus_all_tags";
        if (_cache.TryGetValue(cacheKey, out string[]? cachedTags) && cachedTags is not null)
        {
            return cachedTags;
        }

        // Request only the 'Tags' field from all items to minimize data transfer.
        string url = $"{_opt.BaseUrl}/items/Posts?fields=Tags";
        using var resp = await _http.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();

        using var stream = await resp.Content.ReadAsStreamAsync(ct);
        var root = await JsonSerializer.DeserializeAsync<DirectusListResponse<JsonElement>>(stream, JsonOpts, ct);

        var uniqueTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (root?.Data != null)
        {
            foreach (var el in root.Data)
            {
                var prop = el.GetProperty("Tags").EnumerateArray();

                foreach (var tag in prop)
                {
                    uniqueTags.Add(tag.ToString());
                }

            }
        }

        var tagsArray = uniqueTags.OrderBy(t => t).ToArray();
        _cache.Set(cacheKey, tagsArray, TimeSpan.FromMinutes(5));

        return tagsArray;
    }


    public async Task<IReadOnlyList<DirectusCategory>> GetAllCategories(CancellationToken ct = default)
    {
        const string cacheKey = "directus_all_categories_v2";
        if (_cache.TryGetValue(cacheKey, out IReadOnlyList<DirectusCategory>? cachedCategories) && cachedCategories is not null)
        {
            return cachedCategories;
        }

        string url = $"{_opt.BaseUrl}/items/Categories?fields=Category,Name&sort=Name";
        using var resp = await _http.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();

        using var stream = await resp.Content.ReadAsStreamAsync(ct);
        var root = await JsonSerializer.DeserializeAsync<DirectusListResponse<JsonElement>>(stream, JsonOpts, ct);

        var uniqueCategories = new Dictionary<string, DirectusCategory>(StringComparer.OrdinalIgnoreCase);

        if (root?.Data is not null)
        {
            foreach (var el in root.Data)
            {
                var slug = el.TryGetProperty("Category", out var categoryElement) && categoryElement.ValueKind == JsonValueKind.String
                  ? categoryElement.GetString()
                  : null;

                var name = el.TryGetProperty("Name", out var nameElement) && nameElement.ValueKind == JsonValueKind.String
                  ? nameElement.GetString()
                  : null;

                if (string.IsNullOrWhiteSpace(slug))
                {
                    continue;
                }

                var displayName = string.IsNullOrWhiteSpace(name) ? slug : name;
                uniqueCategories[slug] = new DirectusCategory(slug, displayName);
            }
        }

        var result = uniqueCategories.Values
          .OrderBy(static x => x.Name, StringComparer.OrdinalIgnoreCase)
          .ToArray();

        _cache.Set(cacheKey, result, TimeSpan.FromMinutes(5));
        return result;
    }

    public async Task<bool> SubmitContactQuery(string name, string email, string message, CancellationToken ct = default)
    {
        try
        {
            var payload = new Dictionary<string, object>
            {
                ["Name"] = name,
                ["Email"] = email,
                ["Message"] = message
            };

            var url = $"{_opt.BaseUrl}/items/contactQueries";

            var content = JsonContent.Create(payload);
            using var resp = await _http.PostAsync(url, content, ct);

            resp.EnsureSuccessStatusCode();

            return true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to submit contact query: {ex.Message}");
            return false;
        }
    }




}