FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore
RUN dotnet publish -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
WORKDIR /app

# Create non-root user for security
RUN groupadd -r appuser && useradd -r -g appuser appuser

# Create directory for data protection keys with correct permissions
RUN mkdir -p /app/keys && chown -R appuser:appuser /app/keys

RUN apt-get update \
  && apt-get install -y curl unzip ca-certificates \
  && rm -rf /var/lib/apt/lists/* \
  && curl -fsSL https://bun.sh/install | bash \
  && mv /root/.bun/bin/bun /usr/local/bin/bun \
  && rm -rf /root/.bun

# copy JS manifests and install sitemap deps
COPY script/package.json ./script/package.json
COPY script/bun.lockb ./script/bun.lockb
RUN bun install --production --cwd ./script

COPY ./script ./script
COPY --from=build /app/publish .

RUN chown -R appuser:appuser /app

USER appuser

# Declare volume for data protection keys
VOLUME ["/app/keys"]

EXPOSE 8080

ENV ASPNETCORE_ENVIRONMENT=Production
ENV ASPNETCORE_URLS=http://0.0.0.0:8080
ENV Logging__Console__FormatterName=Simple

ENTRYPOINT ["dotnet", "ExileplanetBlazor.dll"]