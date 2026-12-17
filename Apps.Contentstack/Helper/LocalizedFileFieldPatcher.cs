using System.Text.RegularExpressions;
using Apps.Contentstack.Actions;
using Blackbird.Applications.Sdk.Common.Exceptions;
using Newtonsoft.Json.Linq;

namespace Apps.Contentstack.Helper;

public static class LocalizedFileFieldPatcher
{
    private static readonly Regex FieldPathPattern =
        new(@"\A[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)*\z", RegexOptions.Compiled);

    public static JObject? BuildPatch(string fieldPath, string assetUid, string locale, string entryUid,
        JObject? current, JArray? schema)
    {
        if (string.IsNullOrWhiteSpace(assetUid))
            throw new PluginMisconfigurationException("'Asset' input is required.");

        if (string.IsNullOrWhiteSpace(locale))
            throw new PluginMisconfigurationException("'Locale' input is required.");

        if (!FieldPathPattern.IsMatch(fieldPath ?? string.Empty))
            throw new PluginMisconfigurationException(
                "'File field path' must be a field UID or dot-separated field UIDs (e.g. group_uid.file_uid). Indexes and wildcards are not supported.");

        if (current is null || (string?)current["uid"] != entryUid)
            throw new PluginMisconfigurationException(
                $"Entry '{entryUid}' was not found. Nothing was written.");

        var actualLocale = (string?)current["locale"];
        if (!string.Equals(actualLocale, locale, StringComparison.OrdinalIgnoreCase))
            throw new PluginMisconfigurationException(
                $"Entry '{entryUid}' is not localized to '{locale}' (Contentstack returned '{actualLocale}', i.e. a fallback language). Nothing was written.");

        var parts = fieldPath!.Split('.');
        JToken? existing = current;
        var currentSchema = schema;
        JObject? rootField = null;

        for (var i = 0; i < parts.Length; i++)
        {
            var key = parts[i];
            var field = currentSchema?.OfType<JObject>().SingleOrDefault(f => (string?)f["uid"] == key);
            if (field is null)
                throw new PluginMisconfigurationException(
                    $"Field '{key}' (in path '{fieldPath}') does not exist in the content type. Nothing was written.");

            if ((bool?)field["non_localizable"] == true)
                throw new PluginMisconfigurationException(
                    $"Field '{key}' is not localizable, so it can't have a different value per locale. Nothing was written.");

            if ((bool?)field["multiple"] == true)
                throw new PluginMisconfigurationException(
                    $"Field '{key}' accepts multiple values. Only single-value fields are supported. Nothing was written.");

            var dataType = (string?)field["data_type"];
            var isLeaf = i == parts.Length - 1;
            if (i == 0) rootField = field;

            if (isLeaf)
            {
                if (dataType != "file")
                    throw new PluginMisconfigurationException($"Field '{key}' is not a file field. Nothing was written.");

                var value = existing?[key];
                var currentUid = value is JObject asset ? (string?)asset["uid"] : value?.Type == JTokenType.String ? (string?)value : null;
                if (currentUid == assetUid)
                    return null;

                continue;
            }

            if (dataType is not ("group" or "global_field"))
                throw new PluginMisconfigurationException(
                    $"Field '{key}' is not a group, so '{parts[i + 1]}' can't be inside it. Nothing was written.");

            existing = existing?[key] as JObject
                       ?? throw new PluginMisconfigurationException(
                           $"Group '{key}' has no value in locale '{locale}'. Nothing was written.");
            currentSchema = field["schema"] as JArray;
        }

        return new JObject { [parts[0]] = BuildRootValue(parts, assetUid, current, rootField!) };
    }

    private static JToken BuildRootValue(string[] parts, string assetUid, JObject current, JObject rootField)
    {
        if (parts.Length == 1)
            return assetUid;

        var group = (JObject)current[parts[0]]!.DeepClone();

        var fileFieldUids = (rootField["schema"] as JArray)?
            .Descendants()
            .OfType<JObject>()
            .Where(f => (string?)f["data_type"] == "file" && f["uid"] != null)
            .Select(f => (string)f["uid"]!)
            .Distinct()
            .ToList() ?? [];
        fileFieldUids.ForEach(uid => EntriesActions.DowngradeFilePropertyByName(group, uid));

        var target = group;
        for (var i = 1; i < parts.Length - 1; i++)
            target = (JObject)target[parts[i]]!;

        target[parts[^1]] = assetUid;
        return group;
    }
}
