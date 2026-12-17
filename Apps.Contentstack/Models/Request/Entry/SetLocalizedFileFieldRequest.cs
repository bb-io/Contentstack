using Apps.Contentstack.DataSourceHandlers;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Dynamic;

namespace Apps.Contentstack.Models.Request.Entry;

public class SetLocalizedFileFieldRequest
{
    [Display("Locale", Description = "Target locale of the entry whose file field should be updated.")]
    [DataSource(typeof(LanguageDataHandler))]
    public string Locale { get; set; } = string.Empty;

    [Display("File field path",
        Description = "UID of a single file field, or dot-separated UIDs through groups/global fields, e.g. 'json_data' or 'table.json_data'.")]
    public string FieldPath { get; set; } = string.Empty;
}
