using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Dapper;

namespace Weather.Shared.Persistence;

/// <summary>
/// Npgsql maps `timestamptz` columns to <see cref="DateTime"/> (Kind=Utc) by default, not
/// <see cref="DateTimeOffset"/>. Dapper reads column values via the untyped
/// <c>IDataReader.GetValue</c> and then <c>Convert.ChangeType</c>, which has no
/// DateTime -&gt; DateTimeOffset conversion, so querying directly into a DateTimeOffset
/// throws InvalidCastException. This handler bridges that gap.
/// </summary>
public class DateTimeOffsetTypeHandler : SqlMapper.TypeHandler<DateTimeOffset>
{
    public override void SetValue(IDbDataParameter parameter, DateTimeOffset value) =>
        parameter.Value = value;

    public override DateTimeOffset Parse(object value) => value switch
    {
        DateTimeOffset dto => dto,
        DateTime dt => new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc)),
        _ => throw new InvalidCastException(
            $"Cannot convert value of type '{value.GetType()}' to DateTimeOffset."),
    };
}

internal static class DapperTypeHandlerRegistration
{
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255", Justification =
        "Every consumer of Weather.Shared touches this assembly (AddWeatherObservability, options binding, etc.) " +
        "before running any Dapper query, so the handler is guaranteed to be registered in time.")]
    internal static void Register()
    {
        SqlMapper.AddTypeHandler(new DateTimeOffsetTypeHandler());
    }
}
