# HomeBell API image. Build context: backend/
#   docker build -f infra/docker/api.Dockerfile -t homebell-api backend
# Run migrations (owner role) before rolling out a new version:
#   docker run --rm -e ConnectionStrings__Database=... -e ConnectionStrings__DatabaseOwner=... homebell-api --migrate
# Configuration comes from environment variables (ConnectionStrings__Database, Auth__SigningKeyPem, ...);
# see docs/runbooks/deployment.md. Nothing secret is baked into the image.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Host/HomeBell.Api/HomeBell.Api.csproj -c Release -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS run
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    FileLogging__ConsoleMinimumLevel=Info \
    FileLogging__Directory=/tmp/homebell-logs
# Non-root user shipped with the .NET images.
# "Cannot load library libgssapi_krb5.so.2" at startup is harmless: .NET probes for Kerberos, which HomeBell
# does not use (password auth to PostgreSQL). Installing the library is not worth the larger image.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "HomeBell.Api.dll"]
