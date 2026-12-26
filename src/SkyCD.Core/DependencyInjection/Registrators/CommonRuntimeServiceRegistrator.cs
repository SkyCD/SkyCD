using System.Linq;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using DryIoc;
using Microsoft.Extensions.Logging;
using SkyCD.Logging;
using SkyCD.Plugin.Host.Modal;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Core.Versioning;
using SkyCD.Core.Localization;
using SkyCD.UI.Localization;
using System;
using System.Collections.Generic;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.SDK.FileFormats.Writing;

namespace SkyCD.Core.DependencyInjection.Registrators;

public sealed class CommonRuntimeServiceRegistrator
{
    public void RegisterServices(IRegistrator registrator)
    {
        registrator.RegisterDelegate<LocalizationService>(static _ =>
        {
            var localizer = LocalizationService.Current;
            CoreTranslations.Register(localizer);
            return localizer;
        }, Reuse.Singleton);
        registrator.RegisterMapping<ILocalizationService, LocalizationService>();
        registrator.Register<ILoggerFactory, PlatformLoggerFactory>(Reuse.Singleton,
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.Register(typeof(ILogger<>), typeof(Logger<>), reuse: Reuse.Transient,
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.RegisterDelegate<FileFormatManager>(resolver => new FileFormatManager(
                resolver.Resolve<IEnumerable<IFileReaderCapability>>()
                    .Concat<IPluginCapability>(resolver.Resolve<IEnumerable<IFileWriterCapability>>())
                    .Distinct<IPluginCapability>(ReferenceEqualityComparer.Instance),
                resolver.Resolve<ILogger<FileFormatManager>>(IfUnresolved.ReturnDefault)),
            Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.Register<ModalExtensionManager>(Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        registrator.Register<HostVersionProvider>(Reuse.Singleton,
            ifAlreadyRegistered: IfAlreadyRegistered.Replace);
    }
}


