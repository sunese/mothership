namespace Mothership.BlobSweeper;

/// <summary>
/// Settings for blob retention, bound from the <c>Retention</c> section
/// (environment variables <c>Retention__Days</c> and <c>Retention__SweepIntervalHours</c>).
/// </summary>
public class RetentionOptions
{
    public const string SectionName = "Retention";

    /// <summary>
    /// A blob is deleted once it has not been written for this many days. Defaults to 30.
    /// </summary>
    public int Days { get; set; } = 30;

    /// <summary>Hours between sweeps. The first sweep runs at startup. Defaults to 24.</summary>
    public int SweepIntervalHours { get; set; } = 24;
}
