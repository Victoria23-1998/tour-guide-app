# CLAUDE.md

This file guides Claude Code when working in this repository.

## Project

An audio tour guide PWA: the phone sends GPS coordinates, the backend finds nearby places (Wikipedia geosearch), generates a short narration with an AI model, caches it in MySQL, and the phone reads it aloud with the Web Speech API. See [README.md](README.md) for the product scope, MVP features and out-of-scope list.

## Current state

- **Backend** ([backend/](backend/)): ASP.NET Core minimal API on **.NET 10**, solution [TourGuide.slnx](backend/TourGuide.slnx).
  - `GET /api/places/nearby?lat=&lon=&radius=` returns Wikipedia geosearch results sorted by distance. Invalid input returns 400 (ValidationProblem), and a Wikipedia failure or timeout returns 502.
  - **Languages** (`WikipediaOptions`): places are searched in `SearchLanguage` (`en`, the most places worldwide). One `langlinks` request then gives the `PreferredLanguage` (`es`) title of each place that has one, and each place gets a `language` (the Wikipedia its title comes from). If that request fails or takes over 3 s (`WikipediaClient.TitlesTimeout`), places keep their English titles with `TitleChecked = false` (not sent to the phone), and `PlaceStore` then keeps the title it saved before, so a Spanish title is never replaced by an English stand-in. Language codes become host names (`https://{lang}.wikipedia.org`), so they are validated with a regex.
  - OpenAPI is served at `/openapi/v1.json` in Development.
  - CORS allows only the origins in `Cors:AllowedOrigins` (default `http://localhost:4200`), GET only. The setup is in [Cors/CorsExtensions.cs](backend/TourGuide.Api/Cors/CorsExtensions.cs). Origins must be `scheme://host[:port]` with no trailing slash, or the app does not start.
  - `UseHttpsRedirection()` runs only outside Development. In Development, a redirect to `https://localhost:7072` would reach the browser through the Angular dev proxy and break it.
  - **MySQL 8.4** runs locally in Docker ([compose.yaml](compose.yaml), passwords in a git-ignored `.env`). EF Core uses Oracle's `MySql.EntityFrameworkCore` provider (`UseMySQL`), because Pomelo has no EF Core 10 version. [TourGuideDbContext](backend/TourGuide.Api/Data/TourGuideDbContext.cs) has `Places` (PK = English Wikipedia `PageId`, plus `Title` and the `Language` of that title) and `Stories` (unique on `PageId` + `Language`, with the `PromptVersion` that wrote it). Migrations are in `Data/Migrations/`.
  - The connection string is `ConnectionStrings:TourGuide`. In development, compose.yaml builds it from `.env` (`ConnectionStrings__TourGuide`, host `mysql`). It is never in `appsettings.json`, and it is validated on start (`DatabaseOptions`).
  - `/api/places/nearby` waits for its save **at most 2 s** (`PlacesEndpoints.SaveWait`): normally the save takes milliseconds, so the places are saved before tour mode asks for their story, and a frozen database delays the map by 2 s instead of blocking it. It puts the places on [PlaceSaveQueue](backend/TourGuide.Api/Places/PlaceSaveQueue.cs), a bounded `Channel` (drops the oldest batch when full) that a `BackgroundService` saves through `IPlaceStore`, one scope per batch. Database errors are logged as warnings and other errors as errors, and the loop keeps running.
  - **A frozen database** (Docker Desktop crashed, `docker compose pause mysql`) accepts connections but never answers. Every request-path database step must therefore be bounded: the story endpoint uses `.WaitAsync(DatabaseSettings.Timeout)` (section `Database`, 5 s), and EF's `CommandTimeout` is set to the same value. Test it with `docker compose pause mysql` / `unpause mysql` (pause **only** `mysql`: a bare `docker compose pause` also freezes the API). `Database:MigrateOnStartup` makes the API apply migrations at start (set in compose.yaml).
  - **Privacy:** we store places, never the user's position, and the `Places` and `Stories` tables have **no timestamps**. The times when nearby places were saved or stories were created would reveal where a user walked. Don't add timestamp columns without a privacy review.
  - MySQL in `compose.yaml` is bound to `127.0.0.1`, so other devices on the LAN (the phone) can't reach it.
  - `GET /api/places/{pageId}/story` ([Stories/StoryEndpoints.cs](backend/TourGuide.Api/Stories/StoryEndpoints.cs)) returns `{ pageId, title, text, language, wikipediaUrl, audioUrl }` (`audioUrl` is null for the unsaved fallback text). It checks the `Stories` table first (the story in `PreferredLanguage`). A story saved with an older `StoryPrompt.Version` is written again and **updated in place**, and its `StoryAudios` are deleted in the same transaction, so prompt changes reach saved stories: **bump `StoryPrompt.Version` whenever the prompt changes in a way users would hear.** If the AI fails, the older story is served instead of the fallback. Otherwise it gets the Wikipedia intro in the place's language (`IWikipediaClient.GetArticleAsync(place.Language, place.Title)`), has the AI write a narration in `PreferredLanguage` (`IStoryWriter`, translating an English-only article), saves it, and returns it. If the AI fails (`StoryWriterException`: no key, quota, error), it returns the Wikipedia intro prepared by `StoryFallback.ForSpeech` (no "(…)"/"[…]" asides such as pronunciation guides, footnote gaps made spaces, about 1,000 characters) with the article's `language`, and **doesn't save it**, so the AI writes the story on a later request. Responses: unknown page 404, Wikipedia failure 502, database unavailable 503 (we don't use the AI for a story we can't cache). If a parallel request saved first, its story is returned.
    - **Budget protection:** only places in the `Places` table (shown by `/nearby`) get a story; other page ids are 404 with no Wikipedia or AI call. The endpoint is rate limited to 20 requests per minute per client IP (`AddStoryRateLimiter`, 429).
    - **Privacy:** story logs never include the page id. A page id with a log timestamp would show where a user was and when.
  - `GET /api/places/{pageId}/story/audio` ([Stories/StoryAudioEndpoint.cs](backend/TourGuide.Api/Stories/StoryAudioEndpoint.cs), same rate limit) returns the **saved** story read aloud as `audio/wav`. Only a saved story gets audio (404 otherwise, no AI call). Audio is cached in `StoryAudios` (unique on `StoryId` + `Voice`, `longblob`, about 1.6 MB for 30 s; no timestamps), so a new `Gemini:Voice` records again. Voice failure 502 (the phone then uses its own voice), database unavailable 503.
    - [Ai/GeminiSpeechWriter.cs](backend/TourGuide.Api/Ai/GeminiSpeechWriter.cs) (`ISpeechWriter`, always Gemini, whatever `Ai:Provider` is) calls the **Interactions API** (`POST v1beta/interactions`, snake_case JSON: `input[].content[].text` + an `annotations` item `{type: "speech_metadata", style}`, `response_format: {type: "audio"}`, `generation_config.speech_config[].voice`). The style is sent apart from the text, because the text is read word for word. The audio is base64 in an item `{type: "audio", data}`, found by its type anywhere in the answer. It's a WAV (24 kHz, 16-bit, mono); raw PCM gets a header (`AsWav`). Settings: `Gemini:SpeechModel` (`gemini-3.8-flash-tts`), `Gemini:Voice` (`Charon`), `Gemini:SpeechStyle`, `Gemini:SpeechTimeoutSeconds` (45 per try). The first request takes about 10 s.
    - [Ai/GeminiApi.cs](backend/TourGuide.Api/Ai/GeminiApi.cs) is shared by both Gemini clients: key header, one retry on 5xx, logging, and every failure becomes `StoryWriterException`.
  - `Program.cs` only calls the `AddXxx(configuration)` extensions (`AddWikipedia`, `AddFrontendCors`, `AddTourGuideDatabase`, `AddStoryWriter`). Each one validates its options on start, and [ConfigValidationTests](backend/TourGuide.Api.Tests/ConfigValidationTests.cs) checks them through `IStartupValidator`.
  - **AI:** `Ai:Provider` picks the `IStoryWriter`: `Gemini` (default, free tier) or `Claude` (paid). Both send the same [StoryPrompt](backend/TourGuide.Api/Ai/StoryPrompt.cs) (system text per target language, article wrapped as data).
    - [Ai/GeminiStoryWriter.cs](backend/TourGuide.Api/Ai/GeminiStoryWriter.cs) calls the REST `generateContent` API with a typed `HttpClient` (no SDK). Model `gemini-3.5-flash-lite` (`Gemini:Model`, validated because it is part of the URL), key `Gemini:ApiKey` from **user-secrets**, sent in the `x-goog-api-key` header (never `?key=`, which would end up in logged URLs). A 5xx (often 503 "high demand") gets one more try after 1 s; a 429 (quota) or any other failure gives the Wikipedia fallback. It accepts only `finishReason == "STOP"` and skips `thought` parts. Without a key it throws at once, without calling Google.
    - [Ai/ClaudeStoryWriter.cs](backend/TourGuide.Api/Ai/ClaudeStoryWriter.cs) uses the official `Anthropic` C# SDK (13.x) with `claude-opus-5-5`, effort `low`, and server-side refusal fallback (`server-side-fallback-2026-07-01`, `Fallbacks = new Default()`). In this SDK, beta messages are a union: use `new BetaUserMessageParam { Content = ... }`. The key is `Anthropic:ApiKey` from **user-secrets**; without it, the SDK falls back to the `ANTHROPIC_API_KEY` environment variable. Settings are in `AnthropicOptions` (section `Anthropic`).
  - The folder is `Ai/`, not `Anthropic/`: a `TourGuide.Api.Anthropic` namespace would hide the SDK's `Anthropic` namespace.
  - Tests live in [TourGuide.Api.Tests](backend/TourGuide.Api.Tests/) (xUnit + [TourGuideApiFactory](backend/TourGuide.Api.Tests/TourGuideApiFactory.cs), which swaps MySQL for SQLite in memory). Shared fakes (`FakeWikipediaClient`, `FakeStoryWriter`, `FakeSpeechWriter`) are in [Fakes.cs](backend/TourGuide.Api.Tests/Fakes.cs). Tests never call Gemini or Claude.
