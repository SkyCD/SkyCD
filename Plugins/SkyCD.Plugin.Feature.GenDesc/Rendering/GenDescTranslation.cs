using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Feature.GenDesc.Rendering;

/// <summary>Translates distinct template values in input order.</summary>
public delegate Task<IReadOnlyList<string>> GenDescTranslation(IReadOnlyList<string> values, string language,
    CancellationToken cancellationToken);
