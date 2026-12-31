namespace SkyCD.App.Views;

internal sealed record DiagnosticDetail(string Label, string Value)
{
    public override string ToString() => $"{Label}: {Value}";
}
