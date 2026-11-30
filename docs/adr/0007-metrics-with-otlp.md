# 7. Send metrics with OpenTelemetry (OTLP)

**Status:** accepted

## Context

.NET and the libraries already provide many metrics, and the Worker adds its own, such as the time of the last successful import. To see them in a dashboard, they must get to a monitoring system like Prometheus.

Prometheus usually fetches metrics from a `/metrics` endpoint. For .NET, the OpenTelemetry package for this endpoint is only available as a beta (1.21.0-beta.1 in November 2026). In addition, the API is public, so the endpoint would have to be protected.

## Decision

The API and the Worker **send** their metrics with the OpenTelemetry protocol (OTLP). Prometheus can receive them directly since version 3. They are only collected and sent if the standard variable `OTEL_EXPORTER_OTLP_ENDPOINT` is set.

Compose contains Prometheus and a Grafana dashboard as an optional addition (`docker-compose.monitoring.yml`).

## Alternatives

- **`/metrics` endpoint with the beta package:** depends on a package without a stable version, and needs a separate, protected port.
- **OpenTelemetry Collector between the services and Prometheus:** useful with several monitoring systems or many services. Here, it would only be one more part to operate.
- **Without OpenTelemetry, for example with `prometheus-net`:** would only work with Prometheus.

## Consequences

- Only stable packages are used, and the API has no additional public endpoint.
- Other systems that support OTLP can be used without changing the code.
- Prometheus cannot tell by itself when a service is down, because it does not fetch anything. Alert rules therefore check whether each service still sends metrics, and how long ago the last successful import was.
