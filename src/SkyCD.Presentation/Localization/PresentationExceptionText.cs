using System;
using SkyCD.Core.Localization;
using SkyCD.Documents.Exceptions;
using SkyCD.Plugin.Host.Exceptions;
using SkyCD.Presentation.Exceptions;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Localization;

/// <summary>Supplies typed details for exceptions displayed by the desktop application.</summary>
public static class PresentationExceptionText
{
    public static string Describe(Exception exception, ILocalizationService? localizer = null)
    {
        localizer ??= LocalizationService.Current;
        if (exception is MetadataGatheringFailedException { InnerException: { } cause } failure)
        {
            return localizer.FindExceptionTranslation(cause, failure.PluginId) ?? cause.Message;
        }

        object[] arguments = exception switch
        {
            CollectionDuplicateNameException duplicate => [duplicate.Name],
            CollectionNotFoundException missing => [missing.CollectionId],
            TagDuplicateNameException duplicate => [duplicate.Name],
            TagNotFoundException missing => [missing.TagId],
            DirectoryToScanNotFoundException missing => [missing.Path],
            MediaDriveNotFoundException missing => [missing.DriveName],
            MediaDriveNotReadyException unavailable => [unavailable.DriveName],
            MediaDriveInaccessibleException inaccessible => [inaccessible.DriveName],
            ScanRetryExhaustedException exhausted => [exhausted.Stage, exhausted.Attempts, exhausted.Path],
            _ => []
        };

        return localizer.DescribeException(exception, arguments);
    }
}
