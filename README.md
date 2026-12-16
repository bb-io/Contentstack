# Blackbird.io Contentstack

Blackbird is the new automation backbone for the language technology industry. Blackbird provides enterprise-scale automation and orchestration with a simple no-code/low-code platform. Blackbird enables ambitious organizations to identify, vet and automate as many processes as possible. Not just localization workflows, but any business and IT process. This repository represents an application that is deployable on Blackbird and usable inside the workflow editor.

## Introduction

<!-- begin docs -->  

Contentstack is a headless CMS technology assembled from a series of best-of-breed solutions. This Contentstack application primarily centers around entry and asset management.

## Before setting up

Before you can connect you need to make sure that:

- You have a Contentstack _Stack API key_: Go to your Contentstack _Stack settings_ and copy API key from the _API Credentials_ section
- You have a Contentstack _Management token_: On the settings page go to _Tokens_, select _Management Tokens_ section 
and generate API management token with the parameters you need. 
  - If you're planning to use the branch-scoped connection type, also select the required branches 
  in the _Scope_ section of the token generation page.

## Connecting

Navigate to apps and search for Contentstack. Click _Add Connection_ and 
name your connection for future reference e.g. 'My Contentstack connection'.

### Developer API key

> **Note**: by default, this connection type operates on the stack's `main` branch.

1. In the _Host region_ field, select your Contentstack region.
2. Fill in the _Stack API key_ and _Management token_
3. Click _Connect_.
4. Confirm that the connection has appeared and the status is _Connected_.

![Connecting using the 'Developer API key' connection type](image/README/apikey.png)

### Developer API key (branch-scoped)

> **Note**: use this connection type to access one specific branch.

1. In the _Host region_ field, select your Contentstack region.
2. Fill in the _Stack API key_ and _Management token_.
3. Input your branch name. 
4. Click _Connect_.
5. Confirm that the connection has appeared and the status is _Connected_.

![Connecting using the 'Developer API key (branch-scoped)' connection type](image/README/apikey_branch.png)

## Actions

### Assets

- **Download/Upload asset** downloads or uploads content for the asset.
- **Publish asset** publishes a specific asset to the selected environment and locale immediately or at a scheduled time.

### Content types

- **List content types**

### Entries

- **Get entry** returns details of the specific entry.
- **Get entry references** returns entry IDs and content type IDs where the specific entry is referenced. Optionally exclude references of specific content types.
- **Get entry string/number/date/boolean property** gets data of the specified entry's property.
- **Set entry string/number/date/boolean property** sets data to the specified entry's property.
- **Search entries** returns a list of entries based on provided filter criteria, including environment, locale, tag, workflow stage, updated before/after, not updated by users, and not published by a user (checked against publish details of the selected environment and locale).
- **Download entry content** downloads entry content converted to an HTML file, can exclude specified field IDs, can skip referenced entries of specified content types, and can optionally return referenced entry UIDs plus referenced entry/content type pairs from the root entry.
- **Upload entry content** updates entry content from a file. Optional inputs:
  - **Update URL** (default true). Set to false to keep the target entry's existing `url`, regardless of the uploaded file or the source entry.
  - **Localize links** (default false) points internal links in rich text, link fields and `*_external_url` fields to the localized page (e.g. `https://example.com/contact-us` becomes `https://example.com/ar-sa/contact-us`). The page is found by its default-locale `url` and the link uses the page's actual `url` in the target locale, so localized slugs are respected. A link is only changed when the localized entry is published to the **Link environment** (required when this is enabled) in the target locale; otherwise the original link stays, and running the action again later picks it up. If the page is not published in the target locale, the locale's fallback chain is followed (e.g. `de-ch` → `de-de`), which covers content published once per language. Query strings and anchors are kept. **Internal domains** lists the hosts whose absolute links are localized (e.g. `example.com`, `www.example.com`); relative links are always internal. Fields listed in **Exclude field IDs from sync** when the file was downloaded are skipped by link localization.
- **Get entry file metadata** extracts content type and entry IDs from a file.
- **Publish entry** publish a specific entry based on ID.
- **Add tag to entry** adds tag to specific entry.
- **Remove tag from entry** removes tag from specific entry.
- **Replace entry assets** replace referenced entry assets by matching filename substrings.

## Events

### Assets

- **On asset deleted**
- **On asset published**
- **On asset unpublished**

### Entries

- **On entry created**
- **On entry deleted**
- **On entry published** supports optional filters for content type, tag, locale, environment, and branch and outputs the locale of the published entry.
- **On entry unpublished**
- **On entry updated**

## HTML features

We add metadata to the HTML file to include `Entry ID` and `Content Type ID`. This metadata is used to update the entry content from the HTML file. These tags are used to identify the content in the `Contentstack`, eliminating the need to store IDs elsewhere.

Here is an example of how we include metadata in the HTML file:

```html
<html>
    <head>
        <meta name="blackbird-content-type-id" content="your-content-type">
        <meta name="blackbird-entry-id" content="your-entry-id">
    </head>
    <body>
        <div path="title">Example HTML page</div>
        <div path="description">Blackbird is the new automation backbone for the language technology industry.</div>
    </body>
</html>
```

## Feedback

Do you want to use this app or do you have feedback on our implementation? Reach out to us using the [established channels](https://www.blackbird.io/) or create an issue.

<!-- end docs -->
