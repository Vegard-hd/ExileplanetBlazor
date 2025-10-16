FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore
RUN dotnet publish -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final

WORKDIR /app

# Create non-root user for security
RUN groupadd -r appuser && useradd -r -g appuser appuser

# Install Bun as root
RUN apt-get update \
  && apt-get install -y curl unzip ca-certificates \
  && rm -rf /var/lib/apt/lists/* \
  && curl -fsSL https://bun.sh/install | bash \
  && mv /root/.bun/bin/bun /usr/local/bin/bun \
  && rm -rf /root/.bun

# Copy application files
COPY --from=build /app/publish .

# Copy script files and install dependencies
COPY ./script/package.json ./script/tsconfig.json ./script/
WORKDIR /app/script
RUN bun install

# Copy the rest of the script files
COPY ./script .

# Back to app directory
WORKDIR /app

# Create directory for data protection keys with correct permissions
RUN mkdir -p /app/keys && chmod 700 /app/keys && chown -R appuser:appuser /app/keys

# Ensure /app is owned by appuser
RUN chown -R appuser:appuser /app

# Switch to non-root user
USER appuser

EXPOSE 8080

ENV ASPNETCORE_ENVIRONMENT=Production
ENV ASPNETCORE_URLS=http://+:8080
ENV DOTNET_EnableDiagnostics=0

ENTRYPOINT ["dotnet", "ExileplanetBlazor.dll"]