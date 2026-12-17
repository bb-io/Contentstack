using Apps.Contentstack.Api;
using Apps.Contentstack.Constants;
using Apps.Contentstack.DataSourceHandlers;
using Apps.Contentstack.HtmlConversion;
using Apps.Contentstack.Invocables;
using Apps.Contentstack.LinkLocalization;
using Apps.Contentstack.Models.Entities;
using Apps.Contentstack.Models.Request;
using Apps.Contentstack.Models.Request.Entry;
using Apps.Contentstack.Models.Request.Property;
using Apps.Contentstack.Models.Request.Workflow;
using Apps.Contentstack.Models.Response;
using Apps.Contentstack.Models.Response.ContentType;
using Apps.Contentstack.Models.Response.Entry;
using Apps.Contentstack.Models.Response.Property;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Actions;
using Blackbird.Applications.Sdk.Common.Dynamic;
using Blackbird.Applications.Sdk.Common.Exceptions;
using Blackbird.Applications.Sdk.Common.Invocation;
using Blackbird.Applications.Sdk.Utils.Extensions.Files;
using Blackbird.Applications.Sdk.Utils.Extensions.Http;
using Blackbird.Applications.Sdk.Utils.Extensions.Sdk;
using Blackbird.Applications.Sdk.Utils.Extensions.String;
using Blackbird.Applications.SDK.Blueprints;
using Blackbird.Applications.SDK.Extensions.FileManagement.Interfaces;
using Blackbird.Filters.Constants;
using Blackbird.Filters.Extensions;
using Blackbird.Filters.Transformations;
using Blackbird.Filters.Xliff.Xliff1;
using Blackbird.Filters.Xliff.Xliff2;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RestSharp;
using System.Globalization;
using System.Net.Mime;
using System.Text;
using Apps.Contentstack.Extensions;
using Apps.Contentstack.Helper;

namespace Apps.Contentstack.Actions;

