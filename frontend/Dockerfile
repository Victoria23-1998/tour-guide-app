# The Angular app for production: built here, then served by Caddy, which also gets the HTTPS certificate and
# sends /api to the API. Used by compose.prod.yaml. Build context: the frontend folder.

# Debian-based (not Alpine): the build tools' native parts (esbuild, lmdb…) ship for glibc first.
FROM node:24-slim AS build
WORKDIR /src
# Install first, in its own layer, so changing code doesn't download the packages again.
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
RUN npm run build

FROM caddy:2-alpine
COPY Caddyfile /etc/caddy/Caddyfile
COPY --from=build /src/dist/frontend/browser /srv
