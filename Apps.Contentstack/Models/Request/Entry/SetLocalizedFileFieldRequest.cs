using Blackbird.Applications.Sdk.Common;

namespace Apps.Contentstack.Models.Request.Entry;

public class SetLocalizedFileFieldRequest
{
    [Display("File field path",
        Description = "UID of a single file field, or dot-separated UIDs through groups/global fields, e.g. 'json_data' or 'table.json_data'.")]
    public string FieldPath { get; set; } = string.Empty;
}
