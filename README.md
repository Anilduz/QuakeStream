# QuakeStream

[![CI](https://github.com/Anilduz/QuakeStream/actions/workflows/ci.yml/badge.svg)](https://github.com/Anilduz/QuakeStream/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet)
![Aspire](https://img.shields.io/badge/.NET%20Aspire-17-512BD4)
![License](https://img.shields.io/badge/license-MIT-green)

**Real-time earthquake map for Türkiye**, built with .NET Aspire, SignalR and Blazor.

**Live site:** [depremler.site](https://depremler.site)

🇹🇷 [Türkçe açıklama](#türkçe)

QuakeStream polls the official **AFAD** event service (with **USGS** as an automatic fallback),
normalizes the events, keeps track of revisions (providers often update magnitude and location
minutes after the first report) and pushes every change to the browser the moment it is seen.

## Features

- **Live map**: Leaflet + CARTO dark tiles, marker size and colour by magnitude, new events pulse.
- **Push, not poll**: the browser never polls; changes travel API → SignalR → Blazor circuit → JS.
- **Revision aware**: events are upserted by id; clients are told whether an event is new or a revision.
- **Provider fallback**: AFAD first, then Kandilli Observatory, then USGS. Providers are behind one `IEarthquakeSource` interface; the same event reported by two providers is stored once.
- **Durable history**: events, the archive, subscribers and settings are saved to SQL Server when `ConnectionStrings:Depremler` is set in the server's `appsettings.Local.json`, otherwise to a SQLite file (`App_Data/quakestream.db`, used for local runs and tests). The last 30 days are restored on startup, so a recycled app pool opens with a full map. Public pages read from memory and the output cache, so traffic does not turn into database queries.
- **Moving from SQLite to SQL Server**: on the first start with a connection string, the app copies everything from `App_Data/quakestream.db` into the empty SQL Server tables (ids kept), writes `App_Data/quakestream.db.imported` and leaves the SQLite file as a backup.
- **Filters and charts**: time range (24 h / 7 d / 30 d), magnitude, depth and province filters, a density heatmap, per-day counts and a magnitude histogram.
- **Mobile layout**: full-screen map with a bottom sheet for the list and filters.
- **Shareable event pages**: `/deprem/{provider}/{id}` with Open Graph/Twitter tags, canonical URL, a mini map and share buttons; plus `sitemap.xml` and `robots.txt`.
- **Near me (opt-in)**: distance to each event and browser notifications for nearby strong events, only after an explicit, unticked consent box; the location is rounded to ~1 km and never stored. See `/aydinlatma-metni`.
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
| GET | `/api/quakes?limit=200&minMagnitude=0` | Events, newest first. Also `maxMagnitude`, `from`, `to`, `hours`, `province`, `minDepth`, `maxDepth` |
| GET | `/api/quakes.geojson` | Same filters as a GeoJSON FeatureCollection |
| GET | `/feed.xml?minMagnitude=3` | RSS 2.0 feed of the latest 50 events |
| GET | `/healthz` | Health (poll freshness, storage) as JSON |
| GET | `/openapi/v1.json` | OpenAPI document |
| GET | `/api/quakes/{id}` | Single event (`afad:123456`, `usgs:us7000…`) |
| GET | `/api/quakes/stats` | Counts and strongest event for the last 24 hours |
| WS | `/hubs/quakes` | SignalR hub: `QuakeReceived(quake, isRevision)`, `GetRecent(limit, minMagnitude)` |

### Configuration

`src/QuakeStream.Api/appsettings.json`:

```json
"Ingestion": { "PollInterval": "00:01:00", "InitialLookback": "2.00:00:00", "RevisionWindow": "01:00:00" },
"Providers": { "Afad": { "MinMagnitude": 1.0 }, "Kandilli": { "Enabled": true }, "Usgs": { "MinMagnitude": 2.5 } },
"Storage": { "Path": "App_Data/quakestream.db", "HistoryWindow": "30.00:00:00" }   // empty Path = memory only
```

### Worldwide data and languages

- Türkiye comes from AFAD (Kandilli as fallback); the rest of the world from USGS. Both are fetched every minute and merged; the same event reported by two agencies is shown once.
- Every event carries an ISO country code. Filter with `?country=JP` on `/api/quakes`, `/api/quakes.geojson` and `/feed.xml` (`&lang=en` for an English feed).
- Turkish lives at `/`, English at `/en` (`/en/earthquake/...`, `/en/privacy`), linked with `hreflang` and listed in the sitemap.

### Admin panel (`/cms`)

Sign in at `/cms/giris` to see ingestion status, sources, application logs and error logs (kept 30 days in the database). No account exists by default. To create one on the server, put this in `appsettings.Local.json` next to `web.config` (never commit it; if the file already has settings, add `"Admin"` inside the same outer braces, separated by a comma), start the app once, sign in, then delete the `Password` line and change the password from `/cms/sifre`:

```json
{ "Admin": { "Username": "<user>", "Password": "<at least 12 characters>" } }
```

The site process needs write access to `App_Data/` for the database.

Other panel pages: **Bakım modu** (`/cms/bakim`, 503 maintenance page for visitors) and **Analitik ve SEO** (`/cms/analitik`): Google Tag Manager container id and an optional Search Console verification token. GTM loads only after the visitor accepts analytics in the cookie window (Consent Mode v2, all signals denied by default); without a container id no banner is shown. `Analytics:GtmId` in configuration works as a fallback.

## Tests

```bash
dotnet test
```

- AFAD responses mix strings and numbers (`"magnitude": "4.6"` vs `2.1`); fixtures cover both.
- `IngestionWorker` is driven with `FakeTimeProvider` to verify look-back windows, revision handling and failure recovery.
- An integration test connects a real SignalR client to the in-memory test server and asserts the push arrives.

## Data sources and disclaimer

- [AFAD Deprem Dairesi Başkanlığı](https://deprem.afad.gov.tr/) event service
- [Kandilli Rasathanesi](http://www.koeri.boun.edu.tr/scripts/lst0.asp)
- [USGS Earthquake Hazards Program](https://earthquake.usgs.gov/fdsnws/event/1/)

This is a portfolio project for information only. It is **not** an early-warning system; follow AFAD for official guidance.

## Türkçe

**QuakeStream**, Türkiye için gerçek zamanlı deprem haritasıdır. .NET Aspire, SignalR ve Blazor ile geliştirildi. Canlı site: [depremler.site](https://depremler.site)

Uygulama resmi **AFAD** deprem servisini düzenli aralıklarla sorgular; AFAD'a ulaşılamazsa otomatik olarak **USGS**'e geçer. Gelen olayları tek bir modele dönüştürür, revizyonları takip eder (sağlayıcılar büyüklük ve konum bilgisini ilk duyurudan dakikalar sonra güncelleyebiliyor) ve her değişikliği görüldüğü anda tarayıcıya iletir.

### Öne çıkanlar

- **Canlı harita**: Leaflet + CARTO koyu tema; işaretçinin boyutu ve rengi büyüklüğe göre değişir, yeni depremler yanıp söner.
- **Polling yok, push var**: Tarayıcı hiçbir zaman sorgu atmaz; değişiklik API → SignalR → Blazor circuit → JS yoluyla gelir.
- **Revizyon takibi**: Olaylar id'ye göre upsert edilir; istemciye olayın yeni mi yoksa güncelleme mi olduğu bildirilir.
- **Sağlayıcı yedeği**: Önce AFAD, düşerse USGS. İkisi de tek bir `IEarthquakeSource` arayüzünün arkasında.
- **Gözlemlenebilirlik**: Özel OpenTelemetry metrikleri ve trace'ler Aspire dashboard'unda HTTP ve SignalR telemetrisiyle birlikte görünür.
- **Dayanıklılık**: Aspire service defaults ile gelen retry, circuit breaker ve timeout ayarları.
- Tarayıcı dışı kullanım için OpenAPI destekli **REST API** (`/api/quakes`, `/api/quakes/{id}`, `/api/quakes/stats`) ve `/hubs/quakes` SignalR hub'ı.

### Çalıştırma

Gereksinim: .NET 10 SDK.

```bash
git clone https://github.com/Anilduz/QuakeStream
cd QuakeStream
dotnet run --project src/QuakeStream.AppHost
```

Konsolda Aspire dashboard adresi yazar; haritayı görmek için oradan `web` endpoint'ini açın. Aspire olmadan çalıştırmak isterseniz `src/QuakeStream.Api` ve `src/QuakeStream.Web` projelerini `--launch-profile http` ile ayrı ayrı başlatabilirsiniz. Sorgu aralığı ve minimum büyüklük gibi ayarlar `src/QuakeStream.Api/appsettings.json` içinde.

### Testler

```bash
dotnet test
```

AFAD yanıtlarındaki string/sayı karışık alanlar, `FakeTimeProvider` ile sürülen ingestion worker ve gerçek bir SignalR istemcisiyle yapılan entegrasyon testi kapsanıyor.

### Uyarı

Bu proje bilgilendirme amaçlı bir portfolyo çalışmasıdır, **erken uyarı sistemi değildir**. Resmi bilgi ve yönlendirmeler için AFAD'ı takip edin.

## License

[MIT](LICENSE)
