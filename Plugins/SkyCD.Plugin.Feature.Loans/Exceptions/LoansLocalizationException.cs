using System;

namespace SkyCD.Plugin.Feature.Loans.Exceptions;

internal sealed class LoansLocalizationException() : InvalidOperationException("The embedded Loans localization catalog could not be served.");
