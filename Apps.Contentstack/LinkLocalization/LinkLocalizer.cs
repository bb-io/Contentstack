using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Apps.Contentstack.LinkLocalization;

public sealed partial class LinkLocalizer
{
    private readonly HashSet<string> _domains;
    private readonly HashSet<string> _prefixLocales;
    private readonly string _targetLocale;
    private readonly ILinkTargetResolver _resolver;
    private readonly Dictionary<string, string?> _resolved = new(StringComparer.Ordinal);

    public LinkLocalizer(IEnumerable<string>? internalDomains, string targetLocale,
        IEnumerable<string> prefixLocales, ILinkTargetResolver resolver)
    {
        _domains = new HashSet<string>(NormalizeDomains(internalDomains), StringComparer.OrdinalIgnoreCase);
        _prefixLocales = new HashSet<string>(prefixLocales, StringComparer.OrdinalIgnoreCase);
        _targetLocale = targetLocale;
        _resolver = resolver;
    }

    public async Task<string?> LocalizeAsync(string url)
    {
        if (!TryParse(url, out var origin, out var path, out var suffix))
            return null;

        var hasTrailingSlash = path.Length > 1 && path.EndsWith('/');
        var defaultLocalePath = StripLocalePrefix(NormalizePath(path));

        if (!_resolved.TryGetValue(defaultLocalePath, out var localizedPath))
        {
            localizedPath = await _resolver.ResolveAsync(defaultLocalePath, _targetLocale);
            _resolved[defaultLocalePath] = localizedPath;
        }

        if (localizedPath is null)
            return null;

        if (hasTrailingSlash && !localizedPath.EndsWith('/'))
            localizedPath += "/";

        var localized = origin + localizedPath + suffix;
        return localized == url ? null : localized;
    }

    public async Task<int> LocalizeEntryAsync(JObject entry, LinkFieldNames fields, ICollection<string> errors,
        ISet<string>? excludedFieldIds = null)
    {
        var count = 0;

        foreach (var value in CollectLinkValues(entry, fields, excludedFieldIds))
        {
            var original = (string)value.Value!;

            try
            {
                var localized = await LocalizeAsync(original);
                if (localized is null)
                    continue;

                value.Value = localized;
                count++;
            }
            catch (Exception ex)
            {
                var message = $"Link '{original}' could not be localized — {ex.Message}";
                if (!errors.Contains(message))
                    errors.Add(message);
            }
        }

        return count;
    }

    private static List<JValue> CollectLinkValues(JObject entry, LinkFieldNames fields,
        ISet<string>? excludedFieldIds)
    {
        var values = new List<JValue>();
        var seen = new HashSet<JValue>(ReferenceEqualityComparer.Instance);

        void Add(JToken? token)
        {
            if (token is JValue { Type: JTokenType.String } value && seen.Add(value))
                values.Add(value);
        }

        void AddHrefs(JToken? token)
        {
            switch (token)
            {
                case JObject link:
                    Add(link["href"]);
                    break;
                case JArray links:
                    foreach (var item in links)
                        AddHrefs(item);
                    break;
            }
        }

        void AddStrings(JToken? token)
        {
            if (token is JArray items)
            {
                foreach (var item in items)
                    Add(item);
            }
            else
                Add(token);
        }

        void Walk(JToken? token)
        {
            switch (token)
            {
                case JObject node:
                    if (node["type"] is JValue { Type: JTokenType.String } type
                        && (string?)type.Value == "a"
                        && node["attrs"] is JObject attrs)
                        Add(attrs["url"]);

                    foreach (var property in node.Properties().ToList())
                    {
                        if (excludedFieldIds?.Contains(property.Name) == true)
                            continue;

                        if (fields.LinkFields.Contains(property.Name))
                            AddHrefs(property.Value);

                        if (fields.ExternalUrlFields.Contains(property.Name))
                            AddStrings(property.Value);

                        Walk(property.Value);
                    }

                    break;
                case JArray items:
                    foreach (var item in items)
                        Walk(item);
                    break;
            }
        }

        Walk(entry);

        return values;
    }

    private bool TryParse(string url, out string origin, out string path, out string suffix)
    {
        origin = path = suffix = string.Empty;

        var value = url.Trim();
        if (value.Length == 0)
            return false;

        var suffixStart = value.IndexOfAny(['?', '#']);
        var core = suffixStart >= 0 ? value[..suffixStart] : value;
        suffix = suffixStart >= 0 ? value[suffixStart..] : string.Empty;

        if (core.StartsWith("//", StringComparison.Ordinal)
            || core.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || core.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            var authorityStart = core.IndexOf("//", StringComparison.Ordinal) + 2;
            var pathStart = core.IndexOf('/', authorityStart);
            var authority = pathStart >= 0 ? core[authorityStart..pathStart] : core[authorityStart..];

            origin = core[..(authorityStart + authority.Length)];
            path = pathStart >= 0 ? core[pathStart..] : "/";

            return _domains.Contains(HostOf(authority));
        }

        if (core.StartsWith('/'))
        {
            path = core;
            return true;
        }

        return false;
    }

    private static string HostOf(string authority)
    {
        var host = authority[(authority.LastIndexOf('@') + 1)..];
        return PortSuffix().Replace(host, string.Empty);
    }

    private static string NormalizePath(string path)
    {
        var trimmed = path.TrimEnd('/');
        return trimmed.Length == 0 ? "/" : trimmed;
    }

    private string StripLocalePrefix(string path)
    {
        var segmentEnd = path.IndexOf('/', 1);
        var first = segmentEnd < 0 ? path[1..] : path[1..segmentEnd];

        if (first.Length == 0 || !_prefixLocales.Contains(first))
            return path;

        return segmentEnd < 0 ? "/" : path[segmentEnd..];
    }

    private static IEnumerable<string> NormalizeDomains(IEnumerable<string>? domains)
    {
        foreach (var entry in domains ?? [])
        {
            foreach (var part in entry.Split([',', ';', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var domain = part.Trim();
                var schemeEnd = domain.IndexOf("://", StringComparison.Ordinal);
                if (schemeEnd >= 0)
                    domain = domain[(schemeEnd + 3)..];

                var pathStart = domain.IndexOf('/');
                if (pathStart >= 0)
                    domain = domain[..pathStart];

                domain = PortSuffix().Replace(domain, string.Empty).Trim('.');

                if (domain.Length > 0)
                    yield return domain;
            }
        }
    }

    [GeneratedRegex(@":\d+$")]
    private static partial Regex PortSuffix();
}
