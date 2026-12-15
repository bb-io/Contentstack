namespace Apps.Contentstack.LinkLocalization;

public interface ILinkTargetResolver
{
    Task<string?> ResolveAsync(string defaultLocalePath, string targetLocale);
}
