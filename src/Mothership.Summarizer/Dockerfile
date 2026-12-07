# Build context is the repository root, because the summarizer references Mothership.Contracts.
# https://github.com/dotnet/dotnet-docker/blob/main/samples/ConsoleApp/Dockerfile.ubuntu
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG TARGETARCH
WORKDIR /source

COPY --link src/Mothership.Contracts/Mothership.Contracts.csproj src/Mothership.Contracts/
COPY --link src/Mothership.Summarizer/Mothership.Summarizer.csproj src/Mothership.Summarizer/
RUN dotnet restore src/Mothership.Summarizer/Mothership.Summarizer.csproj -a $TARGETARCH

COPY --link src/Mothership.Contracts/ src/Mothership.Contracts/
COPY --link src/Mothership.Summarizer/ src/Mothership.Summarizer/
RUN dotnet publish src/Mothership.Summarizer/Mothership.Summarizer.csproj -a $TARGETARCH --no-restore -o /app

FROM mcr.microsoft.com/dotnet/runtime:11.0
WORKDIR /app
COPY --link --from=build /app .
# Non-root user defined by the .NET images (UID 1654).
USER $APP_UID
ENTRYPOINT ["./Mothership.Summarizer"]
