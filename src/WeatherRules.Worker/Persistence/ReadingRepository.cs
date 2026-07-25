using Dapper;
using Microsoft.Extensions.Options;
using Npgsql;
using Weather.Contracts.Configuration;
using WeatherRules.Worker.Models;

namespace WeatherRules.Worker.Persistence;

// Read-only access to the `readings` table owned by WeatherProcessor.Worker.
// The rules engine only ever selects from it (it never writes) so it can
// compare an Inside reading against the latest reading from a different
// Inside station (e.g. upstairs vs. downstairs).
public class ReadingRepository
{
    private const string LatestOtherInsideReadingSql = """
        SELECT temperature_f AS Temperature, reading_timestamp AS Timestamp
        FROM readings
        WHERE station_id ILIKE 'inside\_%' ESCAPE '\' AND station_id != @StationId
        ORDER BY reading_timestamp DESC
        LIMIT 1;
        """;

    private readonly string _connectionString;

    public ReadingRepository(IOptions<PostgresOptions> options)
    {
        _connectionString = options.Value.ConnectionString;
    }

    public async Task<LatestReading?> GetLatestOtherInsideReadingAsync(
        string stationId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<LatestReading>(
            LatestOtherInsideReadingSql, new { StationId = stationId });
    }
}
