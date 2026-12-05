using System.Reflection;
using SkyCD.SDK.Lifecycle;

[assembly: PluginId("skycd.metadata-openlibrary")]
[assembly: RequiredPlugin("SkyCD.Plugin.EBook")]
[assembly: RequiredPlugin("SkyCD.Plugin.EComic")]
[assembly: AssemblyMetadata("SkyCD.Metadata.Priority", "50")]
[assembly: AssemblyMetadata("SkyCD.Plugin.Replaces", "skycd.metadata-media-lookup")]
