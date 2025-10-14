FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore
RUN dotnet publish -c Release -o /app/publish --no-restore
RUN apt-get update \
  && apt-get install -y curl unzip ca-certificates \
  && rm -rf /var/lib/apt/lists/* \
  && curl -fsSL https://bun.sh/install | bash \
  && mv /root/.bun/bin/bun /usr/local/bin/bun \
  && rm -rf /root/.bun

WORKDIR /src/script
RUN bun install
WORKDIR /src

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
WORKDIR /app

# Create non-root user for security
RUN groupadd -r appuser && useradd -r -g appuser appuser


COPY --from=build /app/publish .
COPY ./script ./script

# Create directory for data protection keys and set ownership
RUN mkdir -p /app/keys && chown -R appuser:appuser /app

# Switch to non-root user
USER appuser

EXPOSE 8080

ENV ASPNETCORE_ENVIRONMENT=Production
ENTRYPOINT ["dotnet", "ExileplanetBlazor.dll"]