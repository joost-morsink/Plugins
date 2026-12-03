using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Serialization;

namespace BitWizards.Licensing;

/// <summary>
/// Checks on a limits class, by selecting the limit with a lambda: <c>limits.Count(l =&gt; l.MaximumNumberOfPages, n)</c>. The name in the message and
/// the value that is checked come from the same property, so they cannot drift apart. Each returns <c>null</c> when it is fine (see <see cref="LimitCheck"/>).
/// </summary>
public static class LimitChecks
{
    /// <summary>A count against the maximum that the selected property holds; <c>null</c> is unlimited.</summary>
    public static LimitExceeded? Count<T>(this T limits, Expression<Func<T, long?>> limit, long count) where T : ProductLimits
    {
        var (effective, licence, why) = Effective(limits);
        var accessor = Accessor(limit);
        return Because(why, LimitCheck.Count(licence, accessor.Name, count, accessor.Get(effective)));
    }

    /// <summary>A feature that the selected property turns on or off.</summary>
    public static LimitExceeded? Enabled<T>(this T limits, Expression<Func<T, bool>> limit) where T : ProductLimits
    {
        var (effective, licence, why) = Effective(limits);
        var accessor = Accessor(limit);
        return Because(why, LimitCheck.Enabled(licence, accessor.Name, accessor.Get(effective)));
    }

    /// <summary>An item against the values that the selected property allows; <c>null</c> allowed is all of them.</summary>
    public static LimitExceeded? OneOf<T>(this T limits, Expression<Func<T, string[]?>> limit, string item) where T : ProductLimits
    {
        var (effective, licence, why) = Effective(limits);
        var accessor = Accessor(limit);
        return Because(why, LimitCheck.OneOf(licence, accessor.Name, item, accessor.Get(effective)));
    }

    // the free tier of a limits class is the class as it initialises itself; it holds nothing of a licence, so one instance serves every check
    private static readonly ConcurrentDictionary<Type, ProductLimits> FreeTiers = new();

    /// <summary>The limits to check against: these when the licence holds, otherwise the free tier (made of the class's own defaults), with why.</summary>
    private static (T Limits, Licence Licence, string? Why) Effective<T>(T limits) where T : ProductLimits
    {
        if (limits.Problem(limits.Clock.GetUtcNow()) is not { } problem) return (limits, limits.Licence, null);
        var free = (T)FreeTiers.GetOrAdd(typeof(T), static type => (ProductLimits)Activator.CreateInstance(type)!);
        return (free, Licence.FreeBecause(limits.Licence.Status with { Problem = problem }), problem);
    }

    private static LimitExceeded? Because(string? why, LimitExceeded? exceeded)
        => exceeded is null || why is null ? exceeded : exceeded with { Message = $"Checked as the free tier, because {why}: {exceeded.Message}" };

    /// <summary>The name of the limit as the licence writes it: that of <c>JsonPropertyName</c> if the property has one, else the name of the property.</summary>
    public static string NameOf<T, TValue>(Expression<Func<T, TValue>> limit) => Accessor(limit).Name;

    private sealed record LimitAccessor<T, TValue>(string Name, Func<T, TValue> Get);

    // The name and the getter of a property are worked out once, by the property and the type of the value: the lambda is only read to find the property, it is never
    // compiled for a check. (The lambda itself is still built by the caller each time; that is a few allocations, not a compile.)
    private static readonly ConcurrentDictionary<(PropertyInfo Property, Type Value), object> Accessors = new();

    private static LimitAccessor<T, TValue> Accessor<T, TValue>(Expression<Func<T, TValue>> limit)
        => (LimitAccessor<T, TValue>)Accessors.GetOrAdd((Property(limit), typeof(TValue)), static (key, limit) => Create(key.Property, limit), limit);

    private static LimitAccessor<T, TValue> Create<T, TValue>(PropertyInfo property, Expression<Func<T, TValue>> limit)
    {
        var name = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? property.Name;
        // The property itself as a delegate when its type is the type of the value; otherwise (a conversion in the lambda) the lambda, compiled this once.
        var get = property.PropertyType == typeof(TValue) && property.GetMethod is { } getter
            ? (Func<T, TValue>)Delegate.CreateDelegate(typeof(Func<T, TValue>), getter)
            : limit.Compile();
        return new LimitAccessor<T, TValue>(name, get);
    }

    private static PropertyInfo Property<T, TValue>(Expression<Func<T, TValue>> limit)
    {
        var body = limit.Body;
        while (body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert) body = convert.Operand;
        if (body is MemberExpression { Member: PropertyInfo property } member && member.Expression == limit.Parameters[0]) return property;
        throw new ArgumentException($"A limit is selected by one of the properties of the limits class, such as l => l.MaximumNumberOfPages; not '{limit}'.", nameof(limit));
    }
}
