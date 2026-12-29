# Tour Guide App

An audio tour guide in your pocket. The app detects where you are and tells you the history and interesting facts about the places around you, in real time, while you walk.

## The problem

Many travellers like exploring new places at their own pace, without joining a guided tour. But they still want to learn about the history and stories behind what they see. Today there's no convenient app that works like a personal tour guide, speaking to you as you move around the city.

## Target users

Independent travellers who enjoy history and curious facts, and who prefer exploring on their own instead of following a group.

## MVP features

1. Show the user's location on a map.
2. Find nearby points of interest.
3. When the user gets close to a place, show a short story about it.
4. Read the story aloud with text-to-speech.

### Out of scope for the MVP

- User accounts and favourites
- Choosing the language in the app: stories are in Spanish (a server setting), and the app's buttons are in English
- Offline mode
- Background location (requires a native app, planned with Capacitor)

## Tech stack

| Layer | Technology |
|---|---|
| Frontend | Angular (PWA), Tailwind CSS |
| Backend | .NET Web API, C#, Entity Framework Core |
| Database | MySQL |
| Places data | Wikipedia API (geosearch) |
| Story generation | Google Gemini (free tier), or Claude; called from the backend |
| Audio | Browser text-to-speech (Web Speech API) |
| Native app (later) | Capacitor |

## Architecture

The Angular app runs on the user's phone and only talks to our .NET API. The API calls external services and stores results in MySQL.

```
Phone (Angular PWA)  →  .NET API  →  Wikipedia API
                            │     →  AI model
                            ↓
                          MySQL (cached places and stories)
```

### Main flow

1. The phone sends its GPS coordinates to the API.
2. The API asks English Wikipedia for nearby places (it has the most places worldwide), uses the Spanish name of each place that has a Spanish article, and returns them.
3. When the user gets close to a place, the phone asks the API for its story.
4. The API checks MySQL first. If the story isn't saved yet, it gets the Wikipedia article (Spanish when it exists, otherwise English), asks the AI model to turn it into a short tour guide narration **in Spanish**, saves it, and returns it.
   If the AI isn't available (no key, the free daily limit is used up, an error), the API returns the Wikipedia text instead and doesn't save it.
5. The phone reads the story aloud, with a voice for the story's language.

### Why a backend?

- **Security:** the AI API key stays on the server, never in the frontend.
- **Cost and speed:** each story is generated once and cached in MySQL.
- **Flexibility:** we can change data sources without updating the app.

## Repository structure

```
tour-guide-app/
├── .github/workflows/    GitHub Actions: builds the production images
├── backend/
│   └── TourGuide.Api/    .NET Web API
├── frontend/             Angular app (+ Dockerfile and Caddyfile for production)
├── docs/deploy.md        How to put the app on the internet (Google Cloud, free)
├── compose.yaml          Development: MySQL + the API in Docker
├── compose.prod.yaml     Production: MySQL + the API + Caddy (HTTPS)
└── README.md
```

## Getting started

Requirements: Docker Desktop, Node.js (LTS), and the .NET SDK 10 (only for `dotnet user-secrets`).

**1. Passwords (once).** Copy `.env.example` to `.env` and choose your own passwords. `.env` is not committed.

**2. AI key (once, free).** Stories are written by Google Gemini, which has a free tier. Create a key at https://aistudio.google.com ("Get API key", no card needed) and save it as a user secret. Run this in your own terminal, so the key stays on your PC and never reaches the app or git:

```powershell
cd backend/TourGuide.Api
dotnet user-secrets set "Gemini:ApiKey" "your-key"
```

Without a key the app still works: stories are the Wikipedia text. To use Claude instead (paid), set `Ai:Provider` to `Claude` and save `Anthropic:ApiKey` the same way.

**3. Run the app:**

```powershell
# Backend (MySQL + API on http://localhost:5063). It creates the database tables on first start.
docker compose up -d --build

# Frontend: http://localhost:4200 (forwards /api to the backend)
cd frontend
npm install
npm start
```

Then open http://localhost:4200. Stop the backend with `docker compose stop`.

The API runs in Docker because Windows Smart App Control blocks the unsigned files that `dotnet run` builds.

## Deployment

The app runs on a free Google Cloud server (e2-micro) with Docker Compose ([compose.prod.yaml](compose.prod.yaml)). Caddy serves the app, sends `/api` to the API and gets the HTTPS certificate by itself. GitHub Actions builds the images on every merge to `main` ([images.yml](.github/workflows/images.yml)), and the server only downloads them. Step by step: [docs/deploy.md](docs/deploy.md).

## Development workflow

- Every feature starts as a GitHub issue.
- Work happens on a branch, and changes go into `main` through a pull request.
- Pull requests are reviewed with AI tools (Copilot, Claude Code) before merging.
- Keep pull requests small and focused on one feature.