import { useEffect, useMemo, useRef, useState } from "react";

interface TrendPoint {
  timestamp: string;
  value: number;
}

interface TrendChartProps {
  title: string;
  unit: string;
  color: string;
  points: TrendPoint[];
}

const HEIGHT = 120;
const PADDING = { top: 16, right: 12, bottom: 24, left: 32 };
const DEFAULT_WIDTH = 320;

function formatClockTime(ms: number): string {
  return new Date(ms).toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });
}

function useContainerWidth<T extends HTMLElement>() {
  const ref = useRef<T>(null);
  const [width, setWidth] = useState(DEFAULT_WIDTH);

  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    const observer = new ResizeObserver((entries) => {
      const measured = entries[0]?.contentRect.width;
      if (measured) setWidth(measured);
    });
    observer.observe(el);
    return () => observer.disconnect();
  }, []);

  return { ref, width };
}

export function TrendChart({ title, unit, color, points }: TrendChartProps) {
  const { ref: containerRef, width } = useContainerWidth<HTMLDivElement>();
  const svgRef = useRef<SVGSVGElement>(null);
  const [hoverIndex, setHoverIndex] = useState<number | null>(null);

  const plotWidth = width - PADDING.left - PADDING.right;
  const plotHeight = HEIGHT - PADDING.top - PADDING.bottom;

  const scales = useMemo(() => {
    if (points.length === 0) return null;

    const times = points.map((p) => new Date(p.timestamp).getTime());
    const values = points.map((p) => p.value);
    const minTime = times[0];
    const maxTime = times[times.length - 1];
    const rawMin = Math.min(...values);
    const rawMax = Math.max(...values);
    const pad = rawMax === rawMin ? 1 : (rawMax - rawMin) * 0.15;
    const minValue = rawMin - pad;
    const maxValue = rawMax + pad;

    const xFor = (t: number) =>
      maxTime === minTime
        ? PADDING.left
        : PADDING.left + ((t - minTime) / (maxTime - minTime)) * plotWidth;
    const yFor = (v: number) =>
      PADDING.top + (1 - (v - minValue) / (maxValue - minValue)) * plotHeight;

    return { times, values, minTime, maxTime, rawMin, rawMax, xFor, yFor };
  }, [points, plotWidth, plotHeight]);

  if (!scales || points.length < 2) {
    return (
      <div className="trend-chart" ref={containerRef}>
        <h3 className="trend-chart__title">{title}</h3>
        <p className="station-card__hint">Not enough data yet.</p>
      </div>
    );
  }

  const { times, xFor, yFor, minTime, maxTime, rawMin, rawMax } = scales;

  const linePath = points
    .map((p, i) => `${i === 0 ? "M" : "L"}${xFor(times[i])},${yFor(p.value)}`)
    .join(" ");
  const baselineY = PADDING.top + plotHeight;
  const areaPath = `${linePath} L${xFor(maxTime)},${baselineY} L${xFor(minTime)},${baselineY} Z`;

  const lastIndex = points.length - 1;
  const midValue = (rawMin + rawMax) / 2;

  function updateHoverFromClientX(clientX: number) {
    const svg = svgRef.current;
    if (!svg) return;
    const rect = svg.getBoundingClientRect();
    const fraction = (clientX - rect.left) / rect.width;
    const targetTime = minTime + fraction * (maxTime - minTime);

    let nearest = 0;
    let nearestDelta = Infinity;
    for (let i = 0; i < times.length; i++) {
      const delta = Math.abs(times[i] - targetTime);
      if (delta < nearestDelta) {
        nearestDelta = delta;
        nearest = i;
      }
    }
    setHoverIndex(nearest);
  }

  const hover = hoverIndex !== null ? points[hoverIndex] : undefined;
  const hoverX = hoverIndex !== null ? xFor(times[hoverIndex]) : 0;
  const hoverY = hoverIndex !== null ? yFor(hover!.value) : 0;
  const tooltipLeftPct = width > 0 ? (hoverX / width) * 100 : 0;

  return (
    <div className="trend-chart" ref={containerRef}>
      <h3 className="trend-chart__title">{title}</h3>
      <div className="trend-chart__plot">
        <svg
          ref={svgRef}
          className="trend-chart__svg"
          viewBox={`0 0 ${width} ${HEIGHT}`}
          onPointerMove={(e) => updateHoverFromClientX(e.clientX)}
          onPointerDown={(e) => updateHoverFromClientX(e.clientX)}
          onPointerLeave={() => setHoverIndex(null)}
        >
          {[rawMin, midValue, rawMax].map((v) => (
            <g key={v}>
              <line
                x1={PADDING.left}
                x2={width - PADDING.right}
                y1={yFor(v)}
                y2={yFor(v)}
                className="trend-chart__gridline"
              />
              <text x={PADDING.left - 6} y={yFor(v)} className="trend-chart__tick" textAnchor="end" dy="0.32em">
                {v.toFixed(0)}
              </text>
            </g>
          ))}

          <path d={areaPath} fill={color} opacity={0.1} stroke="none" />
          <path d={linePath} fill="none" stroke={color} strokeWidth={2} strokeLinejoin="round" strokeLinecap="round" />

          <circle
            cx={xFor(times[lastIndex])}
            cy={yFor(points[lastIndex].value)}
            r={4}
            fill={color}
            stroke="var(--surface)"
            strokeWidth={2}
          />
          <text
            x={xFor(times[lastIndex]) - 8}
            y={yFor(points[lastIndex].value)}
            className="trend-chart__endpoint-label"
            textAnchor="end"
            dy="-0.6em"
          >
            {points[lastIndex].value.toFixed(1)}
            {unit}
          </text>

          <text x={PADDING.left} y={HEIGHT - 4} className="trend-chart__tick" textAnchor="start">
            {formatClockTime(minTime)}
          </text>
          <text x={width - PADDING.right} y={HEIGHT - 4} className="trend-chart__tick" textAnchor="end">
            {formatClockTime(maxTime)}
          </text>

          {hoverIndex !== null && (
            <g>
              <line
                x1={hoverX}
                x2={hoverX}
                y1={PADDING.top}
                y2={baselineY}
                className="trend-chart__crosshair"
              />
              <circle cx={hoverX} cy={hoverY} r={5} fill={color} stroke="var(--surface)" strokeWidth={2} />
            </g>
          )}
        </svg>

        {hover && (
          <div
            className="trend-chart__tooltip"
            style={{ "--tooltip-left": `${tooltipLeftPct}%` } as React.CSSProperties}
          >
            <span className="trend-chart__tooltip-value">
              {hover.value.toFixed(1)}
              {unit}
            </span>
            <span className="trend-chart__tooltip-time">{formatClockTime(times[hoverIndex!])}</span>
          </div>
        )}
      </div>
    </div>
  );
}