- **Frontend** ([frontend/](frontend/)): Angular **22**, standalone components, signals, no NgModules. `routes` is empty. Tailwind CSS **v4** is wired through PostCSS ([.postcssrc.json](frontend/.postcssrc.json), `@import 'tailwindcss'` in [styles.css](frontend/src/styles.css)); there is no `tailwind.config.js`.
  - [App](frontend/src/app/app.ts) is a full-screen map with a floating header and one bottom message at a time: location problems, the selected place card, a places error, or loading and empty pills.
  - [UserLocation](frontend/src/app/location/user-location.ts) wraps `navigator.geolocation.watchPosition` and exposes `position` and `status` signals.
  - [NearbyPlaces](frontend/src/app/places/nearby-places.ts) loads `/api/places/nearby` with `httpResource`. It searches again only after a move of more than 200 m (a `computed` with a custom `equal`), and it keeps the last list while the next one loads.
  - [TourMap](frontend/src/app/map/tour-map.ts) uses **MapLibre GL JS** with the OpenFreeMap `liberty` style (no API key). It follows the user and shows a re-center button after a drag. It draws places as GeoJSON `circle` and `symbol` layers (inputs `places` and `selectedId`, output `placeSelect`). Label fonts must be fonts the style serves, such as `Noto Sans Bold`.
  - **Stories and speech:** the place card has a **Listen** button. [PlaceStories](frontend/src/app/stories/place-stories.ts) loads `/api/places/{id}/story` with `httpResource`, only when asked (stories use the AI quota). A second load of the same place sends no request. [Narrator](frontend/src/app/speech/narrator.ts) `speak(text, language, audioUrl)` downloads the AI voice as a blob (`preparing` is true meanwhile, and the Stop button says "Preparing the voice…") and plays it with one `<audio>` element (`AUDIO_PLAYER` token; tests use a fake, jsdom can't play). `unlock()` plays a silent WAV on that element inside the tap, so iPhone Safari lets it play later. Any audio failure (no `audioUrl`, HTTP error, blocked `play()`) falls back to the phone's voice: `speechSynthesis` and a voice for the story's `language` (`pickVoice`: `es` matches `es-ES`, `es-MX` and Android's `es_US`), in sentence chunks of 200 characters or less, because Chrome cuts long utterances. It keeps its own reference to `speechSynthesis`, so `stop()` on destroy still works in tests.
  - **Tour mode** (headphones button, top-left): [Tour](frontend/src/app/tour/tour.ts) picks the closest untold place within 60 m, and the App opens it and plays it when nothing else is playing or loading. **Stop** in tour mode also skips the other places in range (`skipNearby`), so the tour goes quiet until the user walks on. Starting the tour calls `narrator.unlock()` inside the tap, because iPhone Safari only allows speech after a user gesture.
  - Angular calls the API with relative `/api/...` URLs. In development, `ng serve` forwards them to `http://localhost:5063` ([proxy.conf.json](frontend/proxy.conf.json)), so the backend must be running too. The proxy also makes the app work on a phone over the LAN.
  - MapLibre is loaded with a dynamic `import()`, so it is a lazy chunk and not part of the initial bundle. Use only `import type` for it in other files.
  - MapLibre's web worker is copied to `/maplibre/` by an `assets` entry in [angular.json](frontend/angular.json) and set with `setWorkerUrl`, because the bundler does not emit it. Its CSS is in the `styles` array.
  - MapLibre's CSS is unlayered, so it beats Tailwind utilities (which are in a CSS layer). For example, it forces `position: relative` on the map container, so size that element with `size-full` and not `absolute inset-0`.
  - **PWA:** `@angular/service-worker` is registered in production builds only (`app.config.ts`). [ngsw-config.json](frontend/ngsw-config.json) prefetches the app shell and the MapLibre worker, and has **no `dataGroups`**: `/api` responses are never cached. The manifest is [public/manifest.webmanifest](frontend/public/manifest.webmanifest); icons are in `public/icons/` (`any` icons, separate `maskable` ones with the art inside the 80 % safe zone, and `apple-touch-icon.png` for iPhone). `ng serve` (even with `--configuration production`) changes the files it serves, so the service worker fails its hash check there: test the PWA with `npm run build` served as-is by a static server, **on another port than 4200** (a service worker left on 4200 breaks `npm start` until you unregister it in DevTools). `navigationUrls` excludes `/api/**`, the app shell (`main-*.js`, CSS, index) is prefetched, and `chunk-*.js` and the MapLibre worker are cached when the page loads them, so the 1.1 MB map chunk isn't downloaded twice. [AppUpdates](frontend/src/app/pwa/app-updates.ts) shows "A new version is ready · Reload" (`SwUpdate.versionUpdates`), reloads on `unrecoverable`, and checks for updates hourly.