[ActionList("Entries")]
public class EntriesActions(InvocationContext invocationContext, IFileManagementClient fileManagementClient)
    : AppInvocable(invocationContext)
{
    [Action("Calculate all entries", Description = "Calculate all entries")]
    public async Task<CalculateAllEntriesResponse> CalculateAllEntries([ActionParameter] CalculateEntriesRequest request)
    {
        var contentTypes = await new ContentTypesActions(InvocationContext).ListContentTypes(null);
        var entries = new List<EntryEntity>();

        foreach (var contentType in contentTypes.Items)
        {
            if (request.ContentTypes != null && request.ContentTypes.Any() &&
                !request.ContentTypes.Contains(contentType.Uid))
            {
                continue;
            }

            var result = await SearchEntries(new()
            {
                ContentTypeIds = new[] { contentType.Uid }
            }, new(), new(), new(), new(), new(), new());

            bool isWorkflowStageFilterProvided = request.WorkflowStages != null && request.WorkflowStages.Any();
            if (isWorkflowStageFilterProvided)
            {
                var entriesFiltered = result.Entries.Where(x => request.WorkflowStages.Contains(x.Workflow?.Uid))
                    .ToArray();
                entries.AddRange(entriesFiltered);
            }
            else
            {
                entries.AddRange(result.Entries);
            }
        }

        return new()
        {
            EntriesCount = entries.Count
        };
    }

    [BlueprintActionDefinition(BlueprintAction.SearchContent)]
    [Action("Search entries", Description = "Search for entries based on the provided filters")]
    public async Task<ListEntriesResponse> SearchEntries(
        [ActionParameter] SearchEntriesRequest searchRequest,
        [ActionParameter] WorkflowStageFilterRequest workflowFilter,
        [ActionParameter] LocaleRequest locale,
        [ActionParameter] TagFilterRequest tagFilter,
        [ActionParameter] UpdatedAtFilterRequest updatedAtFilter,
        [ActionParameter] UpdatedByFilterRequest updatedByFilter,
        [ActionParameter] PublishedByFilterRequest publishedByFilter)
    {
        var excludedPublisherUserIds = (publishedByFilter?.ExcludedPublisherUserIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToArray();
        var contentTypeIds = searchRequest.ContentTypeIds?.ToArray();
        if (contentTypeIds == null || contentTypeIds.Length == 0)
        {
            var contentTypes = await new ContentTypesActions(InvocationContext).ListContentTypes(null);
            contentTypeIds = contentTypes.Items.Select(x => x.Uid).ToArray();
        }
        

        var allEntries = new List<EntryEntity>();

        foreach (var contentTypeId in contentTypeIds)
        {
            var endpoint = $"v3/content_types/{contentTypeId}/entries"
                .SetQueryParameter("include_workflow", "true");

            if (updatedByFilter?.ExcludedUserIds != null && updatedByFilter.ExcludedUserIds.Any())
            {
                var excludedArray = updatedByFilter.ExcludedUserIds.Where(id => !string.IsNullOrWhiteSpace(id)).ToArray();
                if (excludedArray.Length > 0)
                {
                    var queryJson = JsonConvert.SerializeObject(new
                    {
                        updated_by = new Dictionary<string, object>
                        {
                            { "$nin", excludedArray }
                        }
                    });

                    endpoint = endpoint.SetQueryParameter("query", queryJson);
                }
            }

            if (!string.IsNullOrWhiteSpace(locale.Locale))
                endpoint = endpoint.SetQueryParameter("locale", locale.Locale);

            if (!string.IsNullOrWhiteSpace(searchRequest.Environment))
                endpoint = endpoint.SetQueryParameter("environment", searchRequest.Environment);

            if (excludedPublisherUserIds.Length > 0)
                endpoint = endpoint.SetQueryParameter("include_publish_details", "true");

            var request = new ContentstackRequest(endpoint, Method.Get, Creds);
            var result = await Client.ExecuteWithErrorHandling<ListEntriesResponse>(request);
            var entriesForContentType = (result.Entries ?? Enumerable.Empty<EntryEntity>())
                .Select(entry =>
                {
                    entry.ContentTypeId = string.IsNullOrWhiteSpace(entry.ContentTypeId)
                        ? contentTypeId
                        : entry.ContentTypeId;
                    return entry;
                });

            allEntries.AddRange(entriesForContentType);
        }

        var entries = allEntries
            .Where(x => workflowFilter.WorkflowStageId is null || x.Workflow?.Uid == workflowFilter.WorkflowStageId);

        if (!string.IsNullOrWhiteSpace(tagFilter.Tag))
        {
            entries = entries.Where(x => x.Tags != null && x.Tags.Any(t => t.Equals(tagFilter.Tag, StringComparison.OrdinalIgnoreCase)));
        }

        if (updatedAtFilter.UpdatedAfter.HasValue)
        {
            entries = entries.Where(x => x.UpdatedAt >= updatedAtFilter.UpdatedAfter.Value);
        }

        if (updatedAtFilter.UpdatedBefore.HasValue)
        {
            entries = entries.Where(x => x.UpdatedAt <= updatedAtFilter.UpdatedBefore.Value);
        }

        if (excludedPublisherUserIds.Length > 0)
        {
            var environmentUid = await GetEnvironmentUidByName(searchRequest.Environment);
            entries = entries.Where(x =>
                !PublishDetailsFilter.IsPublishedByAny(x, excludedPublisherUserIds, environmentUid, locale.Locale));
        }

        var filteredEntries = entries.ToArray();

        return new ListEntriesResponse
        {
            Entries = filteredEntries,
            Count = filteredEntries.Length
        };
    }

    [Action("Set localized file field",
        Description = "Point a single file field of an existing localized entry to an asset (e.g. a translated file). " +
                      "Only that field is updated and the entry is saved as a draft, not published. " +
                      "Fails without writing if the entry is not localized to the selected locale.")]
    public async Task<SetLocalizedFileFieldResponse> SetLocalizedFileField(
        [ActionParameter] EntryRequest entry,
        [ActionParameter] LocaleRequest locale,
        [ActionParameter] Models.Request.Asset.AssetRequest asset,
        [ActionParameter] SetLocalizedFileFieldRequest input)
    {
        if (string.IsNullOrWhiteSpace(entry.ContentTypeId))
            throw new PluginMisconfigurationException("'Content type ID' input is required.");
        if (string.IsNullOrWhiteSpace(entry.ContentId))
            throw new PluginMisconfigurationException("'Entry ID' input is required.");
        if (string.IsNullOrWhiteSpace(locale.Locale))
            throw new PluginMisconfigurationException("'Locale' input is required.");

        var contentType = await GetContentType(entry.ContentTypeId);
        var current = await GetEntryJObject(entry.ContentTypeId, entry.ContentId, locale.Locale);

        var response = new SetLocalizedFileFieldResponse
        {
            EntryId = entry.ContentId,
            Locale = locale.Locale,
            AssetUid = asset.AssetId
        };

        var patch = LocalizedFileFieldPatcher.BuildPatch(input.FieldPath, asset.AssetId, locale.Locale,
            entry.ContentId, current, contentType.Schema);
        if (patch is null)
            return response; // Already points to this asset: don't create a new draft version.

        var endpoint = $"v3/content_types/{entry.ContentTypeId}/entries/{entry.ContentId}"
            .SetQueryParameter("locale", locale.Locale);
        var request = new ContentstackRequest(endpoint, Method.Put, Creds)
            .WithJsonBody(new { entry = patch });
        await Client.ExecuteWithErrorHandling(request);

        var saved = await GetEntryJObject(entry.ContentTypeId, entry.ContentId, locale.Locale);
        var stillPending = LocalizedFileFieldPatcher.BuildPatch(input.FieldPath, asset.AssetId, locale.Locale,
            entry.ContentId, saved, contentType.Schema);
        if (stillPending is not null)
            throw new PluginApplicationException(
                $"The entry was saved, but field '{input.FieldPath}' does not reference asset '{asset.AssetId}' when read back. Check the entry in Contentstack before publishing.");

        response.Updated = true;
        return response;
    }

    [Action("Get entry locales", Description = "Get all locales that an entry exists in")]
    public async Task<GetEntryLocalesResponse> GetEntryLocales([ActionParameter] EntryRequest input)
    {
        var endpoint = $"v3/content_types/{input.ContentTypeId}/entries/{input.ContentId}/locales";
        var request = new ContentstackRequest(endpoint, Method.Get, Creds);
        return await Client.ExecuteWithErrorHandling<GetEntryLocalesResponse>(request);
    }

    [Action("Get entry references", Description = "Get entry IDs and content type IDs where a specific entry is referenced")]
    public async Task<GetEntryReferencesResponse> GetEntryReferences(
        [ActionParameter] EntryRequest input,
        [ActionParameter] ExcludeContentTypesRequest excludeContentTypes)
    {
        var endpoint = $"v3/content_types/{input.ContentTypeId}/entries/{input.ContentId}/references";
        var request = new ContentstackRequest(endpoint, Method.Get, Creds);
        var response = await Client.ExecuteWithErrorHandling<GetEntryReferencesResponse>(request);

        response.References = ContentTypeExclusionFilter
            .FilterReferences(response.References, excludeContentTypes.ExcludeContentTypeIds)
            .ToList();

        return response;
    }

    [Action("Get entry", Description = "Get details of a specific entry")]
    public async Task<SingleEntryEntity> GetEntry(
        [ActionParameter] EntryRequest input,
        [ActionParameter] LocaleRequest locale,
        [ActionParameter] FileExtensionRequest fileExtension)
    {
        var endpoint = $"v3/content_types/{input.ContentTypeId}/entries/{input.ContentId}"
            .SetQueryParameter("include_workflow", "true");

        if (!string.IsNullOrWhiteSpace(locale.Locale))
            endpoint = endpoint.SetQueryParameter("locale", locale.Locale);

        var request = new ContentstackRequest(endpoint, Method.Get, Creds);
        var response = await Client.ExecuteWithErrorHandling(request);
        
        var jObject = (JObject)JsonConvert.DeserializeObject(response.Content!)!;
        var entryJObject = jObject["entry"] as JObject;
        var assetIds = entryJObject.ExtractAssetIds(fileExtension.FileExtension);

        var entry = JsonConvert.DeserializeObject<EntryResponse>(response.Content!)!;
        entry.Entry.ContentTypeId = string.IsNullOrWhiteSpace(entry.Entry.ContentTypeId)
            ? input.ContentTypeId
            : entry.Entry.ContentTypeId;
        return new SingleEntryEntity(entry.Entry, assetIds);
    }

    [Action("Publish entry", Description = "Publish a specific entry based on ID")]
    public async Task<NoticeResponse> PublishEntry(
        [ActionParameter] EntryRequest input,
        [ActionParameter] PublishEntryRequest publishEntryRequest)
    {
        var entryEntity = await GetEntry(input, new() { Locale = publishEntryRequest.Locale }, new());

        var endpoint = $"v3/content_types/{input.ContentTypeId}/entries/{input.ContentId}/publish"
            .SetQueryParameter("publish_all_localized", "true");

        var dictionaryBody = new Dictionary<string, object>
        {
            {
                "entry", new
                {
                    environments = new[] { publishEntryRequest.Environment },
                    locales = new[] { publishEntryRequest.Locale }
                }
            },
            { "locale", publishEntryRequest.Locale },
            { "version", entryEntity.Version }
        };

        if (publishEntryRequest.ScheduledAt.HasValue)
        {
            dictionaryBody.Add("scheduled_at",
                publishEntryRequest.ScheduledAt.Value.ToString("o", CultureInfo.InvariantCulture));
        }

        var request = new ContentstackRequest(endpoint, Method.Post, Creds)
            .WithJsonBody(dictionaryBody);

        return await Client.ExecuteWithErrorHandling<NoticeResponse>(request);
    }

    [Action("Set entry workflow stage", Description = "Set different workflow stage for a specific entry")]
    public Task SetEntryWorkflowStage(
        [ActionParameter] EntryRequest entry,
        [ActionParameter] WorkflowStageRequest input)
    {
        var endpoint = $"v3/content_types/{entry.ContentTypeId}/entries/{entry.ContentId}/workflow";
        var request = new ContentstackRequest(endpoint, Method.Post, Creds)
            .WithJsonBody(new
            {
                workflow = new
                {
                    workflow_stage = new
                    {
                        uid = input.WorkflowStageId
                    }
                }
            });

        return Client.ExecuteWithErrorHandling(request);
    }

    [Action("Add tag to entry", Description = "Add tag to specific entry")]
    public async Task<NoticeResponse> AddTagToEntry(
    [ActionParameter] EntryRequest input,
    [ActionParameter, Display("Tag")] string tag,
    [ActionParameter] LocaleRequest locale)
    {
        var entryObject = await GetEntryJObject(input.ContentTypeId, input.ContentId, locale.Locale);

        JArray tagsArray;
        if (entryObject["tags"] != null && entryObject["tags"].Type == JTokenType.Array)
        {
            tagsArray = (JArray)entryObject["tags"];
        }
        else
        {
            tagsArray = new JArray();
        }

        if (!tagsArray.Any(t => t.ToString().Equals(tag, StringComparison.OrdinalIgnoreCase)))
        {
            tagsArray.Add(tag);
        }

        entryObject["tags"] = tagsArray;

        await UpdateEntry(input.ContentTypeId, input.ContentId, entryObject, locale.Locale);

        return new NoticeResponse { Notice = "Tag added successfully" };
    }

    [Action("Remove tag from entry", Description = "Remove tag from specific entry")]
    public async Task<NoticeResponse> RemoveTagFromEntry(
    [ActionParameter] EntryRequest input,
    [ActionParameter, Display("Tag")][DataSource(typeof(EntryTagDataSourceHandler))] string tag,
    [ActionParameter] LocaleRequest locale)
    {
        var entryObject = await GetEntryJObject(input.ContentTypeId, input.ContentId, locale.Locale);

        if (entryObject["tags"] != null && entryObject["tags"].Type == JTokenType.Array)
        {
            var tagsArray = (JArray)entryObject["tags"];

            var tagsToRemove = tagsArray
                .Where(t => t.ToString().Equals(tag, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (tagsToRemove.Any())
            {
                foreach (var token in tagsToRemove)
                {
                    token.Remove();
                }

                await UpdateEntry(input.ContentTypeId, input.ContentId, entryObject, locale.Locale);
                return new NoticeResponse { Notice = "Tag removed successfully" };
            }
            else
            {
                return new NoticeResponse { Notice = "Tag not found in entry" };
            }
        }
        else
        {
            return new NoticeResponse { Notice = "No tags exist in entry" };
        }
    }

    #region Get property

    [Action("Get entry string property", Description = "Get data of a specific entry string property")]
    public async Task<StringPropertyResponse> GetEntryStringProp(
        [ActionParameter] EntryStringPropRequest input,
        [ActionParameter] LocaleRequest locale)
    {
        var entry = await GetEntryJObject(input.ContentTypeId, input.EntryId, locale.Locale);

        return new()
        {
            Uid = input.Property,
            Value = EntryPropertyResolver.GetValue<string>(entry, input.Property, input.EntryId, locale.Locale)
        };
    }

    [Action("Get entry number property", Description = "Get data of a specific entry number property")]
    public async Task<NumberPropertyResponse> GetEntryNumberProp(
        [ActionParameter] EntryNumberPropRequest input,
        [ActionParameter] LocaleRequest locale)
    {
        var entry = await GetEntryJObject(input.ContentTypeId, input.EntryId, locale.Locale);

        return new()
        {
            Uid = input.Property,
            Value = EntryPropertyResolver.GetValue<decimal>(entry, input.Property, input.EntryId, locale.Locale)
        };
    }

    [Action("Get entry date property", Description = "Get data of a specific entry date property")]
    public async Task<DatePropertyResponse> GetEntryDateProp(
        [ActionParameter] EntryDatePropRequest input,
        [ActionParameter] LocaleRequest locale)
    {
        var entry = await GetEntryJObject(input.ContentTypeId, input.EntryId, locale.Locale);

        return new()
        {
            Uid = input.Property,
            Value = EntryPropertyResolver.GetValue<DateTime>(entry, input.Property, input.EntryId, locale.Locale)
        };
    }

    [Action("Get entry boolean property", Description = "Get data of a specific entry boolean property")]
    public async Task<BooleanPropertyResponse> GetEntryBooleanProp(
        [ActionParameter] EntryBooleanPropRequest input,
        [ActionParameter] LocaleRequest locale)
    {
        var entry = await GetEntryJObject(input.ContentTypeId, input.EntryId, locale.Locale);

        return new()
        {
            Uid = input.Property,
            Value = EntryPropertyResolver.GetValue<bool>(entry, input.Property, input.EntryId, locale.Locale)
        };
    }

    #endregion

    #region Set property

    [Action("Set entry string property", Description = "Set data of a specific entry string property")]
    public Task SetEntryStringProp(
        [ActionParameter] EntryStringPropRequest input,
        [ActionParameter] [Display("Value")] string value,
        [ActionParameter] LocaleRequest locale)
        => SetEntryProperty(input.ContentTypeId, input.EntryId, input.Property, value, locale.Locale);

    [Action("Set entry number property", Description = "Set data of a specific entry number property")]
    public Task SetEntryNumberProp(
        [ActionParameter] EntryNumberPropRequest input,
        [ActionParameter] [Display("Value")] decimal value,
        [ActionParameter] LocaleRequest locale)
        => SetEntryProperty(input.ContentTypeId, input.EntryId, input.Property, value, locale.Locale);

    [Action("Set entry date property", Description = "Set data of a specific entry date property")]
    public Task SetEntryDateProp(
        [ActionParameter] EntryDatePropRequest input,
        [ActionParameter] [Display("Value")] DateTime value,
        [ActionParameter] LocaleRequest locale)
        => SetEntryProperty(input.ContentTypeId, input.EntryId, input.Property, value, locale.Locale);

    [Action("Set entry boolean property", Description = "Set data of a specific entry boolean property")]
    public Task SetEntryBooleanProp(
        [ActionParameter] EntryBooleanPropRequest input,
        [ActionParameter] [Display("Value")] bool value,
        [ActionParameter] LocaleRequest locale)
        => SetEntryProperty(input.ContentTypeId, input.EntryId, input.Property, value, locale.Locale);

    #endregion

    #region HTML conversion

    [BlueprintActionDefinition(BlueprintAction.DownloadContent)]
    [Action("Download entry content", Description = "Download content of a specific entry as HTML file")]
    public async Task<DownloadEntryResponse> GetEntryAsHtml(
        [ActionParameter] DownloadEntryRequest input, 
        [ActionParameter] LocaleRequest locale)
    {
        input.Validate();

        var contentType = await GetContentType(input.ContentTypeId);
        var entry = await GetEntryJObject(input.ContentTypeId, input.ContentId, locale.Locale);

        var updatedByUserId = entry["updated_by"]?.ToString();
        UserEntity? updatedByUser = null;

        if (updatedByUserId != null)
        {
            var userRequest = new ContentstackRequest($"v3/stacks/users/", Method.Get, Creds);
            var allUsers = await Client.ExecuteWithErrorHandling<UsersResponse>(userRequest);
            updatedByUser = allUsers.Users.Find(x => x.Id == updatedByUserId);
        }
        

        Console.WriteLine(entry.ToString());

        IEnumerable<ReferencedEntryData>? referencedData = null;

        if (input.IncludeReferencedEntryContent)
        {
            var referenced = EntryReferenceExtractor.ExtractReferencedEntriesWithContentTypes(
                entry, contentType, input.ExcludeContentTypeIds);
            var list = new List<ReferencedEntryData>();

            foreach (var (refEntryUid, refContentTypeUid) in referenced)
            {
                try
                {
                    var refSchema = await GetContentType(refContentTypeUid);
                    var refEntry = await GetEntryJObject(refContentTypeUid, refEntryUid, locale.Locale);
                    list.Add(new ReferencedEntryData(refContentTypeUid, refEntryUid, refEntry, refSchema));
                }
                catch
                {
                    // If we can't fetch a referenced entry, skip it silently
                }
            }

            referencedData = list;
        }

        var html = JsonToHtmlConverter.ToHtml(
            entry,
            contentType,
            InvocationContext.Logger,
            input.ContentTypeId,
            input.ContentId,
            Creds.Get(CredsNames.StackApiKey).Value,
            updatedByUser,
            input.ExcludeFieldIds,
            referencedData,
            input.SyncExcludedFieldIds
        );

        var entryTitle = FileNameHelper.SanitizeBaseName(entry["title"]?.ToString(), input.ContentId);
        if (!string.IsNullOrEmpty(locale.Locale))
            entryTitle = $"{entryTitle}_{locale.Locale}";

        var file = await fileManagementClient.UploadAsync(
            new MemoryStream(html),
            MediaTypeNames.Text.Html,
            $"{entryTitle}.html"
        );

        var response = new DownloadEntryResponse(file);

        if (input.IncludeReferencedEntryUids)
        {
            var allReferencedEntries = EntryReferenceExtractor.ExtractReferencedEntriesWithContentTypes(entry, contentType);

            response.ReferencedEntryUids = ContentTypeExclusionFilter.FilterReferencedEntryUids(
                EntryReferenceExtractor.ExtractReferencedEntryUids(entry, contentType),
                allReferencedEntries,
                input.ExcludeContentTypeIds);

            response.ReferencedEntries = ContentTypeExclusionFilter
                .FilterReferencedEntries(allReferencedEntries, input.ExcludeContentTypeIds)
                .Select(x => new EntryReferenceItem
                {
                    EntryId = x.EntryUid,
                    ContentTypeId = x.ContentTypeUid
                })
                .ToList();
        }

        return response;
    }

    [BlueprintActionDefinition(BlueprintAction.UploadContent)]
    [Action("Upload entry content", Description = "Update content of a specific entry from a file")]
    public async Task<UploadEntryResponse> UpdateEntryFromHtml([ActionParameter] UploadEntryRequest input)
    {
        using var memoryStream = new MemoryStream();
        var file = await fileManagementClient.DownloadAsync(input.Content);
        var originalBytes = await file.GetByteData(); 

        var html = Encoding.UTF8.GetString(originalBytes);
        bool isXliff = Xliff2Serializer.IsXliff2(html) || Xliff1Serializer.IsXliff1(html);
        Transformation? transformation = null;
        if (isXliff)
        {
            transformation = Transformation.Parse(html, input.Content.Name);
            var transformedHtml = transformation.Target().Serialize()
                ?? throw new PluginMisconfigurationException("XLIFF did not contain files");

            await memoryStream.WriteAsync(Encoding.UTF8.GetBytes(transformedHtml));
        }
        else
            await memoryStream.WriteAsync(originalBytes);

        memoryStream.Position = 0;

        var (extractedContentTypeId, extractedEntryId) = HtmlToJsonConverter.ExtractContentTypeAndEntryId(memoryStream);

        var contentTypeId = input.ContentTypeId ?? extractedContentTypeId ??
            throw new PluginMisconfigurationException("Content type ID is missing. Please provide it as an input or in the HTML file meta tag");
        var entryId = input.ContentId ?? extractedEntryId ??
            throw new PluginMisconfigurationException("Entry ID is missing. Please provide it as an input or in the HTML file meta tag");

        var syncExcludedFieldIds = HtmlToJsonConverter.ExtractSyncExcludedFieldIds(memoryStream);

        var preserveUrl = input.UpdateUrl == false;

        var entry = await GetEntryJObject(contentTypeId, entryId, input.Locale);
        var originalUrl = entry["url"]?.DeepClone();
        await SyncFromSourceEntry(contentTypeId, entryId, entry, input.SourceLocale, syncExcludedFieldIds);

        var entryBeforeImport = (JObject)entry.DeepClone();

        var report = HtmlToJsonConverter.UpdateEntryFromHtml(memoryStream, entry, InvocationContext.Logger,
            structureFromSource: true);
        var errors = report.Errors;

        if (preserveUrl)
            RestoreUrl(entry, originalUrl);

        GuardEntryPayload(entryId, entryBeforeImport, entry, errors);

        var linkLocalizer = await CreateLinkLocalizerAsync(input, entry);
        var localizedLinks = 0;
        if (linkLocalizer is not null)
            localizedLinks += await LocalizeLinksAsync(linkLocalizer, contentTypeId, entry, errors,
                syncExcludedFieldIds);

        await UpdateEntry(contentTypeId, entryId, entry, input.Locale);

        memoryStream.Position = 0;
        var referencedEntryIds = HtmlToJsonConverter.ExtractReferencedEntryIds(memoryStream);
        foreach (var (refContentTypeId, refEntryId) in referencedEntryIds)
        {
            try
            {
                var refEntry = await GetEntryJObject(refContentTypeId, refEntryId, input.Locale);
                var refOriginalUrl = refEntry["url"]?.DeepClone();
                await SyncFromSourceEntry(refContentTypeId, refEntryId, refEntry, input.SourceLocale,
                    syncExcludedFieldIds);

                var refEntryBeforeImport = (JObject)refEntry.DeepClone();
                memoryStream.Position = 0;
                report.Add(HtmlToJsonConverter.UpdateReferencedEntryFromHtml(memoryStream, refContentTypeId,
                    refEntryId, refEntry, InvocationContext.Logger, structureFromSource: true));

                if (preserveUrl)
                    RestoreUrl(refEntry, refOriginalUrl);
                GuardEntryPayload(refEntryId, refEntryBeforeImport, refEntry, report.Errors);

                if (linkLocalizer is not null)
                    localizedLinks += await LocalizeLinksAsync(linkLocalizer, refContentTypeId, refEntry, errors,
                        syncExcludedFieldIds);

                await UpdateEntry(refContentTypeId, refEntryId, refEntry, input.Locale);
            }
            catch (Exception ex)
            {
                errors.Add($"Entry {refEntryId} (content type: {refContentTypeId}) could not be updated — {ex.Message}");
            }
        }

        var result = new UploadEntryResponse
        {
            ContentTypeId = contentTypeId,
            EntryId = entryId,
            Errors = errors.Count > 0 ? errors : null,
            CreatedFields = report.CreatedFields.Count > 0 ? report.CreatedFields : null,
            LocalizedLinks = linkLocalizer is null ? null : localizedLinks
        };

        if (transformation is not null)
        {
            var updatedEntry = await GetEntry(
                new EntryRequest { ContentId = entryId, ContentTypeId = contentTypeId }, 
                new LocaleRequest { Locale = input.Locale},
                new ());
            var stackApiKey = Creds.Get(CredsNames.StackApiKey).Value;
            transformation.TargetSystemReference.ContentId = entryId;
            transformation.TargetSystemReference.ContentName = updatedEntry.Title;
            transformation.TargetSystemReference.AdminUrl = $"https://app.contentstack.com/#!/stack/{stackApiKey}/content-type/{contentTypeId}/{input.Locale}/entry/{entryId}/edit";
            transformation.TargetSystemReference.SystemName = "Contentstack";
            transformation.TargetSystemReference.SystemRef = "https://www.contentstack.com";
            transformation.TargetLanguage = input.Locale;

            result.Content = await fileManagementClient.UploadAsync(transformation.Serialize().ToStream(), MediaTypes.Xliff, transformation.XliffFileName);
        }
        else
        { 
            result.Content = input.Content;
        }

        return result;
    }

    [Action("Get entry file metadata", Description = "Extract content type and entry IDs from a file")]
    public async Task<GetEntryFileMetadataResponse> ExtractContentTypeAndEntryId([ActionParameter] FileRequest fileRequest)
    {
        using var memoryStream = new MemoryStream();
        var file = await fileManagementClient.DownloadAsync(fileRequest.Content);
        var originalBytes = await file.GetByteData();

        var html = Encoding.UTF8.GetString(originalBytes);
        if (Xliff2Serializer.IsXliff2(html))
        {
            var transformedHtml = Transformation.Parse(html, "entry.xlf").Target().Serialize()
                ?? throw new PluginMisconfigurationException("XLIFF did not contain files");

            await memoryStream.WriteAsync(Encoding.UTF8.GetBytes(transformedHtml));
        }
        else
            await memoryStream.WriteAsync(originalBytes);

        memoryStream.Position = 0;

        var (contentTypeId, entryId) = HtmlToJsonConverter.ExtractContentTypeAndEntryId(memoryStream);
        return new()
        {
            ContentTypeId = contentTypeId ?? string.Empty,
            EntryId = entryId ?? string.Empty
        };
    }

    #endregion
    
    [Action("Replace entry assets", Description = "Replace referenced entry assets by matching filename substrings")]
    public async Task ReplaceEntryAssets(
        [ActionParameter] EntryRequest entryInput, 
        [ActionParameter] ReplaceEntryAssetsRequest replaceInput, 
        [ActionParameter] LocaleRequest locale)
    {
        var entry = await GetEntryJObject(entryInput.ContentTypeId, entryInput.ContentId, locale.Locale);
        string search = replaceInput.ReplaceAssetsContaining;
        string replacement = replaceInput.WithAssetsContaining;
        
        var assetNodes = entry.Descendants()
            .OfType<JObject>()
            .Where(x => x.IsAssetObject())
            .Select(node =>
            {
                var asset = node.ToObject<AssetEntity>() ?? 
                            throw new PluginApplicationException("Couldn't build asset from node");
                return (Node: node, asset.Uid, TargetName: asset.BuildTargetName(search, replacement));
            })
            .ToList();

        var targetNames = assetNodes
            .Select(x => x.TargetName)
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        
        if (targetNames.Count == 0)
            return;
        
        var assetHelper = new AssetHelper(InvocationContext);
        var foundAssets = await assetHelper.FindAssetsByNames(targetNames);
        
        var missing = targetNames.Where(n => !foundAssets.ContainsKey(n)).ToList();
        if (missing.Count > 0)
        {
            throw new PluginMisconfigurationException(
                $"Replacement assets not found: {string.Join(", ", missing)}. " +
                "Check the asset filenames/titles or your 'replace'/'with' inputs.");
        }

        foreach (var (node, uid, targetName) in assetNodes)
            node.Replace(new JValue(targetName is null ? uid : foundAssets[targetName].Uid));

        await assetHelper.UpdateEntryWithAssets(entryInput.ContentTypeId, entryInput.ContentId, entry, locale.Locale);
    }

    #region Utils

    private async Task SetEntryProperty<T>(string contentTypeId, string entryId, string property, T value,
        string? locale = default)
    {
        var entryObject = await GetEntryJObject(contentTypeId, entryId, locale);

        if (!EntryPropertyResolver.TrySetExistingValue(entryObject, property, value, entryId, locale))
        {
            var contentType = await GetContentType(contentTypeId);
            EntryPropertyResolver.CreateTopLevelValue(entryObject, contentType.Schema, property, value, entryId,
                locale);
        }

        await UpdateEntry(contentTypeId, entryId, entryObject, locale);
    }

    private async Task<LinkLocalizer?> CreateLinkLocalizerAsync(UploadEntryRequest input, JObject entry)
    {
        if (input.LocalizeLinks != true)
            return null;

        var targetLocale = input.Locale ?? entry["locale"]?.ToString();
        if (string.IsNullOrWhiteSpace(targetLocale))
            return null;

        if (string.IsNullOrWhiteSpace(input.LinkEnvironment))
            throw new PluginMisconfigurationException(
                "Select the 'Link environment' when 'Localize links' is enabled. It decides whether a localized page counts as published.");

        var environmentUid = await GetEnvironmentUidByName(input.LinkEnvironment);

        var resolver = new EntryLinkResolver(Client, Creds, environmentUid!);
        var prefixLocales = await resolver.GetLocalePrefixesAsync(targetLocale);

        return new LinkLocalizer(input.InternalDomains, targetLocale, prefixLocales, resolver);
    }

    private async Task<int> LocalizeLinksAsync(LinkLocalizer localizer, string contentTypeId, JObject entry,
        ICollection<string> errors, ISet<string> excludedFieldIds)
    {
        var contentType = await GetContentType(contentTypeId);
        return await localizer.LocalizeEntryAsync(entry, LinkFieldNames.FromSchema(contentType.Schema), errors,
            excludedFieldIds);
    }

    private static void RestoreUrl(JObject entry, JToken? originalUrl)
    {
        if (originalUrl is null)
            entry.Remove("url");
        else
            entry["url"] = originalUrl;
    }

    private void GuardEntryPayload(string entryId, JObject before, JObject after, ICollection<string> errors)
    {
        List<string> violations;

        try
        {
            foreach (var warning in EntryPayloadValidator.Inspect(before, after, InvocationContext.Logger))
            {
                errors.Add(warning);
                InvocationContext.Logger?.LogWarning.Invoke(warning, null);
            }

            violations = EntryPayloadValidator.Validate(before, after, InvocationContext.Logger);
        }
        catch (Exception ex)
        {
            InvocationContext.Logger?.LogWarning.Invoke(
                $"Entry payload validation for {entryId} could not run and was skipped: {ex}", null);
            return;
        }

        if (violations.Count == 0)
            return;

        InvocationContext.Logger?.LogError.Invoke(
            $"Refused to update entry {entryId}: {string.Join(" ", violations)}", null);

        throw new PluginApplicationException(
            $"Entry {entryId} was not updated because the uploaded file is missing field markers this app needs "
            + "to place the translated content. This usually means the file was produced by an outdated version of "
            + "this app. Please update the app, run 'Download entry content' again to get a new file, and translate "
            + $"that one. Details: {string.Join(" ", violations)}");
    }

    private async Task UpdateEntry(string contentTypeId, string entryId, JObject entryObject, string? locale = default)
    {
        var contentTypeObj = await GetContentType(contentTypeId);

        var fileProps = contentTypeObj.Schema
            .Descendants()
            .Where(x => x is JObject && x["data_type"]?.ToString() == "file")
            .Select(x => x["uid"]!.ToString())
            .ToList();

        fileProps.ForEach(x => DowngradeFilePropertyByName(entryObject, x));

        var endpoint = $"v3/content_types/{contentTypeId}/entries/{entryId}";
        if (!string.IsNullOrWhiteSpace(locale))
        {
            endpoint = endpoint.SetQueryParameter("locale", locale);
        }

        var request = new ContentstackRequest(endpoint, Method.Put, Creds)
            .WithJsonBody(new
            {
                entry = entryObject
            });

        try
        {
            await Client.ExecuteWithErrorHandling(request);
        }
        catch (Exception ex)
        {
            if (ex.Message.Contains("is not a valid enum value for") || ex.Message.Contains("Language was not found"))
            {
                throw new PluginApplicationException(ex.Message);
            }

            throw new PluginApplicationException(
                $"Entry update failed. Exception: {ex}; Exception type: {ex.GetType().Name}; Content type schema: {contentTypeObj.Schema}; Entry JSON: {entryObject};");
        }
    }

    // Without a locale the API returns the entry in the master locale.
    private async Task SyncFromSourceEntry(string contentTypeId, string entryId, JObject entry, string? sourceLocale,
        ISet<string> excludedFieldIds)
    {
        var contentType = await GetContentType(contentTypeId);
        var source = await GetEntryJObject(contentTypeId, entryId, sourceLocale);

        SourceEntrySync.Apply(entry, source, contentType.Schema, excludedFieldIds);
    }

    private async Task<JObject> GetEntryJObject(string contentTypeId, string entryId, string? locale = default)
    {
        var endpoint = $"v3/content_types/{contentTypeId}/entries/{entryId}";

        if (!string.IsNullOrWhiteSpace(locale))
            endpoint = endpoint.SetQueryParameter("locale", locale);

        var request = new ContentstackRequest(endpoint, Method.Get, Creds);
        var response = await Client.ExecuteWithErrorHandling<EntryGenericResponse>(request);

        return response.Entry;
    }

    private async Task<ContentTypeBlockEntity> GetContentType(string contentTypeId)
    {
        var endpoint = $"v3/content_types/{contentTypeId}"
            .SetQueryParameter("include_global_field_schema", "true");
        var request = new ContentstackRequest(endpoint, Method.Get, Creds);
        var response = await Client.ExecuteWithErrorHandling<ContentTypeResponse>(request);

        return response.ContentType;
    }

    private async Task<string?> GetEnvironmentUidByName(string? environmentName)
    {
        if (string.IsNullOrWhiteSpace(environmentName))
            return null;

        var request = new ContentstackRequest("v3/environments", Method.Get, Creds);
        var response = await Client.ExecuteWithErrorHandling<ListEnvironmentsResponse>(request);

        return response.Environments
                   .FirstOrDefault(x => x.Name.Equals(environmentName, StringComparison.OrdinalIgnoreCase))?.Uid
               ?? throw new PluginMisconfigurationException(
                   $"Environment '{environmentName}' was not found. Please select an existing environment");
    }

    internal static void DowngradeFilePropertyByName(JToken token, string propertyName)
    {
        if (token is JArray array)
        {
            foreach (var item in array)
                DowngradeFilePropertyByName(item, propertyName);
            return;
        }

        if (token is not JObject obj)
            return;

        var target = obj.Property(propertyName);
        if (target is not null)
            target.Value = DowngradeFileValue(target.Value);

        foreach (var child in obj.Properties())
            DowngradeFilePropertyByName(child.Value, propertyName);
    }

    private static JToken DowngradeFileValue(JToken value)
    {
        return value switch
        {
            JObject asset when asset["uid"]?.Type == JTokenType.String
                => new JValue(asset["uid"]!.ToString()),
            JArray array
                => new JArray(array.Select(DowngradeFileValue)),
            _ => value
        };
    }

    #endregion
}
