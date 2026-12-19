# QuakeStream

[![CI](https://github.com/Anilduz/QuakeStream/actions/workflows/ci.yml/badge.svg)](https://github.com/Anilduz/QuakeStream/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet)
![Aspire](https://img.shields.io/badge/.NET%20Aspire-17-512BD4)
![License](https://img.shields.io/badge/license-MIT-green)

**Real-time earthquake map for Türkiye**, built with .NET Aspire, SignalR and Blazor.

QuakeStream polls the official **AFAD** event service (with **USGS** as an automatic fallback),
normalizes the events, keeps track of revisions (providers often update magnitude and location
minutes after the first report) and pushes every change to the browser the moment it is seen.

## Features

- **Live map**: Leaflet + CARTO dark tiles, marker size and colour by magnitude, new events pulse.
- **Push, not poll**: the browser never polls; changes travel API → SignalR → Blazor circuit → JS.
- **Revision aware**: events are upserted by id; clients are told whether an event is new or a revision.
- **Provider fallback**: AFAD first, USGS if AFAD is down. Providers are behind one `IEarthquakeSource` interface.
- **Observability**: custom OpenTelemetry metrics (`quakestream.quakes.ingested`, `quakestream.poll.duration`, …)
  and traces, visible in the Aspire dashboard next to HTTP and SignalR telemetry.
- **Resilience**: standard HTTP resilience pipeline (retry, circuit breaker, timeouts) from Aspire service defaults.
- **REST API** with OpenAPI for anything that isn't a browser.

## Architecture

```mermaid
flowchart LR
    AFAD[(AFAD event service)] -- poll --> SRC
    USGS[(USGS FDSN)] -. fallback .-> SRC
    subgraph API [quakes-api]
        SRC[FallbackEarthquakeSource] --> W[IngestionWorker]
        W --> S[(EarthquakeStore)]
        W --> N[SignalR notifier]
        S --> R[REST /api/quakes]
        N --> H[/hubs/quakes/]
    end
    subgraph WEB [web]
        F[QuakeFeed<br/>1 hub connection] --> C[Blazor circuits]
        C --> M[Leaflet map via JS interop]
    end
    H -- QuakeReceived --> F
    AppHost[[Aspire AppHost]] -. orchestrates, service discovery, OTEL .-> API & WEB
```

| Project | Role |
|---|---|
| `QuakeStream.AppHost` | Aspire orchestration: starts the API and the web app, wires service discovery and the dashboard |
| `QuakeStream.ServiceDefaults` | OpenTelemetry, health checks, resilience, service discovery |
| `QuakeStream.Core` | Domain model, AFAD/USGS parsers, store, ingestion worker, telemetry |
| `QuakeStream.Api` | Minimal API, strongly typed SignalR hub, background ingestion |
| `QuakeStream.Web` | Blazor Server UI; a single shared hub connection fans out to every circuit |
| `tests/QuakeStream.Tests` | Parser, store and worker unit tests; API + SignalR integration tests with `WebApplicationFactory` |

## Run it

Requirements: .NET 10 SDK.

```bash
git clone https://github.com/Anilduz/QuakeStream
cd QuakeStream
dotnet run --project src/QuakeStream.AppHost
```

The console prints the Aspire dashboard URL. Open the `web` endpoint from there for the map.

Run the services without Aspire:

```bash
dotnet run --project src/QuakeStream.Api --launch-profile http   # http://localhost:5356
dotnet run --project src/QuakeStream.Web --launch-profile http
```

### API

| Method | Path | Description |
|---|---|---|
| GET | `/api/quakes?limit=200&minMagnitude=0` | Recent events, newest first |
| GET | `/api/quakes/{id}` | Single event (`afad:123456`, `usgs:us7000…`) |
| GET | `/api/quakes/stats` | Counts and strongest event for the last 24 hours |
| WS | `/hubs/quakes` | SignalR hub: `QuakeReceived(quake, isRevision)`, `GetRecent(limit, minMagnitude)` |

### Configuration

`src/QuakeStream.Api/appsettings.json`:

```json
"Ingestion": { "PollInterval": "00:00:30", "InitialLookback": "2.00:00:00", "RevisionWindow": "01:00:00" },
"Providers": { "Afad": { "MinMagnitude": 1.0 }, "Usgs": { "MinMagnitude": 2.5 } }
```

## Tests

```bash
dotnet test
```

- AFAD responses mix strings and numbers (`"magnitude": "4.6"` vs `2.1`); fixtures cover both.
- `IngestionWorker` is driven with `FakeTimeProvider` to verify look-back windows, revision handling and failure recovery.
- An integration test connects a real SignalR client to the in-memory test server and asserts the push arrives.

## Data sources and disclaimer

- [AFAD Deprem Dairesi Başkanlığı](https://deprem.afad.gov.tr/) event service
- [USGS Earthquake Hazards Program](https://earthquake.usgs.gov/fdsnws/event/1/)

This is a portfolio project for information only. It is **not** an early-warning system; follow AFAD for official guidance.

## License

[MIT](LICENSE)
