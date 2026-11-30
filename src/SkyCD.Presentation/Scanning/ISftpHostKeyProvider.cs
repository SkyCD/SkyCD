namespace SkyCD.Presentation.Scanning;

public interface ISftpHostKeyProvider
{
    SftpHostKeyService HostKeys { get; }
}
