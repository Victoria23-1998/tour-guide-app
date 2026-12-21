# The API in a Linux container. Used by compose.yaml (`docker compose up -d --build`), and a base for
# deployment later. Build context: the backend folder.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Restore first, in its own layer, so changing code doesn't download the NuGet packages again.
COPY TourGuide.Api/TourGuide.Api.csproj TourGuide.Api/
RUN dotnet restore TourGuide.Api/TourGuide.Api.csproj
COPY TourGuide.Api/ TourGuide.Api/
RUN dotnet publish TourGuide.Api/TourGuide.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# LAME converts story recordings from WAV to MP3 (about 6 times smaller), see Audio/LameMp3Encoder.cs.
RUN apt-get update \
    && apt-get install -y --no-install-recommends lame \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
# The image's default non-root user. The base image already listens on 8080 (ASPNETCORE_HTTP_PORTS).
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "TourGuide.Api.dll"]
