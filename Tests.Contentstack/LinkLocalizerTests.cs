using Apps.Contentstack.LinkLocalization;
using Newtonsoft.Json.Linq;

namespace Tests.Contentstack;

[TestClass]
public class LinkLocalizerTests
{
    private sealed class FakeResolver(Dictionary<string, string?> map) : ILinkTargetResolver
    {
        public List<string> Calls { get; } = [];

        public Task<string?> ResolveAsync(string defaultLocalePath, string targetLocale)
        {
            Calls.Add(defaultLocalePath);
            if (defaultLocalePath == "/boom")
                throw new InvalidOperationException("lookup failed");

            return Task.FromResult(map.GetValueOrDefault(defaultLocalePath));
        }
    }

    private static readonly Dictionary<string, string?> Pages = new()
    {
        ["/contact-us"] = "/ar-sa/contact-us",
        ["/pricing"] = "/ar-sa/الأسعار",
        ["/"] = "/ar-sa",
        ["/blog/post"] = "/ar-sa/blog/post"
    };

    private static LinkLocalizer Create(FakeResolver? resolver = null, string[]? domains = null,
        string[]? prefixes = null)
        => new(domains ?? ["example.com", "www.example.com"], "ar-sa", prefixes ?? ["ar-sa"],
            resolver ?? new FakeResolver(Pages));

    [TestMethod]
    [DataRow("https://example.com/contact-us", "https://example.com/ar-sa/contact-us")]
    [DataRow("https://www.example.com/contact-us", "https://www.example.com/ar-sa/contact-us")]
    [DataRow("HTTPS://EXAMPLE.COM/contact-us", "HTTPS://EXAMPLE.COM/ar-sa/contact-us")]
    [DataRow("/contact-us", "/ar-sa/contact-us")]
    [DataRow("//example.com/contact-us", "//example.com/ar-sa/contact-us")]
    [DataRow("https://example.com:443/contact-us", "https://example.com:443/ar-sa/contact-us")]
    [DataRow("https://example.com", "https://example.com/ar-sa")]
    [DataRow("https://example.com/", "https://example.com/ar-sa")]
    public async Task Localize_InternalLink_PointsToLocalizedPage(string url, string expected)
        => Assert.AreEqual(expected, await Create().LocalizeAsync(url));

    [TestMethod]
    public async Task Localize_KeepsQueryAndAnchor()
    {
        Assert.AreEqual("https://example.com/ar-sa/contact-us?a=1&b=2#form",
            await Create().LocalizeAsync("https://example.com/contact-us?a=1&b=2#form"));
        Assert.AreEqual("/ar-sa/contact-us#form", await Create().LocalizeAsync("/contact-us#form"));
    }

    [TestMethod]
    public async Task Localize_KeepsTrailingSlash()
        => Assert.AreEqual("https://example.com/ar-sa/contact-us/",
            await Create().LocalizeAsync("https://example.com/contact-us/"));

    [TestMethod]
    [DataRow("https://google.com/contact-us")]
    [DataRow("https://support.example.com/contact-us")]
    [DataRow("https://notexample.com/contact-us")]
    [DataRow("https://example.com.evil.io/contact-us")]
    [DataRow("mailto:hello@example.com")]
    [DataRow("tel:+123456")]
    [DataRow("#contact")]
    [DataRow("contact-us")]
    [DataRow("")]
    [DataRow("   ")]
    public async Task Localize_ExternalOrNonPageLink_IsUntouched(string url)
    {
        var resolver = new FakeResolver(Pages);

        Assert.IsNull(await Create(resolver).LocalizeAsync(url));
        Assert.AreEqual(0, resolver.Calls.Count, "Nothing should be looked up for a link that is not internal");
    }

    [TestMethod]
    public async Task Localize_NoDomains_OnlyRelativeLinksAreInternal()
    {
        var localizer = Create(domains: []);

        Assert.IsNull(await localizer.LocalizeAsync("https://example.com/contact-us"));
        Assert.AreEqual("/ar-sa/contact-us", await localizer.LocalizeAsync("/contact-us"));
    }

