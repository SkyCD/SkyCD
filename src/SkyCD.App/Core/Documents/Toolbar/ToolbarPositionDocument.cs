namespace SkyCD.Documents;

public sealed class ToolbarPositionDocument
{
    public string ToolbarId { get; set; } = string.Empty;

    public int Row { get; set; }

    public double Offset { get; set; }
}
