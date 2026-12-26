using SkyCD.Presentation.Staging.Exceptions;

namespace SkyCD.Presentation.Staging;

internal static class ScanStagingSessionValidation
{
    public static ScanStagingSession EnsureCanStageDocuments(string sessionId, ScanStagingSession? session)
    {
        if (session is null)
        {
            throw new StagingSessionNotFoundException(sessionId);
        }

        if (session.Status == ScanStagingSessionStatus.Committed)
        {
            throw new StagingSessionAlreadyCommittedException(sessionId);
        }

        if (session.Status != ScanStagingSessionStatus.Active)
        {
            throw new StagingSessionAlreadyClosedException(sessionId);
        }

        return session;
    }
}
