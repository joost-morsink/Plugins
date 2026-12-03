using System.Text.Json.Serialization;

namespace BitWizards.Licensing.Test;

public enum Revisions { Branch, Tag, Commit }

/// <summary>What a product has: a class whose initialisers are the free tier. Null is unlimited for what is nullable.</summary>
public sealed class TestLimits : ProductLimits
{
    [JsonPropertyName("MAXIMUM_NUMBER_OF_PAGES")]
    public long? MaximumNumberOfPages { get; init; } = 50;
    public long? MaximumNumberOfTriples { get; init; } = 1000;
    public long? MaximumNumberOfImports { get; init; } = 0;
    public bool Export { get; init; }
    public string[]? ReportFormats { get; init; } = ["json"];
    public Revisions Revision { get; init; } = Revisions.Branch;
    [JsonIgnore]
    public string NotALimit { get; init; } = "ignored";
}
