using Apps.Contentstack.Api;
using Apps.Contentstack.Models.Response;
using Blackbird.Applications.Sdk.Common.Authentication;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RestSharp;

namespace Apps.Contentstack.LinkLocalization;

/// <summary>
/// Finds the entry a default-locale URL belongs to and where that entry lives in the target locale. A page counts
/// as live when its entry is published to the given environment in that locale. When it is not, the locale's
/// fallback chain is followed (de-ch → de-de), which is how a blog that is published once per language is reached
/// from the language's other locales. Reaching the master locale means there is nothing to localize.
/// </summary>
public sealed class EntryLinkResolver(
    ContentstackClient client,
    IEnumerable<AuthenticationCredentialsProvider> creds,
    string environmentUid) : ILinkTargetResolver
{
    private readonly AuthenticationCredentialsProvider[] _creds = creds.ToArray();
    private readonly Dictionary<string, PageMatch?> _matches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _localizedUrls = new(StringComparer.Ordinal);
    private Dictionary<string, string?>? _fallbacks;
    private List<string>? _urlContentTypes;

    private sealed record PageMatch(string ContentTypeId, string EntryId, HashSet<string> PublishedLocales);

    /// <summary>The target locale followed by its fallbacks, without the master locale.</summary>
    public async Task<IReadOnlyList<string>> GetLocalePrefixesAsync(string locale)
    {
        var fallbacks = await GetFallbacksAsync();
        var chain = new List<string>();
        var current = locale;

        while (current is not null && !chain.Contains(current, StringComparer.OrdinalIgnoreCase))
        {
            if (fallbacks.TryGetValue(current, out var fallback) && fallback is null)
                break; // master locale

            chain.Add(current);
            current = fallbacks.GetValueOrDefault(current);
        }

        return chain;
    }

    public async Task<string?> ResolveAsync(string defaultLocalePath, string targetLocale)
    {
        var chain = await GetLocalePrefixesAsync(targetLocale);
        if (chain.Count == 0)
            return null;

        var match = await FindPageAsync(defaultLocalePath);
        if (match is null)
            return null;

        foreach (var locale in chain)
        {
            if (!match.PublishedLocales.Contains(locale))
                continue;

            var url = await GetLocalizedUrlAsync(match, locale);
            if (url is null)
                continue;

            return url == "/" ? $"/{locale}" : $"/{locale}{url}";
        }

        return null;
    }

    private async Task<PageMatch?> FindPageAsync(string path)
    {
        if (_matches.TryGetValue(path, out var cached))
            return cached;

        PageMatch? found = null;

        foreach (var contentTypeId in await GetUrlContentTypesAsync())
        {
            var request = new ContentstackRequest($"v3/content_types/{contentTypeId}/entries", Method.Get, _creds)
                .AddQueryParameter("query", new JObject { ["url"] = path }.ToString(Formatting.None))
                .AddQueryParameter("include_publish_details", "true")
                .AddQueryParameter("limit", "1");

            var response = await client.ExecuteWithErrorHandling<JObject>(request);

            if (response["entries"] is JArray { Count: > 0 } entries && entries[0] is JObject entry)
            {
                found = new PageMatch(contentTypeId, entry["uid"]!.ToString(), PublishedLocales(entry));
                break;
            }
        }

        _matches[path] = found;
        return found;
    }

    private HashSet<string> PublishedLocales(JObject entry)
    {
        IEnumerable<JObject> details = entry["publish_details"] switch
        {
            JArray array => array.OfType<JObject>(),
            JObject single => [single],
            _ => []
        };

        return details
            .Where(x => x["environment"]?.ToString() == environmentUid)
            .Select(x => x["locale"]?.ToString())
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private async Task<string?> GetLocalizedUrlAsync(PageMatch match, string locale)
    {
        var key = $"{match.EntryId}:{locale}";
        if (_localizedUrls.TryGetValue(key, out var cached))
            return cached;

        var request = new ContentstackRequest($"v3/content_types/{match.ContentTypeId}/entries/{match.EntryId}",
            Method.Get, _creds).AddQueryParameter("locale", locale);
        var response = await client.ExecuteWithErrorHandling<JObject>(request);

        string? url = null;
       
        if (response["entry"] is JObject entry
            && string.Equals(entry["locale"]?.ToString(), locale, StringComparison.OrdinalIgnoreCase))
        {
            var value = entry["url"]?.ToString()?.Trim();
            if (!string.IsNullOrEmpty(value))
            {
                value = "/" + value.Trim('/');
                url = value;
            }
        }

        _localizedUrls[key] = url;
        return url;
    }

    private async Task<Dictionary<string, string?>> GetFallbacksAsync()
    {
        if (_fallbacks is not null)
            return _fallbacks;

        var request = new ContentstackRequest("v3/locales", Method.Get, _creds)
            .AddQueryParameter("include_count", "false");
        var response = await client.ExecuteWithErrorHandling<ListLocalesResponse>(request);

        _fallbacks = response.Locales.ToDictionary(
            x => x.Code,
            x => string.IsNullOrWhiteSpace(x.FallbackLocale) ? null : x.FallbackLocale,
            StringComparer.OrdinalIgnoreCase);

        return _fallbacks;
    }

    private async Task<List<string>> GetUrlContentTypesAsync()
    {
        if (_urlContentTypes is not null)
            return _urlContentTypes;

        var request = new ContentstackRequest("v3/content_types", Method.Get, _creds);
        var contentTypes = await client.Paginate<JObject, JToken>(request, x => x["content_types"] as JArray);

        _urlContentTypes = contentTypes
            .OfType<JObject>()
            .Where(x => x["schema"] is JArray schema && schema.OfType<JObject>().Any(IsUrlField))
            .Select(x => x["uid"]!.ToString())
            .ToList();

        return _urlContentTypes;
    }

    private static bool IsUrlField(JObject field)
        => field["uid"]?.ToString() == "url" && field["data_type"]?.ToString() == "text";
}