    [TestMethod]
    public async Task Localize_DomainsAreNormalized()
    {
        var localizer = Create(domains: ["https://Example.com/", "www.example.com:8080, support.example.com"]);

        Assert.IsNotNull(await localizer.LocalizeAsync("https://example.com/contact-us"));
        Assert.IsNotNull(await localizer.LocalizeAsync("https://www.example.com/contact-us"));
        Assert.IsNotNull(await localizer.LocalizeAsync("https://support.example.com/contact-us"));
        Assert.IsNull(await localizer.LocalizeAsync("https://shop.example.com/contact-us"));
    }

    [TestMethod]
    public async Task Localize_UnpublishedDestination_KeepsOriginalLink()
        => Assert.IsNull(await Create().LocalizeAsync("https://example.com/not-published"));

    [TestMethod]
    public async Task Localize_AlreadyLocalizedLink_IsLeftAlone()
        => Assert.IsNull(await Create().LocalizeAsync("https://example.com/ar-sa/contact-us"));

    [TestMethod]
    public async Task Localize_PrefixOfFallbackLocale_IsReplaced()
    {
        // ar-eg falls back to ar-sa: a link localized to the fallback on an earlier run is looked up by its real path.
        var localizer = new LinkLocalizer(["example.com"], "ar-eg", ["ar-eg", "ar-sa"],
            new FakeResolver(new() { ["/contact-us"] = "/ar-eg/contact-us" }));

        Assert.AreEqual("https://example.com/ar-eg/contact-us",
            await localizer.LocalizeAsync("https://example.com/ar-sa/contact-us"));
    }

    [TestMethod]
    public async Task Localize_OtherLocalePrefix_IsNotStripped()
    {
        var resolver = new FakeResolver(Pages);

        Assert.IsNull(await Create(resolver).LocalizeAsync("https://example.com/de-de/contact-us"));
        CollectionAssert.AreEqual(new[] { "/de-de/contact-us" }, resolver.Calls);
    }

    [TestMethod]
    public async Task Localize_SamePathIsResolvedOnce()
    {
        var resolver = new FakeResolver(Pages);
        var localizer = Create(resolver);

        await localizer.LocalizeAsync("https://example.com/contact-us");
        await localizer.LocalizeAsync("/contact-us?x=1");
        await localizer.LocalizeAsync("https://www.example.com/contact-us/");

        Assert.AreEqual(1, resolver.Calls.Count);
    }

    [TestMethod]
    public async Task LocalizeEntry_FindsLinksInRichTextLinkFieldsAndExternalUrls()
    {
        var entry = JObject.Parse("""
        {
          "title": "x",
          "body": {
            "type": "doc",
            "children": [
              { "type": "p", "children": [
                { "text": "see " },
                { "type": "a", "attrs": { "url": "https://example.com/contact-us" }, "children": [ { "text": "us" } ] },
                { "type": "a", "attrs": { "url": "https://google.com" }, "children": [ { "text": "g" } ] }
              ] }
            ]
          },
          "group": [
            { "cta": { "title": "t", "href": "/pricing" }, "customer_story_external_url": "https://example.com/blog/post" },
            { "cta": { "title": "t", "href": "https://example.org" }, "customer_story_external_url": "" }
          ],
          "links": [ { "title": "a", "href": "https://www.example.com/contact-us" } ],
          "feed_url": "https://example.com/contact-us",
          "image": { "type": "a", "attrs": { "url": "" } }
        }
        """);
        var fields = new LinkFieldNames();
        fields.LinkFields.Add("cta");
        fields.LinkFields.Add("links");
        fields.ExternalUrlFields.Add("customer_story_external_url");
        var errors = new List<string>();

        var count = await Create().LocalizeEntryAsync(entry, fields, errors);

        Assert.AreEqual(4, count);
        Assert.AreEqual(0, errors.Count);
        Assert.AreEqual("https://example.com/ar-sa/contact-us",
            (string?)entry.SelectToken("body.children[0].children[1].attrs.url"));
        Assert.AreEqual("https://google.com", (string?)entry.SelectToken("body.children[0].children[2].attrs.url"));
        Assert.AreEqual("/ar-sa/الأسعار", (string?)entry.SelectToken("group[0].cta.href"));
        Assert.AreEqual("https://example.com/ar-sa/blog/post", (string?)entry.SelectToken("group[0].customer_story_external_url"));
        Assert.AreEqual("https://example.org", (string?)entry.SelectToken("group[1].cta.href"));
        Assert.AreEqual("https://www.example.com/ar-sa/contact-us", (string?)entry.SelectToken("links[0].href"));
        Assert.AreEqual("https://example.com/contact-us", (string?)entry["feed_url"], "Fields that are not links to pages stay as they are");
    }

