using Newtonsoft.Json.Linq;

namespace Apps.Contentstack.LinkLocalization;

public sealed class LinkFieldNames
{
    private const string ExternalUrlSuffix = "_external_url";

    public ISet<string> LinkFields { get; } = new HashSet<string>(StringComparer.Ordinal);

    public ISet<string> ExternalUrlFields { get; } = new HashSet<string>(StringComparer.Ordinal);

    public static LinkFieldNames FromSchema(JArray? schema)
    {
        var names = new LinkFieldNames();
        Collect(schema, names);
        return names;
    }

    private static void Collect(JArray? schema, LinkFieldNames names)
    {
        if (schema is null)
            return;

        foreach (var field in schema.OfType<JObject>())
        {
            var uid = field["uid"]?.ToString();
            var type = field["data_type"]?.ToString();

            if (!string.IsNullOrEmpty(uid))
            {
                if (type == "link")
                    names.LinkFields.Add(uid);
                else if (type == "text" && IsExternalUrl(uid))
                    names.ExternalUrlFields.Add(uid);
            }

            Collect(field["schema"] as JArray, names);

            if (field["blocks"] is JArray blocks)
            {
                foreach (var block in blocks.OfType<JObject>())
                    Collect(block["schema"] as JArray, names);
            }
        }
    }

    private static bool IsExternalUrl(string uid)
        => uid == "external_url" || uid.EndsWith(ExternalUrlSuffix, StringComparison.Ordinal);
}
