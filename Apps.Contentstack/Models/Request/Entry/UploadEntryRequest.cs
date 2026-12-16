using Apps.Contentstack.DataSourceHandlers;
using Apps.Contentstack.DataSourceHandlers.Entry;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Dynamic;
using Blackbird.Applications.Sdk.Common.Files;
using Blackbird.Applications.SDK.Blueprints.Interfaces.CMS;

namespace Apps.Contentstack.Models.Request.Entry;

public class UploadEntryRequest : IUploadContentInput
{
    [Display("Entry ID")]
    [DataSource(typeof(SimpleEntryDataHandler))]
    public string? ContentId { get; set; }

    [Display("Content type ID")]
    [DataSource(typeof(ContentTypeDataHandler))]
    public string? ContentTypeId { get; set; }

    [Display("Content")]
    public FileReference Content { get; set; }

    [Display("Locale")]
    [DataSource(typeof(LanguageDataHandler))]
    public string? Locale { get; set; }

    [Display("Source locale", Description = "Locale the file was translated from. References, assets, numbers, booleans, dates, taxonomies and the list of modular blocks are copied from this locale's entry before the translations are applied. Defaults to the master locale.")]
    [DataSource(typeof(LanguageDataHandler))]
    public string? SourceLocale { get; set; }

    [Display("Update URL", Description = "If set to false, the existing URL of the target entry is preserved, regardless of the value in the uploaded file or the source entry. Defaults to true.")]
    public bool? UpdateUrl { get; set; }

    [Display("Localize links", Description = "If enabled, internal links in rich text, link fields and '*_external_url' fields are pointed to the localized page, provided that page is published in the target locale. Links whose localized page is not published stay unchanged, so running the action again later picks them up. Fields listed in 'Exclude field IDs from sync' when the file was downloaded are skipped. Defaults to false.")]
    public bool? LocalizeLinks { get; set; }

    [Display("Internal domains", Description = "Domains whose links are localized, for example 'example.com' and 'www.example.com'. Relative links starting with '/' are always treated as internal. Only used when 'Localize links' is enabled.")]
    public IEnumerable<string>? InternalDomains { get; set; }

    [Display("Link environment", Description = "A localized page counts as published when its entry is published to this environment in the target locale. Required when 'Localize links' is enabled.")]
    [DataSource(typeof(EnvironmentNameDataHandler))]
    public string? LinkEnvironment { get; set; }
}
