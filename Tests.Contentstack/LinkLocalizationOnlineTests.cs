using Apps.Contentstack.Api;
using Apps.Contentstack.LinkLocalization;
using Apps.Contentstack.Models.Response;
using Blackbird.Applications.Sdk.Common.Invocation;
using RestSharp;
using Tests.Contentstack.Base;

namespace Tests.Contentstack;

[TestClass]
public class LinkLocalizationOnlineTests : TestBaseMultipleConnections
{
    private static async Task<EntryLinkResolver> CreateResolver(InvocationContext context, string environmentName)
    {
        var creds = context.AuthenticationCredentialsProviders.ToArray();
        var client = new ContentstackClient(creds);

        var request = new ContentstackRequest("v3/environments", Method.Get, creds);
        var environments = await client.ExecuteWithErrorHandling<ListEnvironmentsResponse>(request);
        var environmentUid = environments.Environments.First(x => x.Name == environmentName).Uid;

        return new EntryLinkResolver(client, creds, environmentUid);
    }

    [TestMethod, TargetConnections]
    public async Task GetLocalePrefixes_FollowsFallbacksWithoutMaster(InvocationContext context)
    {
        var resolver = await CreateResolver(context, "production");

        CollectionAssert.AreEqual(new[] { "de-ch", "de-de" }, (await resolver.GetLocalePrefixesAsync("de-ch")).ToArray());
        CollectionAssert.AreEqual(new[] { "ar-eg", "ar-sa" }, (await resolver.GetLocalePrefixesAsync("ar-eg")).ToArray());
        Assert.AreEqual(0, (await resolver.GetLocalePrefixesAsync("en-us")).Count, "The master locale has no prefix");
    }

    [TestMethod, TargetConnections]
    public async Task Resolve_PagePublishedInTargetLocale_ReturnsPrefixedUrl(InvocationContext context)
    {
        var resolver = await CreateResolver(context, "production");

        var result = await resolver.ResolveAsync("/contact-us", "ar-sa");

        TestContext.WriteLine(result);
        Assert.AreEqual("/ar-sa/contact-us", result);
    }

    [TestMethod, TargetConnections]
    public async Task Resolve_SublocalePage_UsesOwnLocaleWhenPublishedThere(InvocationContext context)
    {
        var resolver = await CreateResolver(context, "production");

        var result = await resolver.ResolveAsync("/contact-us", "ar-eg");

        TestContext.WriteLine(result);
        Assert.AreEqual("/ar-eg/contact-us", result);
    }

    [TestMethod, TargetConnections]
    public async Task Resolve_PageOnlyPublishedInMaster_KeepsOriginalLink(InvocationContext context)
    {
        var resolver = await CreateResolver(context, "production");

        var result = await resolver.ResolveAsync("/blog/g2-winter-2027-reports", "de-ch");

        TestContext.WriteLine(result ?? "<unchanged>");
        Assert.IsNull(result);
    }

    [TestMethod, TargetConnections]
    public async Task Resolve_UnknownPath_KeepsOriginalLink(InvocationContext context)
    {
        var resolver = await CreateResolver(context, "production");

        Assert.IsNull(await resolver.ResolveAsync("/this-page-does-not-exist-" + Guid.NewGuid(), "ar-sa"));
    }

    [TestMethod, TargetConnections]
    public async Task Resolve_MasterLocale_NeedsNoLocalization(InvocationContext context)
    {
        var resolver = await CreateResolver(context, "production");

        Assert.IsNull(await resolver.ResolveAsync("/contact-us", "en-us"));
    }
}
