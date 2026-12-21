# Plugin SDK versioning and compatibility policy

## Scope

`SkyCD.SDK` is the package, assembly and namespace root for plugin contracts.
The [SDK repository](https://github.com/SkyCD/SkyCD.SDK) publishes the package and
maintains the [plugin authoring guide](https://github.com/SkyCD/SkyCD.SDK/blob/main/docs/plugin-authoring.md)
and [capability reference](https://github.com/SkyCD/SkyCD.SDK/blob/main/docs/capability-reference.md).

## Semantic versioning

- During development of SkyCD 3.0, preview SDK releases use `3.0.0-alpha.N`. Their public contracts may evolve.
- After the stable release, patch versions cover compatible implementation and documentation fixes.
- Minor versions may add compatible capability interfaces and optional members.
- Major versions cover incompatible contracts and behavior changes.

## Host compatibility

Plugin assemblies declare their identity and minimum supported host version through `PluginIdAttribute` and
`MinHostVersionAttribute`. `MaxHostVersionAttribute` can declare an upper compatibility bound. The host checks these
bounds and the implemented capability interfaces during discovery.

Build and test plugins against the SDK version targeted by the host. Preserve stable plugin IDs, format IDs,
source type IDs and property and collection keys so existing catalog contents and settings remain usable.

## Contract changes

Document the purpose and affected consumers in the SDK issue and update its API documentation and authoring guide.
Update the desktop and console hosts and first-party plugin packages together. Verify the SDK and each changed consumer
before publishing compatible packages.

## Capability evolution
- Additive capability changes should prefer new role-specific capability interfaces or compatible default members.
- Host should probe capabilities dynamically at runtime.

## Runtime discovery contract
- Runtime discovers concrete capability implementations and assembly identity attributes.
- Runtime discovers capabilities by implemented interfaces inheriting `IPluginCapability`.
- Incompatible plugins are skipped, not crashed.
