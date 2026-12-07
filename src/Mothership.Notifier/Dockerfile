# Build context is the repository root, like the other C# apps.
# https://github.com/dotnet/dotnet-docker/blob/main/samples/ConsoleApp/Dockerfile.ubuntu
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG TARGETARCH
WORKDIR /source

COPY --link src/Mothership.Notifier/Mothership.Notifier.csproj src/Mothership.Notifier/
RUN dotnet restore src/Mothership.Notifier/Mothership.Notifier.csproj -a $TARGETARCH

COPY --link src/Mothership.Notifier/ src/Mothership.Notifier/
RUN dotnet publish src/Mothership.Notifier/Mothership.Notifier.csproj -a $TARGETARCH --no-restore -o /app

FROM mcr.microsoft.com/dotnet/runtime:11.0
WORKDIR /app
COPY --link --from=build /app .
# Non-root user defined by the .NET images (UID 1654).
USER $APP_UID
ENTRYPOINT ["./Mothership.Notifier"]
