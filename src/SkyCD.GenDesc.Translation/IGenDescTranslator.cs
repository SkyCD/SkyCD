using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.GenDesc.Translation;

public interface IGenDescTranslator
{
    public const string ProviderId = "skycd.google-translation";

    Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> values, string language,
        CancellationToken cancellationToken);
}
