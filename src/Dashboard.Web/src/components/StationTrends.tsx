import { getReadingHistory } from "../api/client";
import { usePolling } from "../hooks/usePolling";
import { TrendChart } from "./TrendChart";

const HISTORY_POLL_INTERVAL_MS = 5 * 60 * 1000;

export function StationTrends({ stationId }: { stationId: string }) {
  const { data: history, error, isLoading } = usePolling(
    () => getReadingHistory(stationId, 24),
    HISTORY_POLL_INTERVAL_MS,
  );

  return (
    <div className="trend-section">
      <h3 className="trend-section__title">Last 24 hours</h3>

      {isLoading && !history && <p className="station-card__hint">Loading trend…</p>}

      {error && !history && (
        <p className="station-card__hint station-card__hint--error">Unable to load trend data.</p>
      )}

      {history && history.length === 0 && (
        <p className="station-card__hint">No data in the last 24 hours.</p>
      )}

      {history && history.length > 0 && (
        <div className="trend-charts">
          <TrendChart
            title="Temperature"
            unit="°F"
            color="var(--series-temp)"
            points={history.map((r) => ({ timestamp: r.timestamp, value: r.temperature }))}
          />
          <TrendChart
            title="Humidity"
            unit="%"
            color="var(--series-humidity)"
            points={history.map((r) => ({ timestamp: r.timestamp, value: r.humidity }))}
          />
          {history.some((r) => r.co2 != null) && (
            <TrendChart
              title="CO2"
              unit="ppm"
              color="var(--series-co2)"
              points={history
                .filter((r) => r.co2 != null)
                .map((r) => ({ timestamp: r.timestamp, value: r.co2 as number }))}
            />
          )}
        </div>
      )}
    </div>
  );
}
