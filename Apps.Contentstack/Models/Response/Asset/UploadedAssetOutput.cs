using Blackbird.Applications.Sdk.Common;

namespace Apps.Contentstack.Models.Response.Asset;

public class UploadedAssetOutput
{
    [Display("Asset UID")]
    public string AssetUid { get; set; } = string.Empty;
}