## Commands

**Windows Smart App Control** is on on the dev machine. It blocks newly built unsigned files ("Una directiva de Control de aplicaciones bloqueó este archivo"), including `TourGuide.Api.dll` and the test DLL. So **all backend commands run in Docker**: `dotnet run`, `dotnet test` and `dotnet ef` don't work on the host. (`dotnet user-secrets` still works, because it doesn't load our DLL.)

Backend (from the repo root): MySQL and the API ([backend/Dockerfile](backend/Dockerfile)) run in [compose.yaml](compose.yaml). The API listens on `127.0.0.1:5063`, applies EF migrations at start (`Database__MigrateOnStartup`), and reads user-secrets (e.g. `Gemini:ApiKey`) from the user-secrets folder, mounted read-only.

```powershell
docker compose up -d --build   # start MySQL + API (rebuild the API after code changes); needs .env (copy .env.example)
docker compose logs -f api     # API logs
docker compose stop            # stop
docker compose pause mysql     # simulate a frozen database (unpause mysql to undo; not a bare `pause`, which freezes the API too)
```

Backend tests in a Linux container (from the repo root):

```powershell
docker run --rm -v "${PWD}/backend:/src" -v tourguide-nuget:/root/.nuget/packages -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet test TourGuide.slnx --artifacts-path /tmp/artifacts
# one class: add --filter "FullyQualifiedName~PlacesEndpointsTests"
```

