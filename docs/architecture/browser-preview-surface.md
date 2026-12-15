# Catalog browser previews

Metadata plugins publish thumbnail and cover image bytes in standard catalog properties. The browser
reads those properties without opening the original source or invoking a plugin. The pane prefers the
cover image when available, and the list prefers the thumbnail. Both share a bounded image decode
cache and enforce image size limits.

Details read the scalar metadata properties on the same catalog document. Document text excerpts
remain searchable metadata. Plugins can publish a rendered page as the document thumbnail.

See [catalog metadata and preview persistence](media-cache-lifecycle.md) for the gathering and
publication flow.
