# Build stage
# Floating tags (sdk:11.0 / aspnet:11.0). Pin by digest when a release must be bit-reproducible.
# Context: repository root (Central Package Management files live there).
# The result works on every platform, so this stage always runs on the platform of the build computer.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY .editorconfig Directory.Build.props Directory.Packages.props nuget.config ./
COPY src/Presentation/Elementum.Worker/Elementum.Worker.csproj Presentation/Elementum.Worker/
COPY src/Core/Elementum.Application/Elementum.Application.csproj Core/Elementum.Application/
COPY src/Core/Elementum.Contracts/Elementum.Contracts.csproj Core/Elementum.Contracts/
COPY src/Core/Elementum.Domain/Elementum.Domain.csproj Core/Elementum.Domain/
COPY src/Infrastructure/Elementum.Infrastructure/Elementum.Infrastructure.csproj Infrastructure/Elementum.Infrastructure/
RUN dotnet restore Presentation/Elementum.Worker/Elementum.Worker.csproj

COPY src/ .
WORKDIR /src/Presentation/Elementum.Worker
RUN dotnet publish -c Release -o /app/publish --no-restore -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
COPY --from=build /app/publish .

# The base image sets another port (8080). Together with Urls, this causes a warning at every start.
EXPOSE 5094
ENV Urls=http://+:5094 ASPNETCORE_HTTP_PORTS=
USER $APP_UID

HEALTHCHECK --interval=10s --timeout=5s --start-period=40s --retries=5 \
    CMD curl -f http://127.0.0.1:5094/health/live || exit 1

ENTRYPOINT ["dotnet", "Elementum.Worker.dll"]