New EF migration (runs `dotnet ef` in a container and copies `Data/Migrations` back): `./backend/ef.ps1 migrations add <Name> --output-dir Data/Migrations`.

Gotcha: Docker Compose (bake) refuses to build if the shell's working directory has a lowercase drive letter (`c:\Users\...`), asking for `--allow=fs.read=backend\Dockerfile`. Run it from `C:\...` (uppercase). Don't disable the entitlement check.

Frontend (from `frontend`):

```powershell
npm install
npm start          # ng serve → http://localhost:4200 (proxies /api to the backend; start it with docker compose)
npm run start:phone   # HTTPS on the LAN → https://<PC-IP>:4200 (phones allow geolocation only on HTTPS)
npm run build      # production build (budgets: 500kB warn / 1MB error initial; 4kB/8kB per component style)
npm test           # ng test → Vitest with jsdom
npx ng test --include src/app/app.spec.ts   # single spec file
npx prettier --write .
```

## Conventions

- **Architecture rule:** the Angular app talks only to the .NET API. External services (Wikipedia, AI model) are called from the backend so API keys never reach the frontend. Generated stories are cached in MySQL, so check the cache before calling the AI.
- **Frontend:** Angular file naming without suffixes (`app.ts`, `app.html`, `app.css`, `app.spec.ts`; class `App`). Component selector prefix `app`. Prettier: 100 columns, single quotes, Angular parser for HTML. Strict TypeScript (see [tsconfig.json](frontend/tsconfig.json)). Use Tailwind utility classes for styling.
- **Backend:** nullable reference types and implicit usings are enabled. Minimal API style.
  - Group code by feature folder: endpoints go in `Places/PlacesEndpoints.cs` as a `MapXxxEndpoints()` extension that `Program.cs` calls.
  - External APIs live in their own folder (`Wikipedia/`) as an interface plus a typed `HttpClient`, with settings bound from `appsettings.json` (`WikipediaOptions`).
  - Options use DataAnnotations with `ValidateOnStart()`, so bad config stops the app at startup.
  - Endpoints bind numeric query values as `string?` and parse them in `Validate`, so malformed input gets the same 400 ValidationProblem as out-of-range input. Use `double.IsFinite` to reject `NaN`/`Infinity`.
  - Never log user coordinates. They are personal data.
  - Format numbers in URLs with `CultureInfo.InvariantCulture`. The dev machine uses the Spanish locale, which would turn decimal points into commas.
  - Wikipedia requires a descriptive `User-Agent`.
- **Backend tests:** use a fake `HttpMessageHandler` for client tests and replace the interface in DI for endpoint tests. Tests never call the real network or MySQL. Endpoint tests use `IClassFixture<TourGuideApiFactory>`, which shares one SQLite database per test class, so use page ids that no other test in the class uses. Store tests create their own SQLite connection.
- **Frontend tests:** Vitest globals (`describe`/`it`/`expect`/`vi`) with Angular `TestBed`. jsdom has no WebGL or real geolocation: fake `navigator` with `vi.stubGlobal`, provide a fake `UserLocation`, and replace `TourMap` with a stub component that has the same inputs and outputs (see [app.spec.ts](frontend/src/app/app.spec.ts)). For HTTP, use `provideHttpClientTesting()` and `HttpTestingController`. After a signal change, an `httpResource` needs `TestBed.tick()` plus one macrotask before you check the result, and `whenStable()` hangs while a test request is still pending (see [nearby-places.spec.ts](frontend/src/app/places/nearby-places.spec.ts)).
- **Workflow:** one GitHub issue per feature, work on a branch, merge to `main` through small, focused pull requests.
- The repo is developed on Windows. Use PowerShell syntax in docs.
