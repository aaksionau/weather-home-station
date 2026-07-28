import type { WeatherReading } from "../api/types";
import { stationLabel } from "../config/stations";
import { formatNumber, formatRelativeTime } from "../format";
import { MetricTile } from "./MetricTile";
import { StationTrends } from "./StationTrends";

export function StationCard({ reading }: { reading: WeatherReading }) {
  return (
    <section className="station-card">
      <header className="station-card__header">
        <h2>{stationLabel(reading.stationId)}</h2>
        <span className="status-dot" />
      </header>

      <div className="station-card__primary">
        <span className="station-card__temp">{formatNumber(reading.temperature)}°F</span>
      </div>

      <div className="metric-grid">
        <MetricTile label="Humidity" value={formatNumber(reading.humidity)} unit="%" />
        {reading.pressure != null && (
          <MetricTile label="Pressure" value={formatNumber(reading.pressure)} unit="hPa" />
        )}
        <MetricTile label="Dew point" value={formatNumber(reading.dewPoint)} unit="°F" />
        <MetricTile label="Heat index" value={formatNumber(reading.heatIndex)} unit="°F" />
        {reading.co2 != null && (
          <MetricTile label="CO2" value={formatNumber(reading.co2, 0)} unit="ppm" />
        )}
      </div>

      <p className="station-card__updated">
        Reading from {formatRelativeTime(reading.timestamp)}
      </p>

      <StationTrends stationId={reading.stationId} />
    </section>
  );
}
