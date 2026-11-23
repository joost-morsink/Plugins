namespace BitWizards.Licensing;

/// <summary>What is wrong when a limit is exceeded or a feature is off; never a silent truncation. Tools turn it into their own error and exit code 4.</summary>
public sealed record LimitExceeded(string Limit, string Message);

public sealed class LimitExceededException(LimitExceeded exceeded) : Exception(exceeded.Message)
{
    public LimitExceeded Exceeded { get; } = exceeded;
}

/// <summary>
/// The messages of limits, the same everywhere: they name the limit, the number and how to get a licence (decision 009). A product's code reads its limits class
/// (<see cref="Licence.ReadLimits{T}"/>) and checks through these; each returns <c>null</c> when it is fine. <see cref="OrThrow"/> turns a result into an exception.
/// </summary>
public static class LimitCheck
{
    /// <summary>Where a licence is to be had, in every message about a limit or a version.</summary>
    public static string LicenceUrl { get; set; } = "https://bit-wizards.nl";

    /// <summary>The sentence that says how to get a licence, at the end of every message about a limit.</summary>
    public static string HowToGet => $"A licence lifts this: see {LicenceUrl}.";

    /// <summary>A count against a maximum; <c>null</c> is unlimited.</summary>
    public static LimitExceeded? Count(Licence licence, string limit, string noun, long count, long? maximum)
        => maximum is { } m && count > m
            ? new LimitExceeded(limit, $"{count} {noun}, but {licence.Source} allows at most {m} (limit {limit}). {HowToGet}")
            : null;

    /// <summary>A feature that is on or off.</summary>
    public static LimitExceeded? Enabled(Licence licence, string limit, string feature, bool enabled)
        => enabled ? null : new LimitExceeded(limit, $"The {feature} is not available: {licence.Source} has it off (limit {limit}). {HowToGet}");

    /// <summary>One of a set of values that are allowed, such as a report format; <c>null</c> allowed is all of them.</summary>
    public static LimitExceeded? OneOf(Licence licence, string limit, string noun, string item, IReadOnlyCollection<string>? allowed)
        => allowed is null || allowed.Contains(item, StringComparer.OrdinalIgnoreCase)
            ? null
            : new LimitExceeded(limit, $"'{item}' is not available among the {noun}: {licence.Source} allows {string.Join(", ", allowed)} (limit {limit}). {HowToGet}");

    public static void OrThrow(this LimitExceeded? exceeded)
    {
        if (exceeded is not null) throw new LimitExceededException(exceeded);
    }
}
