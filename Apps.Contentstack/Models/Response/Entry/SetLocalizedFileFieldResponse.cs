using Blackbird.Applications.Sdk.Common;

namespace Apps.Contentstack.Models.Response.Entry;

public class SetLocalizedFileFieldResponse
{
    [Display("Entry ID")]
    public string EntryId { get; set; } = string.Empty;

    public string Locale { get; set; } = string.Empty;

    [Display("Asset UID")]
    public string AssetUid { get; set; } = string.Empty;

    [Display("Updated", Description = "False when the field already referenced this asset and nothing was saved.")]
    public bool Updated { get; set; }
}