    [TestMethod]
    public async Task LocalizeEntry_ExcludedFields_AreLeftUntouchedWithEverythingInside()
    {
        var entry = JObject.Parse("""
        {
          "body": { "type": "doc", "children": [
            { "type": "a", "attrs": { "url": "https://example.com/contact-us" } } ] },
          "intro": { "type": "doc", "children": [
            { "type": "a", "attrs": { "url": "https://example.com/contact-us" } } ] },
          "cta": { "title": "t", "href": "/pricing" },
          "cta_external_url": "https://example.com/contact-us",
          "group": [ { "cta": { "title": "t", "href": "/pricing" }, "cta_external_url": "https://example.com/contact-us" } ]
        }
        """);
        var fields = new LinkFieldNames();
        fields.LinkFields.Add("cta");
        fields.ExternalUrlFields.Add("cta_external_url");
        var errors = new List<string>();

        var count = await Create().LocalizeEntryAsync(entry, fields, errors,
            new HashSet<string> { "body", "cta_external_url" });

        Assert.AreEqual(3, count);
        Assert.AreEqual("https://example.com/contact-us", (string?)entry.SelectToken("body.children[0].attrs.url"));
        Assert.AreEqual("https://example.com/contact-us", (string?)entry["cta_external_url"]);
        Assert.AreEqual("https://example.com/contact-us",
            (string?)entry.SelectToken("group[0].cta_external_url"), "Excluded by field id at any depth");
        Assert.AreEqual("https://example.com/ar-sa/contact-us", (string?)entry.SelectToken("intro.children[0].attrs.url"));
        Assert.AreEqual("/ar-sa/الأسعار", (string?)entry.SelectToken("cta.href"));
        Assert.AreEqual("/ar-sa/الأسعار", (string?)entry.SelectToken("group[0].cta.href"));
    }

    [TestMethod]
    public async Task LocalizeEntry_LookupFailure_KeepsLinkAndReportsOnce()
    {
        var entry = JObject.Parse("""
        { "a": { "type": "a", "attrs": { "url": "https://example.com/boom" } },
          "b": { "type": "a", "attrs": { "url": "https://example.com/boom" } },
          "c": { "type": "a", "attrs": { "url": "https://example.com/contact-us" } } }
        """);
        var errors = new List<string>();

        var count = await Create().LocalizeEntryAsync(entry, new LinkFieldNames(), errors);

        Assert.AreEqual(1, count, "A failing link must not stop the others");
        Assert.AreEqual("https://example.com/boom", (string?)entry.SelectToken("a.attrs.url"));
        Assert.AreEqual(1, errors.Count);
        StringAssert.Contains(errors[0], "lookup failed");
    }

    [TestMethod]
    public void LinkFieldNames_FromSchema_FindsFieldsInGroupsBlocksAndGlobalFields()
    {
        var schema = JArray.Parse("""
        [
          { "uid": "title", "data_type": "text" },
          { "uid": "external_url", "data_type": "text" },
          { "uid": "intro_link", "data_type": "link" },
          { "uid": "feed_url", "data_type": "text" },
          { "uid": "group", "data_type": "group", "schema": [
              { "uid": "customer_story_external_url", "data_type": "text" } ] },
          { "uid": "modules", "data_type": "blocks", "blocks": [
              { "uid": "hero", "schema": [ { "uid": "cta", "data_type": "link" } ] } ] },
          { "uid": "seo", "data_type": "global_field", "schema": [
              { "uid": "canonical_external_url", "data_type": "text" } ] }
        ]
        """);

        var fields = LinkFieldNames.FromSchema(schema);

        CollectionAssert.AreEquivalent(new[] { "intro_link", "cta" }, fields.LinkFields.ToArray());
        CollectionAssert.AreEquivalent(
            new[] { "external_url", "customer_story_external_url", "canonical_external_url" },
            fields.ExternalUrlFields.ToArray());
    }
}
