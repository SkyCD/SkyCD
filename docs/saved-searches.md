# Saved searches

Use **Save current search as a collection** in SkyCD to save a Quick Find query.
Open, rename, or delete saved searches through **Manage Collections**.
Scope, combination, typed predicates and sort settings travel with the saved query.

Saved searches belong to the current catalog repository, just like static
collections. Opening a different catalog uses that catalog's collections. They
store no copied entries and do not change entries' parents or properties.
Opening or refreshing a collection evaluates its query against current entries;
an open collection dialog also refreshes after catalog document changes.

A missing scope root produces no results. Missing custom-property or metadata
keys match only an explicit `IsMissing` predicate; other operators do not match
them. Losing a plugin schema does not remove or relax a saved predicate.
Fields and operators outside the supported typed query contract are rejected,
including unrecognized tag predicates. Saved queries with corrupt structure or
unsupported versions display an error and remain available for deletion.

The [Advanced Search plugin](https://github.com/SkyCD/SkyCD.Plugin.Feature.AdvancedSearch)
has its own live search window. Saved collections stay available in SkyCD.
